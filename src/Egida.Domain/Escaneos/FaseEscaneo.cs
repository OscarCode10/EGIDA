namespace Egida.Domain.Escaneos;

/// <summary>
/// Fases de un escaneo en el orden REAL en que se ejecutan (ClienteZap + EjecutorEscaneos): el análisis pasivo se
/// espera antes del escaneo activo; la espera pasiva corta que sigue al activo cuenta como parte de este.
/// </summary>
public enum FaseEscaneo
{
    Preparacion,
    InicioSesion,
    UrlsSemilla,
    Spider,
    SpiderAjax,
    AnalisisPasivo,
    EscaneoActivo,
    Normalizacion,
    AnalisisIA,
}

/// <summary>Estado de cada fase para la vista (stepper).</summary>
public enum EstadoFase
{
    Pendiente,
    EnCurso,
    Completada,
    Omitida,
    Fallida,
}

public static class FasesEscaneo
{
    public static readonly IReadOnlyList<FaseEscaneo> Orden = Enum.GetValues<FaseEscaneo>();

    /// <summary>Fases que dependen del objetivo o del perfil y pueden omitirse.</summary>
    public static bool EsOpcional(FaseEscaneo fase) =>
        fase is FaseEscaneo.InicioSesion or FaseEscaneo.SpiderAjax or FaseEscaneo.EscaneoActivo;

    public static string Etiqueta(FaseEscaneo fase) => fase switch
    {
        FaseEscaneo.Preparacion => "Preparación",
        FaseEscaneo.InicioSesion => "Inicio de sesión",
        FaseEscaneo.UrlsSemilla => "URL semilla",
        FaseEscaneo.Spider => "Spider",
        FaseEscaneo.SpiderAjax => "Spider AJAX",
        FaseEscaneo.AnalisisPasivo => "Análisis pasivo",
        FaseEscaneo.EscaneoActivo => "Escaneo activo",
        FaseEscaneo.Normalizacion => "Normalización",
        FaseEscaneo.AnalisisIA => "Análisis IA",
        _ => fase.ToString(),
    };

    /// <summary>Texto de la columna fases_omitidas ("InicioSesion,SpiderAjax"; vacío si no se omite ninguna).</summary>
    public static string Serializar(IEnumerable<FaseEscaneo> fases) =>
        string.Join(',', fases.Distinct().Order().Select(f => f.ToString()));

    public static IReadOnlyList<FaseEscaneo> Leer(string? texto) =>
        string.IsNullOrWhiteSpace(texto)
            ? []
            : texto.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(t => Enum.TryParse<FaseEscaneo>(t, out var f) ? (FaseEscaneo?)f : null)
                .OfType<FaseEscaneo>()
                .ToList();

    /// <summary>Estado de cada fase (en orden) según el estado del escaneo, su fase actual o la fase del fallo.</summary>
    public static IReadOnlyList<(FaseEscaneo Fase, EstadoFase Estado)> Estados(Escaneo e)
    {
        var omitidas = Leer(e.FasesOmitidas);
        var referencia = e.Estado switch
        {
            EstadoEscaneo.EnCurso => e.FaseActual,
            EstadoEscaneo.Fallido => e.FaseFallo,
            _ => null,
        };
        return Orden.Select(f => (f, EstadoDe(f))).ToList();

        EstadoFase EstadoDe(FaseEscaneo f)
        {
            if (omitidas.Contains(f)) return EstadoFase.Omitida;
            if (e.Estado == EstadoEscaneo.Terminado) return EstadoFase.Completada;
            if (referencia is not { } r) return EstadoFase.Pendiente;
            if (f < r) return EstadoFase.Completada;
            if (f > r) return EstadoFase.Pendiente;
            return e.Estado == EstadoEscaneo.Fallido ? EstadoFase.Fallida : EstadoFase.EnCurso;
        }
    }
}
