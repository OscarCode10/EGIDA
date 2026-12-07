using Egida.Application.Autenticacion;
using Egida.Application.Comun;
using Egida.Application.Usuarios;
using Egida.Domain.Auditoria;
using Egida.Domain.Usuarios;
using Microsoft.EntityFrameworkCore;

namespace Egida.Application.Tests.Usuarios;

/// <summary>T159: gestión de usuarios (reglas de administradores, política, auditoría y revocación).</summary>
public class GestionUsuariosTests
{
    private const string Clave = "Clave-Segura-2026";
    private readonly DbPrueba _db = DbPrueba.Nueva();
    private readonly SesionesFalsas _sesiones = new();
    private readonly RelojFijo _reloj = new();

    private ServicioUsuarios Servicio(Usuario actor) =>
        new(_db, new UsuarioPrueba(actor.Id, actor.Rol), new HasherFalso(), _sesiones, _reloj);

    [Fact]
    public async Task Crea_usuario_con_correo_normalizado_y_audita()
    {
        var admin = Semilla.CrearUsuario(_db, Rol.Administrador);

        var dto = await Servicio(admin).CrearAsync(new DatosUsuarioNuevo(" Nuevo ", "Nuevo@Egida.TEST", "cliente", Clave));

        Assert.Equal("nuevo@egida.test", dto.Correo);
        Assert.Equal("Cliente", dto.Rol);
        Assert.True(dto.Activo);
        var u = await _db.Usuarios.SingleAsync(x => x.Id == dto.Id);
        Assert.Equal("h:" + Clave, u.HashContrasena);
        Assert.True(await _db.RegistrosAuditoria.AnyAsync(r => r.Accion == AccionesAuditoria.UsuarioCreado
                                                               && r.Recurso == $"usuarios/{dto.Id}" && r.UsuarioId == admin.Id));
    }

    [Fact]
    public async Task Validaciones_de_alta_y_correo_duplicado()
    {
        var admin = Semilla.CrearUsuario(_db, Rol.Administrador);
        var s = Servicio(admin);

        var invalido = await Assert.ThrowsAsync<ErrorAplicacion>(() =>
            s.CrearAsync(new DatosUsuarioNuevo("", "no-es-correo", "Jefe", "debil")));
        var duplicado = await Assert.ThrowsAsync<ErrorAplicacion>(() =>
            s.CrearAsync(new DatosUsuarioNuevo("Otro", admin.Correo.ToUpperInvariant(), "Cliente", Clave)));

        Assert.Equal(TipoError.Validacion, invalido.Tipo);
        Assert.Equal(["nombre", "correo", "rol", "contrasena"], invalido.Errores!.Keys.OrderBy(k => k switch
        {
            "nombre" => 0, "correo" => 1, "rol" => 2, _ => 3,
        }));
        Assert.Equal("correo_duplicado", duplicado.Codigo);
        Assert.Equal(TipoError.Conflicto, duplicado.Tipo);
    }

    [Fact]
    public async Task Cliente_no_puede_gestionar_usuarios()
    {
        var c = Semilla.CrearUsuario(_db);

        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() => Servicio(c).ListarAsync(null, null, null));

        Assert.Equal(TipoError.Prohibido, ex.Tipo);
    }

    [Fact]
    public async Task Admin_no_puede_desactivarse_ni_quitarse_el_rol_a_si_mismo()
    {
        var admin = Semilla.CrearUsuario(_db, Rol.Administrador);
        Semilla.CrearUsuario(_db, Rol.Administrador);
        var s = Servicio(admin);

        var desactivar = await Assert.ThrowsAsync<ErrorAplicacion>(() => s.CambiarEstadoAsync(admin.Id, false));
        var quitarRol = await Assert.ThrowsAsync<ErrorAplicacion>(() =>
            s.EditarAsync(admin.Id, new DatosEdicionUsuario("Admin", "Cliente")));
        var renombrar = await s.EditarAsync(admin.Id, new DatosEdicionUsuario("Admin renombrado", "Administrador"));

        Assert.Equal("operacion_sobre_si_mismo", desactivar.Codigo);
        Assert.Equal("operacion_sobre_si_mismo", quitarRol.Codigo);
        Assert.Equal("Admin renombrado", renombrar.Nombre);
        Assert.True((await _db.Usuarios.SingleAsync(u => u.Id == admin.Id)).EstaActivo);
        Assert.Equal(2, await _db.RegistrosAuditoria.CountAsync(r => r.Resultado == ResultadosAuditoria.Denegado));
    }

    [Fact]
    public async Task Nunca_quedan_cero_administradores_activos()
    {
        var admin = Semilla.CrearUsuario(_db, Rol.Administrador);
        var otro = Semilla.CrearUsuario(_db, Rol.Administrador);
        var s = Servicio(admin);
        await s.CambiarEstadoAsync(otro.Id, false);
        // "otro" inactivo, solo queda "admin": simulamos que un tercero (otro admin) intenta degradarlo.
        await s.CambiarEstadoAsync(otro.Id, true);
        await Servicio(otro).CambiarEstadoAsync(admin.Id, false);

        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() =>
            Servicio(admin).EditarAsync(otro.Id, new DatosEdicionUsuario("Otro", "Cliente")));
        var ex2 = await Assert.ThrowsAsync<ErrorAplicacion>(() => Servicio(admin).CambiarEstadoAsync(otro.Id, false));

        Assert.Equal("ultimo_administrador", ex.Codigo);
        Assert.Equal(TipoError.Conflicto, ex.Tipo);
        Assert.Equal("ultimo_administrador", ex2.Codigo);
        Assert.Equal(Rol.Administrador, (await _db.Usuarios.SingleAsync(u => u.Id == otro.Id)).Rol);
    }

    [Fact]
    public async Task Desactivar_y_cambiar_rol_invalidan_la_sesion_y_auditan()
    {
        var admin = Semilla.CrearUsuario(_db, Rol.Administrador);
        var c = Semilla.CrearUsuario(_db);
        var s = Servicio(admin);

        await s.CambiarEstadoAsync(c.Id, false);
        await s.CambiarEstadoAsync(c.Id, false); // idempotente
        await s.EditarAsync(c.Id, new DatosEdicionUsuario("Cliente", "Administrador"));

        Assert.Equal([c.Id, c.Id], _sesiones.Invalidados);
        Assert.Equal(1, await _db.RegistrosAuditoria.CountAsync(r => r.Accion == AccionesAuditoria.UsuarioDesactivado));
        Assert.Equal(1, await _db.RegistrosAuditoria.CountAsync(r => r.Accion == AccionesAuditoria.UsuarioEditado));
    }

    [Fact]
    public async Task Restablecer_contrasena_valida_politica_y_desbloquea()
    {
        var admin = Semilla.CrearUsuario(_db, Rol.Administrador);
        var c = Semilla.CrearUsuario(_db, contrasena: "Vieja-Clave-2026");
        for (var i = 0; i < Usuario.MaxFallos; i++) c.RegistrarLoginFallido(_reloj.Ahora);
        _db.SaveChanges();
        var s = Servicio(admin);

        var debil = await Assert.ThrowsAsync<ErrorAplicacion>(() => s.RestablecerContrasenaAsync(c.Id, "corta"));
        await s.RestablecerContrasenaAsync(c.Id, Clave);
        var inexistente = await Assert.ThrowsAsync<ErrorAplicacion>(() => s.RestablecerContrasenaAsync(Guid.NewGuid(), Clave));

        Assert.True(debil.Errores!.ContainsKey("contrasena"));
        var u = await _db.Usuarios.SingleAsync(x => x.Id == c.Id);
        Assert.Equal("h:" + Clave, u.HashContrasena);
        Assert.False(u.EstaBloqueado(_reloj.Ahora));
        Assert.Equal(TipoError.NoEncontrado, inexistente.Tipo);
        Assert.True(await _db.RegistrosAuditoria.AnyAsync(r => r.Accion == AccionesAuditoria.ContrasenaRestablecida));
    }

    [Fact]
    public async Task Lista_con_filtros()
    {
        var admin = Semilla.CrearUsuario(_db, Rol.Administrador);
        var c = Semilla.CrearUsuario(_db);
        Semilla.CrearUsuario(_db);
        await Servicio(admin).CambiarEstadoAsync(c.Id, false);
        var s = Servicio(admin);

        Assert.Equal(3, (await s.ListarAsync(null, null, null)).Count);
        Assert.Equal(2, (await s.ListarAsync("cliente", null, null)).Count);
        Assert.Equal(c.Id, Assert.Single(await s.ListarAsync(null, false, null)).Id);
        Assert.Equal(c.Id, Assert.Single(await s.ListarAsync(null, null, c.Correo[..8].ToUpperInvariant())).Id);
        await Assert.ThrowsAsync<ErrorAplicacion>(() => s.ListarAsync("Jefe", null, null));
    }

    [Fact]
    public async Task Login_de_usuario_inactivo_da_mensaje_generico_y_se_audita_denegado()
    {
        var c = Semilla.CrearUsuario(_db, contrasena: Clave);
        c.Desactivar();
        _db.SaveChanges();

        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() =>
            new ServicioAutenticacion(_db, new HasherFalso(), new TokensFalsos(), _reloj).IniciarSesionAsync(c.Correo, Clave, "10.0.0.1"));

        Assert.Equal(ServicioAutenticacion.MensajeGenerico, ex.Message);
        Assert.Equal("credenciales_invalidas", ex.Codigo);
        var r = await _db.RegistrosAuditoria.SingleAsync();
        Assert.Equal(AccionesAuditoria.LoginFallido, r.Accion);
        Assert.Equal(ResultadosAuditoria.Denegado, r.Resultado);
    }
}
