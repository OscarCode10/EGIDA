using Egida.Application.Abstracciones;
using Egida.Application.Comun;
using Egida.Domain.Activos;
using Egida.Domain.Escaneos;
using Microsoft.Extensions.Logging;

namespace Egida.Application.Escaneos;

/// <summary>
/// Fases que aplican a un escaneo y su peso (segundos típicos según el perfil) para calcular el progreso global.
/// Las mismas reglas deciden en ClienteZap si se ejecuta el login y el spider AJAX.
/// </summary>
public sealed class PlanFases
{
    // Duraciones típicas (s) de las fases que no tienen tiempo configurable.
    public const int SegundosPreparacion = 3;
    public const int SegundosInicioSesion = 3;
    public const int SegundosPorUrlSemilla = 2;
    public const int SegundosNormalizacion = 3;
    public const int SegundosAnalisisIA = 5;

    /// <summary>Espera pasiva tras el escaneo activo (ClienteZap); se cuenta dentro de la fase EscaneoActivo.</summary>
    public const int SegundosPasivoTrasActivo = 15;

    private readonly Dictionary<FaseEscaneo, int> _pesos;

    private PlanFases(Dictionary<FaseEscaneo, int> pesos, IReadOnlyList<FaseEscaneo> omitidas)
    {
        _pesos = pesos;
        Omitidas = omitidas;
    }

    public IReadOnlyList<FaseEscaneo> Omitidas { get; }

    public static PlanFases Crear(ObjetivoPermitido objetivo, OpcionesPerfilEscaneo perfil)
    {
        var omitidas = new List<FaseEscaneo>();
        if (!UsaInicioSesion(objetivo)) omitidas.Add(FaseEscaneo.InicioSesion);
        if (!UsaSpiderAjax(objetivo, perfil)) omitidas.Add(FaseEscaneo.SpiderAjax);
        if (!perfil.EscaneoActivo) omitidas.Add(FaseEscaneo.EscaneoActivo);

        var pesos = new Dictionary<FaseEscaneo, int>
        {
            [FaseEscaneo.Preparacion] = SegundosPreparacion,
            [FaseEscaneo.InicioSesion] = SegundosInicioSesion,
            [FaseEscaneo.UrlsSemilla] = SegundosPorUrlSemilla * (1 + objetivo.UrlsSemilla.Count),
            [FaseEscaneo.Spider] = perfil.SegundosSpider,
            [FaseEscaneo.SpiderAjax] = perfil.SegundosSpiderAjax,
            [FaseEscaneo.AnalisisPasivo] = perfil.SegundosPasivo,
            [FaseEscaneo.EscaneoActivo] = perfil.SegundosEscaneoActivo + SegundosPasivoTrasActivo,
            [FaseEscaneo.Normalizacion] = SegundosNormalizacion,
            [FaseEscaneo.AnalisisIA] = SegundosAnalisisIA,
        };
        foreach (var f in omitidas) pesos[f] = 0;
        foreach (var f in pesos.Keys.ToList()) if (!omitidas.Contains(f)) pesos[f] = Math.Max(1, pesos[f]);
        return new PlanFases(pesos, omitidas);
    }

    /// <summary>Login solo con configuración completa y UrlLogin dentro del origen autorizado.</summary>
    public static bool UsaInicioSesion(ObjetivoPermitido objetivo) =>
        objetivo.Autenticacion is { EstaCompleta: true } auth
        && UrlNormalizada.TryCrear(objetivo.Url, out var url)
        && auth.ResolverUrlLogin(url!.Origen) is not null;

    /// <summary>Spider AJAX si el objetivo lo pide y el perfil lo permite (Completo no tiene memoria para él).</summary>
    public static bool UsaSpiderAjax(ObjetivoPermitido objetivo, OpcionesPerfilEscaneo perfil) =>
        objetivo.UsarSpiderAjax && perfil.SpiderAjax;

    public int Peso(FaseEscaneo fase) => _pesos[fase];

    /// <summary>
    /// Progreso global 0–99 (100 solo al terminar): peso de las fases previas aplicables más la fracción de la
    /// actual, sobre el peso total de las fases aplicables.
    /// </summary>
    public int Global(FaseEscaneo fase, int? progresoFase)
    {
        var total = _pesos.Values.Sum();
        if (total == 0) return 0;
        var previas = _pesos.Where(p => p.Key < fase).Sum(p => p.Value);
        var actual = _pesos[fase] * Math.Clamp(progresoFase ?? 0, 0, 100) / 100.0;
        return Math.Clamp((int)Math.Floor((previas + actual) * 100 / total), 0, 99);
    }
}

/// <summary>
/// Persiste el avance en la fila del escaneo y publica <see cref="TiposEvento.ProgresoEscaneo"/> con throttling:
/// como máximo uno cada <see cref="IntervaloMinimo"/> por escaneo y solo si algo cambió (no satura Postgres ni
/// SignalR). Lo que llega dentro del intervalo queda pendiente y sale en el siguiente reporte fuera de él.
/// </summary>
public sealed class ReportadorProgresoEscaneo(
    IEgidaDbContext db, Escaneo escaneo, Guid propietarioId, PlanFases plan, IPublicadorEventos eventos, IReloj reloj,
    ILogger log) : IReportadorProgresoEscaneo
{
    public static readonly TimeSpan IntervaloMinimo = TimeSpan.FromSeconds(2);

    private DateTimeOffset? _ultimaPublicacion;
    private bool _pendiente;

    /// <summary>Eventos ProgresoEscaneo publicados (diagnóstico y pruebas).</summary>
    public int Publicados { get; private set; }

    public Task ReportarAsync(FaseEscaneo fase, int? progresoFase = null, int? urlsDescubiertas = null,
        CancellationToken ct = default) => RegistrarAsync(fase, progresoFase, urlsDescubiertas, false, ct);

    /// <summary>Igual que <see cref="ReportarAsync"/> pero sin esperar el intervalo (inicio y paso a la IA).</summary>
    public Task ForzarAsync(FaseEscaneo fase, int? progresoFase = null, CancellationToken ct = default) =>
        RegistrarAsync(fase, progresoFase, null, true, ct);

    private async Task RegistrarAsync(FaseEscaneo fase, int? progresoFase, int? urls, bool forzar, CancellationToken ct)
    {
        try
        {
            if (escaneo.RegistrarProgreso(fase, progresoFase, plan.Global(fase, progresoFase), urls, reloj.Ahora))
                _pendiente = true;
            if (!_pendiente) return;
            if (!forzar && _ultimaPublicacion is { } u && reloj.Ahora - u < IntervaloMinimo) return;

            await db.SaveChangesAsync(ct);
            await eventos.PublicarAsync(TiposEvento.ProgresoEscaneo, propietarioId, new
            {
                escaneoId = escaneo.Id,
                activoId = escaneo.ActivoId,
                estado = escaneo.Estado.ToString(),
                progreso = Consultas.AProgresoDto(escaneo),
            }, ct);
            _ultimaPublicacion = reloj.Ahora;
            _pendiente = false;
            Publicados++;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // El progreso es informativo: nunca falla el escaneo por no poder reportarlo.
            log.LogWarning("No se pudo registrar el progreso del escaneo {Id} ({Fase}): {Error}", escaneo.Id, fase,
                ex.Message);
        }
    }
}
