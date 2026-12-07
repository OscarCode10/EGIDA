using System.Net;
using System.Net.Http.Json;
using Egida.Api.Tests.Infraestructura;
using Egida.Application.Comun;
using Egida.Domain.Auditoria;
using Egida.Domain.Usuarios;

namespace Egida.Api.Tests.Auditoria;

/// <summary>T147: GET /api/auditoria con alcance por rol (aislamiento entre clientes), filtros y paginación.</summary>
[Collection(ColeccionApi.Nombre)]
public class AuditoriaTests(FabricaApiEgida api)
{
    private Task RegistrarAsync(Guid usuarioId, string accion, string resultado = ResultadosAuditoria.Exito) =>
        api.EnBdAsync(async db =>
        {
            db.RegistrosAuditoria.Add(new RegistroAuditoria(DateTimeOffset.UtcNow, usuarioId, accion, resultado,
                recurso: "pruebas", ipOrigen: "10.9.9.9"));
            await db.SaveChangesAsync();
        });

    [Fact]
    public async Task Cliente_solo_ve_sus_registros_aunque_filtre_por_correo_ajeno()
    {
        var a = await api.CrearUsuarioAsync();
        var b = await api.CrearUsuarioAsync();
        await RegistrarAsync(a.Id, AccionesAuditoria.ActivoRegistrado);
        await RegistrarAsync(b.Id, AccionesAuditoria.ActivoRegistrado);
        await RegistrarAsync(b.Id, AccionesAuditoria.LoginExitoso);
        var http = api.ClienteCon(a);

        var propios = await http.GetFromJsonAsync<PaginaDto<RegistroAuditoriaDto>>("/api/auditoria");
        var ajenos = await http.GetFromJsonAsync<PaginaDto<RegistroAuditoriaDto>>(
            $"/api/auditoria?correo={Uri.EscapeDataString(b.Correo)}");

        Assert.Equal(1, propios!.Total);
        Assert.All(propios.Elementos, r => Assert.Equal(a.Id, r.Usuario!.Id));
        Assert.Equal(0, ajenos!.Total);
        Assert.Empty(ajenos.Elementos);
    }

    [Fact]
    public async Task Administrador_ve_registros_de_todos_con_filtros_y_paginacion()
    {
        var admin = await api.CrearUsuarioAsync(Rol.Administrador);
        var c = await api.CrearUsuarioAsync();
        await RegistrarAsync(c.Id, AccionesAuditoria.LoginExitoso);
        await RegistrarAsync(c.Id, AccionesAuditoria.LoginFallido, ResultadosAuditoria.Fallo);
        await RegistrarAsync(c.Id, AccionesAuditoria.LoginFallido, ResultadosAuditoria.Fallo);
        var http = api.ClienteCon(admin);
        var correo = Uri.EscapeDataString(c.Correo);

        var todos = await http.GetFromJsonAsync<PaginaDto<RegistroAuditoriaDto>>($"/api/auditoria?correo={correo}");
        var fallos = await http.GetFromJsonAsync<PaginaDto<RegistroAuditoriaDto>>(
            $"/api/auditoria?correo={correo}&accion=LoginFallido&resultado=Fallo&tamano=1&pagina=2");
        var futuro = await http.GetFromJsonAsync<PaginaDto<RegistroAuditoriaDto>>(
            $"/api/auditoria?correo={correo}&desde={Uri.EscapeDataString(DateTimeOffset.UtcNow.AddHours(1).ToString("O"))}");

        Assert.Equal(3, todos!.Total);
        Assert.All(todos.Elementos, r => Assert.Equal(c.Correo, r.Usuario!.Correo));
        Assert.Equal(2, fallos!.Total);
        Assert.Equal(2, fallos.Pagina);
        Assert.Single(fallos.Elementos);
        Assert.Equal(0, futuro!.Total);
    }

    [Fact]
    public async Task Tamano_se_limita_a_100_y_filtros_invalidos_dan_400()
    {
        var http = api.ClienteCon(await api.CrearUsuarioAsync(Rol.Administrador));

        var pagina = await http.GetFromJsonAsync<PaginaDto<RegistroAuditoriaDto>>("/api/auditoria?tamano=1000");
        var malaAccion = await http.GetAsync("/api/auditoria?accion=Borrar");
        var malRango = await http.GetAsync("/api/auditoria?desde=2026-12-31T00:00:00Z&hasta=2026-01-01T00:00:00Z");

        Assert.Equal(100, pagina!.Tamano);
        Assert.Equal(HttpStatusCode.BadRequest, malaAccion.StatusCode);
        Assert.Equal("validacion", await FabricaApiEgida.CodigoAsync(malaAccion));
        Assert.Equal(HttpStatusCode.BadRequest, malRango.StatusCode);
    }

    [Fact]
    public async Task Sin_sesion_responde_401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.ClienteAnonimo().GetAsync("/api/auditoria")).StatusCode);
    }

    [Fact]
    public async Task El_login_queda_visible_para_el_propio_cliente()
    {
        var u = await api.CrearUsuarioAsync(Rol.Cliente, "Clave-De-Prueba-123");
        var login = await api.ClienteAnonimo().PostAsJsonAsync("/api/auth/login",
            new { correo = u.Correo, contrasena = "Clave-De-Prueba-123" });
        login.EnsureSuccessStatusCode();

        var pagina = await api.ClienteCon(u).GetFromJsonAsync<PaginaDto<RegistroAuditoriaDto>>(
            "/api/auditoria?accion=LoginExitoso");

        var r = Assert.Single(pagina!.Elementos);
        Assert.Equal(ResultadosAuditoria.Exito, r.Resultado);
        Assert.Equal("auth/login", r.Recurso);
    }
}
