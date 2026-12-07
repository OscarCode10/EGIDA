using Egida.Application.Abstracciones;
using Egida.Application.Comun;
using Egida.Domain.Clasificacion;
using Egida.Domain.Escaneos;
using Microsoft.EntityFrameworkCore;

namespace Egida.Application.Metricas;

/// <summary>
/// Caso de uso ObtenerMetricas: agregados sobre los escaneos visibles (Cliente: los suyos; Administrador: todos)
/// solicitados en el rango [desde, hasta]. Los hallazgos salen solo de escaneos Terminados.
/// </summary>
public sealed class ServicioMetricas(IEgidaDbContext db, IUsuarioActual usuario)
{
    /// <summary>Puntos de la serie de evolución: los últimos N escaneos terminados del rango.</summary>
    public const int MaxPuntosEvolucion = 50;

    public async Task<MetricasDto> ObtenerAsync(DateTimeOffset? desde, DateTimeOffset? hasta, CancellationToken ct = default)
    {
        // Npgsql solo admite DateTimeOffset en UTC para timestamptz.
        desde = desde?.ToUniversalTime();
        hasta = hasta?.ToUniversalTime();
        if (desde > hasta)
            throw ErrorAplicacion.Validacion("desde", "La fecha inicial no puede ser posterior a la final.");

        var escaneos = db.EscaneosVisibles(usuario).AsNoTracking();
        if (desde is { } d) escaneos = escaneos.Where(e => e.SolicitadoEn >= d);
        if (hasta is { } h) escaneos = escaneos.Where(e => e.SolicitadoEn <= h);
        var terminados = escaneos.Where(e => e.Estado == EstadoEscaneo.Terminado);
        var idsTerminados = terminados.Select(e => e.Id);
        var hallazgos = db.Hallazgos.AsNoTracking().Where(x => idsTerminados.Contains(x.EscaneoId));

        var porSeveridad = await hallazgos.GroupBy(x => x.Severidad)
            .Select(g => new { g.Key, Total = g.Count() }).ToListAsync(ct);
        int Sev(Severidad s) => porSeveridad.Where(x => x.Key == s).Sum(x => x.Total);

        // El texto guardado es "A0X:2025 - Nombre": se agrupa por el código y se completan las 10 categorías.
        var porTexto = await hallazgos.GroupBy(x => x.CategoriaOwasp)
            .Select(g => new { g.Key, Total = g.Count() }).ToListAsync(ct);
        var porCategoria = CategoriasOwasp2025.Nombres
            .Select(c => new CategoriaMetricaDto(c.Key, c.Value,
                porTexto.Where(x => x.Key.StartsWith(c.Key, StringComparison.Ordinal)).Sum(x => x.Total)))
            .OrderBy(c => c.Codigo, StringComparer.Ordinal)
            .ToList();

        var porPrioridad = await hallazgos.GroupBy(x => x.PrioridadIA)
            .Select(g => new { g.Key, Total = g.Count() }).ToListAsync(ct);
        int Pri(PrioridadIA? p) => porPrioridad.Where(x => x.Key == p).Sum(x => x.Total);
        var analizados = await hallazgos.CountAsync(x => x.EstadoIA == EstadoAnalisisIA.Analizado, ct);
        var posiblesFp = await hallazgos.CountAsync(x => x.EstadoIA == EstadoAnalisisIA.Analizado &&
                                                         x.ProbabilidadFalsoPositivo >= Hallazgo.UmbralFalsoPositivo, ct);

        var evolucion = await EvolucionAsync(terminados, ct);

        var duraciones = await terminados
            .Select(e => new { e.Perfil, e.IniciadoEn, e.FinalizadoEn }).ToListAsync(ct);
        var porPerfil = Enum.GetValues<PerfilEscaneo>().Select(p =>
        {
            var segundos = duraciones
                .Where(x => x.Perfil == p && x.IniciadoEn is not null && x.FinalizadoEn is not null)
                .Select(x => (x.FinalizadoEn!.Value - x.IniciadoEn!.Value).TotalSeconds).ToList();
            return new DuracionPerfilDto(p.ToString(), segundos.Count,
                segundos.Count == 0 ? null : Math.Round(segundos.Average(), 1));
        }).ToList();

        var porEstado = await escaneos.GroupBy(e => e.Estado)
            .Select(g => new { g.Key, Total = g.Count() }).ToListAsync(ct);
        var totalHallazgos = porSeveridad.Sum(x => x.Total);
        var totales = new TotalesMetricasDto(
            await db.ActivosVisibles(usuario).CountAsync(ct),
            porEstado.Sum(x => x.Total),
            porEstado.Where(x => x.Key == EstadoEscaneo.Terminado).Sum(x => x.Total),
            porEstado.Where(x => x.Key == EstadoEscaneo.Fallido).Sum(x => x.Total),
            totalHallazgos, analizados, posiblesFp,
            analizados == 0 ? 0 : Math.Round(100.0 * posiblesFp / analizados, 1));

        return new MetricasDto(desde, hasta,
            new ConteoSeveridadDto(Sev(Severidad.Alta), Sev(Severidad.Media), Sev(Severidad.Baja), Sev(Severidad.Informativa)),
            porCategoria, evolucion, porPerfil,
            new PrioridadIAMetricaDto(Pri(PrioridadIA.Alta), Pri(PrioridadIA.Media), Pri(PrioridadIA.Baja), Pri(null)),
            totales);
    }

    /// <summary>Últimos escaneos terminados (orden cronológico ascendente) con su conteo por severidad.</summary>
    private async Task<List<PuntoEvolucionDto>> EvolucionAsync(IQueryable<Escaneo> terminados, CancellationToken ct)
    {
        var ultimos = await (
                from e in terminados
                join a in db.Activos on e.ActivoId equals a.Id
                orderby e.FinalizadoEn descending
                select new { e.Id, e.FinalizadoEn, e.SolicitadoEn, Activo = a.Nombre })
            .Take(MaxPuntosEvolucion)
            .ToListAsync(ct);
        var ids = ultimos.Select(x => x.Id).ToList();
        var conteos = await db.Hallazgos.AsNoTracking()
            .Where(x => ids.Contains(x.EscaneoId))
            .GroupBy(x => new { x.EscaneoId, x.Severidad })
            .Select(g => new { g.Key.EscaneoId, g.Key.Severidad, Total = g.Count() })
            .ToListAsync(ct);

        return ultimos
            .OrderBy(x => x.FinalizadoEn ?? x.SolicitadoEn)
            .Select(x =>
            {
                int C(Severidad s) => conteos.Where(c => c.EscaneoId == x.Id && c.Severidad == s).Sum(c => c.Total);
                return new PuntoEvolucionDto(x.Id, x.FinalizadoEn ?? x.SolicitadoEn, x.Activo,
                    C(Severidad.Alta), C(Severidad.Media), C(Severidad.Baja), C(Severidad.Informativa));
            })
            .ToList();
    }
}
