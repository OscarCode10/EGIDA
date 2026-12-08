using Egida.Application.Abstracciones;
using Egida.Application.Alertas;
using Egida.Application.AnalisisIA;
using Egida.Domain.Activos;
using Egida.Domain.Escaneos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Egida.Application.Escaneos;

/// <summary>
/// Caso de uso EjecutarEscaneo (lado Worker). El escaneo ya viene EnCurso desde la cola.
/// Flujo: re-verificar lista blanca → escanear → guardar hallazgos → IA → Terminado + Alerta.
/// La falla de la IA o del correo nunca marca el escaneo como Fallido.
/// </summary>
public sealed class EjecutorEscaneos(
    IEgidaDbContext db, IListaBlancaObjetivos listaBlanca, IEnumerable<IEscaner> escaneres, ServicioAnalisisIA analisisIA,
    GeneradorAlertas alertas, IPublicadorEventos eventos, IReloj reloj, IOptions<OpcionesEscaneo> opciones,
    ILogger<EjecutorEscaneos> log)
{
    public async Task EjecutarAsync(Guid escaneoId, CancellationToken ct)
    {
        var escaneo = await db.Escaneos.FirstAsync(e => e.Id == escaneoId, ct);
        var activo = await db.Activos.FirstAsync(a => a.Id == escaneo.ActivoId, ct);
        if (escaneo.Estado == EstadoEscaneo.Pendiente) escaneo.Iniciar(reloj.Ahora);
        await db.SaveChangesAsync(ct);
        await PublicarEstadoAsync(escaneo, activo, ct);

        // FR-013: se vuelve a verificar la lista blanca al ejecutar.
        var objetivo = listaBlanca.Buscar(UrlNormalizada.Crear(activo.Url));
        if (objetivo is null)
        {
            await FallarAsync(escaneo, activo, MotivosFallo.ObjetivoNoAutorizado, ct);
            return;
        }

        // Cada perfil corre en su propio ZAP: nunca se usa el escáner de otro carril.
        var escaner = escaneres.FirstOrDefault(e => e.Perfil == escaneo.Perfil);
        if (escaner is null)
        {
            await FallarAsync(escaneo, activo, MotivosFallo.PerfilNoDisponible, ct);
            return;
        }

        // Progreso por fases: plan según objetivo y perfil (fases omitidas y pesos) y reportador con throttling.
        var perfil = opciones.Value.Perfil(escaneo.Perfil);
        var plan = PlanFases.Crear(objetivo, perfil);
        escaneo.PlanificarFases(plan.Omitidas);
        var progreso = new ReportadorProgresoEscaneo(db, escaneo, activo.PropietarioId, plan, eventos, reloj, log);
        await progreso.ForzarAsync(FaseEscaneo.Preparacion, 0, ct);

        IReadOnlyList<DatosHallazgo> datos;
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limite.CancelAfter(TimeSpan.FromMinutes(perfil.TiempoMaximoMinutos));
        try
        {
            log.LogInformation("Escaneando {Url} (escaneo {Id}, perfil {Perfil})", activo.Url, escaneo.Id, escaneo.Perfil);
            datos = await escaner.EscanearAsync(objetivo, activo.Url, progreso, limite.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await FallarAsync(escaneo, activo, MotivosFallo.TiempoExcedido, ct);
            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "Falló el escaneo {Id}", escaneo.Id);
            await FallarAsync(escaneo, activo, $"{MotivosFallo.ObjetivoNoDisponible}: {ex.Message}", ct);
            return;
        }

        var hallazgos = new List<Hallazgo>();
        foreach (var d in datos)
        {
            try
            {
                hallazgos.Add(new Hallazgo(escaneo.Id, d));
            }
            catch (Domain.Comun.ExcepcionDominio ex)
            {
                // Principio III: un hallazgo incompleto no se guarda como válido.
                log.LogWarning("Hallazgo descartado ({Motivo}): {Nombre}", ex.Message, d.Nombre);
            }
        }
        await progreso.ReportarAsync(FaseEscaneo.Normalizacion, 100, ct: ct);

        // T088: hallazgos, análisis IA, Terminar y alerta en una sola transacción. Si el Worker cae antes del
        // commit no quedan hallazgos sueltos en un escaneo que al reiniciar pasa a Fallido "Interrumpido".
        // Los eventos van por otra conexión (pg_notify), así que el progreso se sigue viendo en vivo.
        await using var transaccion = await db.Database.BeginTransactionAsync(ct);
        db.Hallazgos.AddRange(hallazgos);
        await db.SaveChangesAsync(ct);

        // IA (FR-022/FR-024): nunca bloquea el flujo. La fase se publica sin esperar el throttling.
        await progreso.ForzarAsync(FaseEscaneo.AnalisisIA, 0, ct);
        var (analizados, pendientes) = await analisisIA.AnalizarAsync(escaneo.Id, hallazgos, ct);

        escaneo.Terminar(hallazgos.Count, reloj.Ahora);
        var alerta = await alertas.CrearSiCorrespondeAsync(escaneo, activo, hallazgos, ct);
        await db.SaveChangesAsync(ct);
        await transaccion.CommitAsync(ct);

        var altas = hallazgos.Count(h => h.Severidad == Severidad.Alta);
        log.LogInformation("Escaneo {Id} terminado: {Total} hallazgos, {Altas} altos; {Eventos} eventos de progreso",
            escaneo.Id, hallazgos.Count, altas, progreso.Publicados);
        await PublicarEstadoAsync(escaneo, activo, ct, altas);
        await eventos.PublicarAsync(TiposEvento.HallazgosAnalizados, activo.PropietarioId,
            new { escaneoId = escaneo.Id, analizados, pendientes }, ct);
        if (alerta is not null)
            await eventos.PublicarAsync(TiposEvento.AlertaCreada, activo.PropietarioId,
                new { alertaId = alerta.Id, escaneoId = escaneo.Id, totalAltas = alerta.TotalAltas }, ct);
    }

    private async Task FallarAsync(Escaneo escaneo, Activo activo, string motivo, CancellationToken ct)
    {
        escaneo.Fallar(MotivoConFase(motivo, escaneo.FaseActual), reloj.Ahora);
        await db.SaveChangesAsync(ct);
        await PublicarEstadoAsync(escaneo, activo, ct);
    }

    /// <summary>Motivo legible con la fase en la que falló: "Tiempo excedido (fase: Escaneo activo)".</summary>
    public static string MotivoConFase(string motivo, FaseEscaneo? fase)
    {
        if (fase is not { } f) return motivo;
        var sufijo = $" (fase: {FasesEscaneo.Etiqueta(f)})";
        var maximo = 500 - sufijo.Length;
        return (motivo.Length <= maximo ? motivo : motivo[..maximo]) + sufijo;
    }

    private Task PublicarEstadoAsync(Escaneo e, Activo a, CancellationToken ct, int totalAltas = 0) =>
        eventos.PublicarAsync(TiposEvento.EscaneoActualizado, a.PropietarioId,
            new
            {
                escaneoId = e.Id, activoId = a.Id, activo = a.Nombre, estado = e.Estado.ToString(),
                motivoFallo = e.MotivoFallo, totalHallazgos = e.TotalHallazgos, totalAltas,
                faseFallo = e.FaseFallo?.ToString(),
            }, ct);
}
