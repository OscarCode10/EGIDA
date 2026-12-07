using System.Net;
using System.Net.Http.Json;
using Egida.Api.Tests.Infraestructura;
using Egida.Application.Comun;
using Egida.Domain.Auditoria;
using Egida.Domain.Usuarios;
using Egida.Infrastructure.Comun;
using Egida.Infrastructure.Persistencia;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Egida.Api.Tests.Autenticacion;

/// <summary>T029: login, /api/auth/yo y expiración del token.</summary>
[Collection(ColeccionApi.Nombre)]
public class LoginTests(FabricaApiEgida api)
{
    private static object Cuerpo(string? correo, string? contrasena) => new { correo, contrasena };

    [Theory]
    [InlineData(SembradorUsuarios.CorreoAdmin, "Administrador")]
    [InlineData(SembradorUsuarios.CorreoCliente, "Cliente")]
    public async Task Usuarios_semilla_inician_sesion(string correo, string rol)
    {
        var r = await api.ClienteAnonimo().PostAsJsonAsync("/api/auth/login",
            Cuerpo(correo, FabricaApiEgida.ContrasenaSemilla));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var login = await r.Content.ReadFromJsonAsync<RespuestaLogin>();
        Assert.False(string.IsNullOrWhiteSpace(login!.Token));
        Assert.True(login.ExpiraEn > DateTimeOffset.UtcNow);
        Assert.Equal(correo, login.Usuario.Correo);
        Assert.Equal(rol, login.Usuario.Rol);

        var yo = await api.ClienteConToken(login.Token).GetFromJsonAsync<UsuarioDto>("/api/auth/yo");
        Assert.Equal(login.Usuario.Id, yo!.Id);
    }

    [Fact]
    public async Task Credenciales_invalidas_responden_401_con_mensaje_generico()
    {
        var u = await api.CrearUsuarioAsync(Rol.Cliente, "Correcta-123");
        var http = api.ClienteAnonimo();

        var mala = await http.PostAsJsonAsync("/api/auth/login", Cuerpo(u.Correo, "otra"));
        var inexistente = await http.PostAsJsonAsync("/api/auth/login", Cuerpo("nadie@egida.test", "otra"));

        Assert.Equal(HttpStatusCode.Unauthorized, mala.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, inexistente.StatusCode);
        Assert.Equal("credenciales_invalidas", await FabricaApiEgida.CodigoAsync(mala));
        Assert.Equal("credenciales_invalidas", await FabricaApiEgida.CodigoAsync(inexistente));
        var auditados = await api.EnBdAsync(db => Task.FromResult(db.RegistrosAuditoria
            .Count(a => a.UsuarioId == u.Id && a.Accion == AccionesAuditoria.LoginFallido)));
        Assert.Equal(1, auditados);
    }

    [Theory]
    [InlineData(null, "x")]
    [InlineData("c@egida.test", null)]
    public async Task Campos_faltantes_responden_400_validacion(string? correo, string? contrasena)
    {
        var r = await api.ClienteAnonimo().PostAsJsonAsync("/api/auth/login", Cuerpo(correo, contrasena));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("validacion", await FabricaApiEgida.CodigoAsync(r));
    }

    [Fact]
    public async Task Tras_5_fallos_la_contrasena_correcta_tambien_responde_401()
    {
        var u = await api.CrearUsuarioAsync(Rol.Cliente, "Correcta-123");
        var http = api.ClienteAnonimo();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await http.PostAsJsonAsync("/api/auth/login", Cuerpo(u.Correo, "mala"))).StatusCode);

        var r = await http.PostAsJsonAsync("/api/auth/login", Cuerpo(u.Correo, "Correcta-123"));

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Equal("credenciales_invalidas", await FabricaApiEgida.CodigoAsync(r));
        var bloqueos = await api.EnBdAsync(db => Task.FromResult(db.RegistrosAuditoria
            .Count(a => a.UsuarioId == u.Id && a.Accion == AccionesAuditoria.CuentaBloqueada)));
        Assert.Equal(1, bloqueos);
    }

    [Fact]
    public async Task Yo_sin_token_responde_401()
    {
        var r = await api.ClienteAnonimo().GetAsync("/api/auth/yo");

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Token_expirado_responde_401()
    {
        var u = await api.CrearUsuarioAsync();
        var opciones = api.Services.GetRequiredService<IOptions<OpcionesJwt>>();
        var hace1Hora = new RelojFijo(DateTimeOffset.UtcNow.AddHours(-1));
        var (token, expira) = new GeneradorJwt(opciones, hace1Hora).Generar(u);
        Assert.True(expira < DateTimeOffset.UtcNow);

        var r = await api.ClienteConToken(token).GetAsync("/api/auth/yo");

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    private sealed class RelojFijo(DateTimeOffset ahora) : Application.Abstracciones.IReloj
    {
        public DateTimeOffset Ahora { get; } = ahora;
    }
}
