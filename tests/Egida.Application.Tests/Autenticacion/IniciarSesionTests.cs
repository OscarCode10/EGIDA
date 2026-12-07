using Egida.Application.Autenticacion;
using Egida.Application.Comun;
using Egida.Domain.Auditoria;
using Egida.Domain.Usuarios;
using Microsoft.EntityFrameworkCore;

namespace Egida.Application.Tests.Autenticacion;

/// <summary>T028: caso de uso IniciarSesion (FR-001, FR-005, FR-007).</summary>
public class IniciarSesionTests
{
    private readonly DbPrueba _db = DbPrueba.Nueva();
    private readonly RelojFijo _reloj = new();

    private ServicioAutenticacion Servicio() => new(_db, new HasherFalso(), new TokensFalsos(), _reloj);

    [Fact]
    public async Task Exito_devuelve_token_y_audita_login_exitoso()
    {
        var u = Semilla.CrearUsuario(_db, Rol.Cliente, "secreta");

        var r = await Servicio().IniciarSesionAsync("  " + u.Correo.ToUpperInvariant() + " ", "secreta", "10.0.0.1");

        Assert.Equal("token-" + u.Id, r.Token);
        Assert.Equal(u.Id, r.Usuario.Id);
        Assert.Equal("Cliente", r.Usuario.Rol);
        var auditoria = Assert.Single(await _db.RegistrosAuditoria.ToListAsync());
        Assert.Equal(AccionesAuditoria.LoginExitoso, auditoria.Accion);
        Assert.Equal(ResultadosAuditoria.Exito, auditoria.Resultado);
        Assert.Equal(u.Id, auditoria.UsuarioId);
        Assert.Equal("10.0.0.1", auditoria.IpOrigen);
    }

    [Fact]
    public async Task Contrasena_erronea_responde_credenciales_invalidas_y_audita_fallo()
    {
        var u = Semilla.CrearUsuario(_db, Rol.Cliente, "secreta");

        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() => Servicio().IniciarSesionAsync(u.Correo, "otra", null));

        Assert.Equal(TipoError.NoAutorizado, ex.Tipo);
        Assert.Equal("credenciales_invalidas", ex.Codigo);
        Assert.Equal(ServicioAutenticacion.MensajeGenerico, ex.Message);
        var auditoria = Assert.Single(await _db.RegistrosAuditoria.ToListAsync());
        Assert.Equal(AccionesAuditoria.LoginFallido, auditoria.Accion);
        Assert.Equal(u.Id, auditoria.UsuarioId);
        Assert.Equal(1, (await _db.Usuarios.SingleAsync()).IntentosFallidos);
    }

    [Fact]
    public async Task Correo_inexistente_da_el_mismo_error_sin_usuario_y_con_correo_intentado()
    {
        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() =>
            Servicio().IniciarSesionAsync("Nadie@Egida.test", "x", "10.0.0.2"));

        Assert.Equal("credenciales_invalidas", ex.Codigo);
        Assert.Equal(ServicioAutenticacion.MensajeGenerico, ex.Message);
        var auditoria = Assert.Single(await _db.RegistrosAuditoria.ToListAsync());
        Assert.Equal(AccionesAuditoria.LoginFallido, auditoria.Accion);
        Assert.Null(auditoria.UsuarioId);
        Assert.Equal("nadie@egida.test", auditoria.CorreoIntentado);
    }

    [Fact]
    public async Task Quinto_fallo_bloquea_audita_cuenta_bloqueada_y_luego_rechaza_la_contrasena_correcta()
    {
        var u = Semilla.CrearUsuario(_db, Rol.Cliente, "secreta");
        for (var i = 0; i < 5; i++)
            await Assert.ThrowsAsync<ErrorAplicacion>(() => Servicio().IniciarSesionAsync(u.Correo, "mala", null));

        var bloqueo = Assert.Single(await _db.RegistrosAuditoria
            .Where(r => r.Accion == AccionesAuditoria.CuentaBloqueada).ToListAsync());
        Assert.Equal(u.Id, bloqueo.UsuarioId);

        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() => Servicio().IniciarSesionAsync(u.Correo, "secreta", null));
        Assert.Equal("credenciales_invalidas", ex.Codigo);
        Assert.Equal(ServicioAutenticacion.MensajeGenerico, ex.Message);
        Assert.Contains(await _db.RegistrosAuditoria.ToListAsync(),
            r => r.Accion == AccionesAuditoria.LoginFallido && r.Resultado == ResultadosAuditoria.Denegado);

        // Pasados los 15 minutos vuelve a entrar.
        _reloj.Ahora = _reloj.Ahora.AddMinutes(15);
        var r = await Servicio().IniciarSesionAsync(u.Correo, "secreta", null);
        Assert.Equal(u.Id, r.Usuario.Id);
    }

    [Theory]
    [InlineData(null, "x", "correo")]
    [InlineData("  ", "x", "correo")]
    [InlineData("c@egida.test", "", "contrasena")]
    public async Task Campos_faltantes_dan_error_de_validacion(string? correo, string? contrasena, string campo)
    {
        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() => Servicio().IniciarSesionAsync(correo, contrasena, null));

        Assert.Equal(TipoError.Validacion, ex.Tipo);
        Assert.Equal("validacion", ex.Codigo);
        Assert.True(ex.Errores!.ContainsKey(campo));
        Assert.Empty(await _db.RegistrosAuditoria.ToListAsync());
    }
}
