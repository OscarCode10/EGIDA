using Egida.Domain.Activos;
using Egida.Domain.Escaneos;

namespace Egida.Application.Escaneos;

/// <summary>Objetivo autorizado (sección Egida:Escaneo:Objetivos). No se guarda en BD.</summary>
public sealed class ObjetivoPermitido
{
    public string Url { get; set; } = string.Empty;
    public string Nombre { get; set; } = string.Empty;

    /// <summary>Rutas que el escáner visita antes del spider (Juice Shop es una SPA, R1).</summary>
    public List<string> UrlsSemilla { get; set; } = [];

    /// <summary>Spider AJAX (navegador headless de ZAP) tras el spider clásico. Opcional.</summary>
    public bool UsarSpiderAjax { get; set; }

    /// <summary>Escaneo autenticado. Sin esta sección se escanea sin sesión.</summary>
    public AutenticacionObjetivo? Autenticacion { get; set; }
}

public enum TipoAutenticacion
{
    /// <summary>Login que devuelve un token en el cuerpo JSON: cabecera "Authorization: Bearer ...".</summary>
    TokenBearer,

    /// <summary>Login que devuelve cookie(s) de sesión (Set-Cookie): cabecera "Cookie".</summary>
    Cookie,
}

/// <summary>
/// Login del objetivo (Egida:Escaneo:Objetivos:{i}:Autenticacion). Las credenciales llegan por variables de
/// entorno y nunca se registran en logs.
/// </summary>
public sealed class AutenticacionObjetivo
{
    public TipoAutenticacion Tipo { get; set; } = TipoAutenticacion.TokenBearer;

    /// <summary>Ruta relativa al origen (p. ej. /rest/user/login). Fuera del origen se ignora.</summary>
    public string UrlLogin { get; set; } = string.Empty;

    /// <summary>Plantilla del cuerpo con {usuario} y {contrasena} (se escapan según TipoContenido).</summary>
    public string CuerpoLogin { get; set; } = """{"email":"{usuario}","password":"{contrasena}"}""";

    /// <summary>application/json o application/x-www-form-urlencoded.</summary>
    public string TipoContenido { get; set; } = "application/json";

    /// <summary>Ruta JSON del token en la respuesta (TokenBearer), p. ej. authentication.token.</summary>
    public string RutaToken { get; set; } = string.Empty;

    /// <summary>Cookie: nombre de la cookie de sesión; vacío = todas las de Set-Cookie.</summary>
    public string NombreCookie { get; set; } = string.Empty;

    public string Usuario { get; set; } = string.Empty;
    public string Contrasena { get; set; } = string.Empty;

    /// <summary>Regex de rutas (relativas al origen) que el spider y el escaneo no deben tocar (logout, cambio de clave).</summary>
    public List<string> RutasExcluidas { get; set; } = [];

    /// <summary>
    /// URL absoluta de login si UrlLogin es una ruta relativa ("/...") que queda dentro del origen autorizado;
    /// null en otro caso (p. ej. "//otro", "http://otro/...", "\\otro").
    /// </summary>
    public string? ResolverUrlLogin(string origen)
    {
        var ruta = UrlLogin?.Trim() ?? string.Empty;
        if (ruta.Length == 0 || ruta[0] != '/' || ruta.StartsWith("//", StringComparison.Ordinal) || ruta.Contains('\\'))
            return null;
        return UrlNormalizada.TryCrear(origen + ruta, out var url) && url!.Origen == origen ? url.Valor : null;
    }

    /// <summary>Configuración mínima completa para intentar el login.</summary>
    public bool EstaCompleta =>
        !string.IsNullOrWhiteSpace(Usuario) && !string.IsNullOrEmpty(Contrasena) && !string.IsNullOrWhiteSpace(UrlLogin)
        && (Tipo != TipoAutenticacion.TokenBearer || !string.IsNullOrWhiteSpace(RutaToken));
}

public sealed class OpcionesEscaneo
{
    public const string Seccion = "Egida:Escaneo";

    public List<ObjetivoPermitido> Objetivos { get; set; } = [];

    /// <summary>Configuración por perfil (Egida:Escaneo:Perfiles:{Rapido|Completo}).</summary>
    public OpcionesPerfiles Perfiles { get; set; } = new();

    public OpcionesPerfilEscaneo Perfil(PerfilEscaneo perfil) =>
        perfil == PerfilEscaneo.Completo ? Perfiles.Completo : Perfiles.Rapido;

    /// <summary>El perfil Rápido siempre está disponible; el Completo solo si su carril está habilitado.</summary>
    public bool Disponible(PerfilEscaneo perfil) => perfil == PerfilEscaneo.Rapido || Perfiles.Completo.Habilitado;
}

public sealed class OpcionesPerfiles
{
    public OpcionesPerfilEscaneo Rapido { get; set; } = OpcionesPerfilEscaneo.RapidoPorDefecto();
    public OpcionesPerfilEscaneo Completo { get; set; } = OpcionesPerfilEscaneo.CompletoPorDefecto();
}

/// <summary>Parámetros de un perfil de escaneo (research R1).</summary>
public sealed class OpcionesPerfilEscaneo
{
    /// <summary>Valor de <see cref="ReglasActivas"/> que activa todas las reglas de la política.</summary>
    public const string TodasLasReglas = "todas";

    /// <summary>
    /// Política reducida del perfil Rápido: SQLi, XSS reflejado/persistente, path traversal, inclusión remota,
    /// listado de directorios, inyección de comandos y SSI (IDs válidos en zap-stable 2.17).
    /// </summary>
    public const string ReglasReducidas = "40018,40012,40014,40016,40017,6,7,0,90020,40009";

    /// <summary>Solo aplica al perfil Completo (el Rápido siempre está habilitado).</summary>
    public bool Habilitado { get; set; }

    /// <summary>Nombre de la política de escaneo activo en ZAP.</summary>
    public string Politica { get; set; } = "egida-demo";

    /// <summary>IDs de reglas activas separados por comas, o "todas".</summary>
    public string ReglasActivas { get; set; } = ReglasReducidas;

    /// <summary>
    /// IDs que se desactivan aunque <see cref="ReglasActivas"/> sea "todas". Completo excluye por defecto
    /// DOM XSS (40026), que abre un navegador headless y tumba el ZAP de 1.5 GB (medido en R1).
    /// </summary>
    public string ReglasExcluidas { get; set; } = string.Empty;

    /// <summary>Intensidad de ataque de la política (LOW, MEDIUM, HIGH, INSANE).</summary>
    public string IntensidadAtaque { get; set; } = "LOW";

    /// <summary>Si es false no se lanza el spider AJAX aunque el objetivo lo pida (ahorro de memoria).</summary>
    public bool SpiderAjax { get; set; } = true;

    /// <summary>FR-016: tiempo máximo por escaneo.</summary>
    public int TiempoMaximoMinutos { get; set; } = 15;

    public int SegundosSpider { get; set; } = 60;
    public int SegundosSpiderAjax { get; set; } = 60;
    public bool EscaneoActivo { get; set; } = true;
    public int SegundosEscaneoActivo { get; set; } = 120;
    public int SegundosPasivo { get; set; } = 60;

    /// <summary>IDs de reglas a activar, o null si se activan todas.</summary>
    public IReadOnlyList<int>? Reglas()
    {
        var texto = ReglasActivas?.Trim() ?? string.Empty;
        if (texto.Length == 0 || texto.Equals(TodasLasReglas, StringComparison.OrdinalIgnoreCase)) return null;
        return Ids(texto);
    }

    public IReadOnlyList<int> Excluidas() => Ids(ReglasExcluidas ?? string.Empty);

    private static List<int> Ids(string texto) =>
        texto.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(id => int.Parse(id, System.Globalization.CultureInfo.InvariantCulture))
            .ToList();

    public static OpcionesPerfilEscaneo RapidoPorDefecto() => new() { Habilitado = true };

    /// <summary>
    /// Todas las reglas salvo las que abren navegador, más tiempo y sin spider AJAX (el ZAP del carril Completo
    /// tiene ~1.5 GB).
    /// </summary>
    public static OpcionesPerfilEscaneo CompletoPorDefecto() => new()
    {
        Habilitado = false,
        Politica = "egida-completa",
        ReglasActivas = TodasLasReglas,
        ReglasExcluidas = "40026",
        IntensidadAtaque = "MEDIUM",
        SpiderAjax = false,
        TiempoMaximoMinutos = 60,
        SegundosSpider = 300,
        SegundosEscaneoActivo = 1800,
        SegundosPasivo = 300,
    };
}
