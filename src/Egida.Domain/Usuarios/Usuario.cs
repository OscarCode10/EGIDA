using Egida.Domain.Comun;

namespace Egida.Domain.Usuarios;

public enum Rol
{
    Administrador,
    Cliente,
}

public class Usuario
{
    public const int MaxFallos = 5;
    public static readonly TimeSpan DuracionBloqueo = TimeSpan.FromMinutes(15);

    public Guid Id { get; private set; }
    public string Nombre { get; private set; } = null!;
    public string Correo { get; private set; } = null!;
    public string HashContrasena { get; private set; } = string.Empty;
    public Rol Rol { get; private set; }
    public int IntentosFallidos { get; private set; }
    public DateTimeOffset? BloqueadoHasta { get; private set; }
    public DateTimeOffset CreadoEn { get; private set; }

    /// <summary>Un usuario inactivo no puede iniciar sesión y sus tokens vigentes dejan de aceptarse.</summary>
    public bool EstaActivo { get; private set; } = true;

    /// <summary>Si es false, las alertas se crean y se ven en la web, pero no se envía correo (estado Omitido).</summary>
    public bool RecibirAlertasCorreo { get; private set; } = true;

    private Usuario() { }

    public Usuario(string nombre, string correo, Rol rol, DateTimeOffset ahora)
    {
        ValidarNombre(nombre);
        ValidarCorreo(correo);
        if (!Enum.IsDefined(rol)) throw new ExcepcionDominio("validacion", "El rol no es válido.");

        Id = Guid.CreateVersion7();
        Nombre = nombre.Trim();
        Correo = NormalizarCorreo(correo);
        Rol = rol;
        CreadoEn = ahora;
    }

    public void CambiarNombre(string nombre)
    {
        ValidarNombre(nombre);
        Nombre = nombre.Trim();
    }

    public void CambiarRol(Rol rol)
    {
        if (!Enum.IsDefined(rol)) throw new ExcepcionDominio("validacion", "El rol no es válido.");
        Rol = rol;
    }

    public void Activar() => EstaActivo = true;

    public void Desactivar() => EstaActivo = false;

    public void CambiarPreferenciaAlertas(bool recibir) => RecibirAlertasCorreo = recibir;

    /// <summary>Tras un restablecimiento de contraseña por el Administrador se levanta el bloqueo.</summary>
    public void Desbloquear()
    {
        IntentosFallidos = 0;
        BloqueadoHasta = null;
    }

    private static void ValidarNombre(string nombre)
    {
        if (string.IsNullOrWhiteSpace(nombre) || nombre.Trim().Length > 100)
            throw new ExcepcionDominio("validacion", "El nombre es obligatorio (máx. 100 caracteres).");
    }

    public void CambiarCorreo(string correo)
    {
        ValidarCorreo(correo);
        Correo = NormalizarCorreo(correo);
    }

    private static void ValidarCorreo(string correo)
    {
        if (string.IsNullOrWhiteSpace(correo) || correo.Length > 254 || !correo.Contains('@'))
            throw new ExcepcionDominio("validacion", "El correo no es válido.");
    }

    public static string NormalizarCorreo(string correo) => correo.Trim().ToLowerInvariant();

    public void EstablecerHash(string hash) => HashContrasena = hash;

    public bool EstaBloqueado(DateTimeOffset ahora) => BloqueadoHasta is { } hasta && hasta > ahora;

    /// <summary>Registra un fallo. Devuelve true si este fallo provocó el bloqueo (FR-005).</summary>
    public bool RegistrarLoginFallido(DateTimeOffset ahora)
    {
        IntentosFallidos++;
        if (IntentosFallidos < MaxFallos) return false;

        BloqueadoHasta = ahora + DuracionBloqueo;
        IntentosFallidos = 0;
        return true;
    }

    public void RegistrarLoginExitoso()
    {
        IntentosFallidos = 0;
        BloqueadoHasta = null;
    }
}
