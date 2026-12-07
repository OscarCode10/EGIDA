using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Egida.Api.Tests.Infraestructura;
using Egida.Application.Autenticacion;
using Egida.Application.Comun;
using Egida.Domain.Auditoria;
using Egida.Domain.Usuarios;

namespace Egida.Api.Tests.Usuarios;

/// <summary>T160: /api/usuarios (solo Administrador), revocación de tokens y login de cuentas desactivadas.</summary>
[Collection(ColeccionApi.Nombre)]
public class UsuariosTests(FabricaApiEgida api)
{
    private const string Clave = "Clave-Segura-2026";

    private async Task<UsuarioAdminDto> CrearPorApiAsync(HttpClient admin, string rol = "Cliente")
    {
        var r = await admin.PostAsJsonAsync("/api/usuarios",
            new { nombre = "Usuario API", correo = $"{Guid.NewGuid():N}@egida.test", rol, contrasena = Clave });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Content.ReadFromJsonAsync<UsuarioAdminDto>())!;
    }

    private Task<HttpResponseMessage> LoginAsync(string correo, string contrasena) =>
        api.ClienteAnonimo().PostAsJsonAsync("/api/auth/login", new { correo, contrasena });

    [Fact]
    public async Task Cliente_recibe_403_en_todos_los_endpoints_de_usuarios()
    {
        var c = await api.CrearUsuarioAsync();
        var http = api.ClienteCon(c);
        var id = c.Id;

        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync("/api/usuarios")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsJsonAsync("/api/usuarios",
            new { nombre = "x", correo = "x@egida.test", rol = "Administrador", contrasena = Clave })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PutAsJsonAsync($"/api/usuarios/{id}",
            new { nombre = "x", rol = "Administrador" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PutAsJsonAsync($"/api/usuarios/{id}/estado", new { activo = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PutAsJsonAsync($"/api/usuarios/{id}/contrasena", new { contrasena = Clave })).StatusCode);
        Assert.Equal(Rol.Cliente, (await api.UsuarioPorCorreoAsync(c.Correo)).Rol);
    }

    [Fact]
    public async Task Admin_crea_usuario_que_puede_iniciar_sesion_y_valida_duplicado_y_politica()
    {
        var admin = api.ClienteCon(await api.CrearUsuarioAsync(Rol.Administrador));

        var nuevo = await CrearPorApiAsync(admin);
        var login = await LoginAsync(nuevo.Correo, Clave);
        var duplicado = await admin.PostAsJsonAsync("/api/usuarios",
            new { nombre = "Otro", correo = nuevo.Correo.ToUpperInvariant(), rol = "Cliente", contrasena = Clave });
        var debil = await admin.PostAsJsonAsync("/api/usuarios",
            new { nombre = "Otro", correo = $"{Guid.NewGuid():N}@egida.test", rol = "Cliente", contrasena = "corta" });
        var lista = await admin.GetFromJsonAsync<List<UsuarioAdminDto>>(
            $"/api/usuarios?busqueda={Uri.EscapeDataString(nuevo.Correo)}&rol=Cliente&activo=true");

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, duplicado.StatusCode);
        Assert.Equal("correo_duplicado", await FabricaApiEgida.CodigoAsync(duplicado));
        Assert.Equal(HttpStatusCode.BadRequest, debil.StatusCode);
        var errores = (await debil.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.True(errores.TryGetProperty("contrasena", out _));
        Assert.Equal(nuevo.Id, Assert.Single(lista!).Id);
    }

    [Fact]
    public async Task Desactivar_revoca_el_token_vigente_y_bloquea_el_login_con_mensaje_generico()
    {
        var admin = api.ClienteCon(await api.CrearUsuarioAsync(Rol.Administrador));
        var nuevo = await CrearPorApiAsync(admin);
        var token = (await (await LoginAsync(nuevo.Correo, Clave)).Content.ReadFromJsonAsync<RespuestaLogin>())!.Token;
        var sesion = api.ClienteConToken(token);
        Assert.Equal(HttpStatusCode.OK, (await sesion.GetAsync("/api/auth/yo")).StatusCode);

        var r = await admin.PutAsJsonAsync($"/api/usuarios/{nuevo.Id}/estado", new { activo = false });
        var tras = await sesion.GetAsync("/api/auth/yo");
        var login = await LoginAsync(nuevo.Correo, Clave);
        var problema = await login.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.False((await r.Content.ReadFromJsonAsync<UsuarioAdminDto>())!.Activo);
        Assert.Equal(HttpStatusCode.Unauthorized, tras.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.Equal(ServicioAutenticacion.MensajeGenerico, problema.GetProperty("title").GetString());
        Assert.True(await api.EnBdAsync(db => Task.FromResult(db.RegistrosAuditoria.Any(a =>
            a.UsuarioId == nuevo.Id && a.Accion == AccionesAuditoria.LoginFallido && a.Resultado == ResultadosAuditoria.Denegado))));

        await admin.PutAsJsonAsync($"/api/usuarios/{nuevo.Id}/estado", new { activo = true });
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(nuevo.Correo, Clave)).StatusCode);
    }

    [Fact]
    public async Task Cambio_de_rol_invalida_el_token_con_el_rol_anterior()
    {
        var admin = api.ClienteCon(await api.CrearUsuarioAsync(Rol.Administrador));
        var c = await api.CrearUsuarioAsync();
        var sesion = api.ClienteCon(c);
        Assert.Equal(HttpStatusCode.OK, (await sesion.GetAsync("/api/activos")).StatusCode);

        var r = await admin.PutAsJsonAsync($"/api/usuarios/{c.Id}", new { nombre = "Ascendido", rol = "Administrador" });

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await sesion.GetAsync("/api/activos")).StatusCode);
        var actualizado = await api.UsuarioPorCorreoAsync(c.Correo);
        Assert.Equal(HttpStatusCode.OK, (await api.ClienteCon(actualizado).GetAsync("/api/usuarios")).StatusCode);
    }

    [Fact]
    public async Task Admin_no_puede_desactivarse_ni_degradarse_a_si_mismo()
    {
        var yo = await api.CrearUsuarioAsync(Rol.Administrador);
        var http = api.ClienteCon(yo);

        var desactivar = await http.PutAsJsonAsync($"/api/usuarios/{yo.Id}/estado", new { activo = false });
        var degradar = await http.PutAsJsonAsync($"/api/usuarios/{yo.Id}", new { nombre = "Yo", rol = "Cliente" });

        Assert.Equal(HttpStatusCode.Conflict, desactivar.StatusCode);
        Assert.Equal("operacion_sobre_si_mismo", await FabricaApiEgida.CodigoAsync(desactivar));
        Assert.Equal(HttpStatusCode.Conflict, degradar.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/usuarios")).StatusCode);
    }

    [Fact]
    public async Task Restablecer_contrasena_y_recursos_inexistentes()
    {
        var admin = api.ClienteCon(await api.CrearUsuarioAsync(Rol.Administrador));
        var nuevo = await CrearPorApiAsync(admin);

        var r = await admin.PutAsJsonAsync($"/api/usuarios/{nuevo.Id}/contrasena", new { contrasena = "Otra-Clave-Segura-1" });
        var inexistente = await admin.PutAsJsonAsync($"/api/usuarios/{Guid.NewGuid()}/estado", new { activo = false });
        var sinActivo = await admin.PutAsJsonAsync($"/api/usuarios/{nuevo.Id}/estado", new { });

        Assert.Equal(HttpStatusCode.NoContent, r.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(nuevo.Correo, Clave)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(nuevo.Correo, "Otra-Clave-Segura-1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, inexistente.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, sinActivo.StatusCode);
    }
}
