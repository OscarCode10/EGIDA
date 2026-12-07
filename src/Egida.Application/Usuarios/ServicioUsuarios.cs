using System.Net.Mail;
using Egida.Application.Abstracciones;
using Egida.Application.Comun;
using Egida.Domain.Auditoria;
using Egida.Domain.Usuarios;
using Microsoft.EntityFrameworkCore;

namespace Egida.Application.Usuarios;

public sealed record DatosUsuarioNuevo(string? Nombre, string? Correo, string? Rol, string? Contrasena);

public sealed record DatosEdicionUsuario(string? Nombre, string? Rol);

/// <summary>
/// Gestión de usuarios (solo Administrador). Reglas: un administrador no puede desactivarse ni quitarse el rol a
/// sí mismo y nunca pueden quedar 0 administradores activos (409). Cada cambio se audita.
/// </summary>
public sealed class ServicioUsuarios(IEgidaDbContext db, IUsuarioActual usuario, IHasherContrasenas hasher,
    IEstadoSesiones sesiones, IReloj reloj)
{
    public const int MaxListado = 500;
    public const string MensajeUltimoAdmin = "Debe quedar al menos un administrador activo.";
    public const string MensajeSobreSiMismo = "No puede desactivarse ni quitarse el rol de administrador a sí mismo.";

    public async Task<IReadOnlyList<UsuarioAdminDto>> ListarAsync(string? rol, bool? activo, string? busqueda,
        CancellationToken ct = default)
    {
        ExigirAdministrador();
        var consulta = db.Usuarios.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(rol))
        {
            var r = LeerRol(rol);
            consulta = consulta.Where(u => u.Rol == r);
        }
        if (activo is { } a) consulta = consulta.Where(u => u.EstaActivo == a);
        if (!string.IsNullOrWhiteSpace(busqueda))
        {
            var texto = busqueda.Trim().ToLowerInvariant();
            consulta = consulta.Where(u => u.Correo.Contains(texto) || u.Nombre.ToLower().Contains(texto));
        }
        var lista = await consulta.OrderBy(u => u.Nombre).ThenBy(u => u.Correo).Take(MaxListado).ToListAsync(ct);
        return lista.Select(ADto).ToList();
    }

    public async Task<UsuarioAdminDto> CrearAsync(DatosUsuarioNuevo datos, CancellationToken ct = default)
    {
        ExigirAdministrador();
        var errores = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(datos.Nombre) || datos.Nombre.Trim().Length > 100)
            errores["nombre"] = ["El nombre es obligatorio (máx. 100 caracteres)."];
        if (!CorreoValido(datos.Correo)) errores["correo"] = ["El correo no es válido."];
        if (!TryLeerRol(datos.Rol, out var rol)) errores["rol"] = ["Use Cliente o Administrador."];
        var politica = PoliticaContrasenas.Incumplimientos(datos.Contrasena);
        if (politica.Count > 0) errores["contrasena"] = [.. politica];
        if (errores.Count > 0)
            throw new ErrorAplicacion(TipoError.Validacion, "validacion", "La solicitud tiene datos inválidos.", errores);

        var correo = Usuario.NormalizarCorreo(datos.Correo!);
        if (await db.Usuarios.AnyAsync(u => u.Correo == correo, ct)) throw CorreoDuplicado();

        var nuevo = new Usuario(datos.Nombre!, correo, rol, reloj.Ahora);
        nuevo.EstablecerHash(hasher.Hash(nuevo, datos.Contrasena!));
        db.Usuarios.Add(nuevo);
        Auditar(AccionesAuditoria.UsuarioCreado, ResultadosAuditoria.Exito, nuevo.Id);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Índice único de correo ante altas simultáneas.
            throw CorreoDuplicado();
        }
        return ADto(nuevo);
    }

    public async Task<UsuarioAdminDto> EditarAsync(Guid id, DatosEdicionUsuario datos, CancellationToken ct = default)
    {
        ExigirAdministrador();
        var errores = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(datos.Nombre) || datos.Nombre.Trim().Length > 100)
            errores["nombre"] = ["El nombre es obligatorio (máx. 100 caracteres)."];
        if (!TryLeerRol(datos.Rol, out var rol)) errores["rol"] = ["Use Cliente o Administrador."];
        if (errores.Count > 0)
            throw new ErrorAplicacion(TipoError.Validacion, "validacion", "La solicitud tiene datos inválidos.", errores);

        var objetivo = await BuscarAsync(id, ct);
        var cambiaRol = objetivo.Rol != rol;
        if (cambiaRol && objetivo.Rol == Rol.Administrador)
            await VerificarPuedeDejarDeSerAdminActivoAsync(objetivo, AccionesAuditoria.UsuarioEditado, ct);

        objetivo.CambiarNombre(datos.Nombre!);
        objetivo.CambiarRol(rol);
        Auditar(AccionesAuditoria.UsuarioEditado, ResultadosAuditoria.Exito, objetivo.Id);
        await db.SaveChangesAsync(ct);
        if (cambiaRol) sesiones.Invalidar(objetivo.Id);
        return ADto(objetivo);
    }

    public async Task<UsuarioAdminDto> CambiarEstadoAsync(Guid id, bool activo, CancellationToken ct = default)
    {
        ExigirAdministrador();
        var objetivo = await BuscarAsync(id, ct);
        if (objetivo.EstaActivo == activo) return ADto(objetivo);

        var accion = activo ? AccionesAuditoria.UsuarioActivado : AccionesAuditoria.UsuarioDesactivado;
        if (!activo && objetivo.Rol == Rol.Administrador)
            await VerificarPuedeDejarDeSerAdminActivoAsync(objetivo, accion, ct);

        if (activo) objetivo.Activar();
        else objetivo.Desactivar();
        Auditar(accion, ResultadosAuditoria.Exito, objetivo.Id);
        await db.SaveChangesAsync(ct);
        sesiones.Invalidar(objetivo.Id);
        return ADto(objetivo);
    }

    public async Task RestablecerContrasenaAsync(Guid id, string? contrasena, CancellationToken ct = default)
    {
        ExigirAdministrador();
        var politica = PoliticaContrasenas.Incumplimientos(contrasena);
        if (politica.Count > 0)
            throw new ErrorAplicacion(TipoError.Validacion, "validacion", "La solicitud tiene datos inválidos.",
                new Dictionary<string, string[]> { ["contrasena"] = [.. politica] });

        var objetivo = await BuscarAsync(id, ct);
        objetivo.EstablecerHash(hasher.Hash(objetivo, contrasena!));
        objetivo.Desbloquear();
        Auditar(AccionesAuditoria.ContrasenaRestablecida, ResultadosAuditoria.Exito, objetivo.Id);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Reglas de autoprotección y de "al menos un administrador activo"; el rechazo se audita.</summary>
    private async Task VerificarPuedeDejarDeSerAdminActivoAsync(Usuario objetivo, string accion, CancellationToken ct)
    {
        ErrorAplicacion? error = null;
        if (objetivo.Id == usuario.Id)
            error = new ErrorAplicacion(TipoError.Conflicto, "operacion_sobre_si_mismo", MensajeSobreSiMismo);
        else if (objetivo.EstaActivo && !await db.Usuarios.AnyAsync(u =>
                     u.Id != objetivo.Id && u.Rol == Rol.Administrador && u.EstaActivo, ct))
            error = new ErrorAplicacion(TipoError.Conflicto, "ultimo_administrador", MensajeUltimoAdmin);
        if (error is null) return;

        Auditar(accion, ResultadosAuditoria.Denegado, objetivo.Id);
        await db.SaveChangesAsync(ct);
        throw error;
    }

    private async Task<Usuario> BuscarAsync(Guid id, CancellationToken ct) =>
        await db.Usuarios.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw ErrorAplicacion.NoEncontrado("el usuario");

    /// <summary>Defensa en profundidad: el endpoint ya exige el rol Administrador.</summary>
    private void ExigirAdministrador()
    {
        if (!usuario.EsAdministrador)
            throw new ErrorAplicacion(TipoError.Prohibido, "prohibido", "Solo el Administrador puede gestionar usuarios.");
    }

    private void Auditar(string accion, string resultado, Guid objetivoId) =>
        db.RegistrosAuditoria.Add(new RegistroAuditoria(reloj.Ahora, usuario.Id, accion, resultado,
            recurso: $"usuarios/{objetivoId}", ipOrigen: usuario.IpOrigen));

    private static ErrorAplicacion CorreoDuplicado() =>
        new(TipoError.Conflicto, "correo_duplicado", "Ya existe un usuario con ese correo.");

    public static bool CorreoValido(string? correo)
    {
        if (string.IsNullOrWhiteSpace(correo) || correo.Trim().Length > 254) return false;
        var limpio = correo.Trim();
        return MailAddress.TryCreate(limpio, out var dir) && dir.Address == limpio && dir.Host.Contains('.');
    }

    private static bool TryLeerRol(string? valor, out Rol rol)
    {
        rol = Rol.Cliente;
        foreach (var r in Enum.GetValues<Rol>())
            if (string.Equals(r.ToString(), valor?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                rol = r;
                return true;
            }
        return false;
    }

    private static Rol LeerRol(string valor) =>
        TryLeerRol(valor, out var rol) ? rol : throw ErrorAplicacion.Validacion("rol", "Use Cliente o Administrador.");

    public static UsuarioAdminDto ADto(Usuario u) => new(u.Id, u.Nombre, u.Correo, u.Rol.ToString(), u.EstaActivo,
        u.RecibirAlertasCorreo, u.CreadoEn, u.BloqueadoHasta);
}
