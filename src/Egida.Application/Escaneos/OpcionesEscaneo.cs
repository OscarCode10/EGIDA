using Egida.Domain.Activos;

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

    /// <summary>FR-016: tiempo máximo por escaneo.</summary>
    public int TiempoMaximoMinutos { get; set; } = 15;

    public int SegundosSpider { get; set; } = 60;
    public int SegundosSpiderAjax { get; set; } = 60;
    public int SegundosEscaneoActivo { get; set; } = 120;
    public int SegundosPasivo { get; set; } = 60;
}
