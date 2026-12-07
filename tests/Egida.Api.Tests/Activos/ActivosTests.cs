using System.Net;
using System.Net.Http.Json;
using Egida.Api.Tests.Infraestructura;
using Egida.Application.Comun;
using Egida.Domain.Auditoria;
using Egida.Domain.Usuarios;

namespace Egida.Api.Tests.Activos;

/// <summary>T050: registro y consulta de activos (FR-008 a FR-011).</summary>
[Collection(ColeccionApi.Nombre)]
public class ActivosTests(FabricaApiEgida api)
{
    [Fact]
    public async Task Registrar_responde_201_con_location_y_audita()
    {
        var u = await api.CrearUsuarioAsync();
        var http = api.ClienteCon(u);

        var r = await http.PostAsJsonAsync("/api/activos", new { nombre = "Mi tienda", url = "HTTP://Juice-Shop:3000/" });

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var activo = await r.Content.ReadFromJsonAsync<ActivoDto>();
        Assert.Equal($"/api/activos/{activo!.Id}", r.Headers.Location!.OriginalString);
        Assert.Equal("http://juice-shop:3000", activo.Url);
        Assert.Equal(u.Id, activo.Propietario.Id);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(r.Headers.Location)).StatusCode);
        Assert.True(await api.EnBdAsync(db => Task.FromResult(db.RegistrosAuditoria.Any(a =>
            a.UsuarioId == u.Id && a.Accion == AccionesAuditoria.ActivoRegistrado))));
    }

    [Theory]
    [InlineData("", "http://juice-shop:3000")]
    [InlineData("Nombre", "no-es-url")]
    [InlineData("Nombre", "ftp://juice-shop:3000")]
    public async Task Datos_invalidos_responden_400_validacion(string nombre, string url)
    {
        var r = await api.ClienteCon(await api.CrearUsuarioAsync()).PostAsJsonAsync("/api/activos", new { nombre, url });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("validacion", await FabricaApiEgida.CodigoAsync(r));
    }

    [Fact]
    public async Task Objetivo_fuera_de_la_lista_blanca_responde_400_objetivo_no_autorizado()
    {
        var r = await api.ClienteCon(await api.CrearUsuarioAsync())
            .PostAsJsonAsync("/api/activos", new { nombre = "Externo", url = "https://ejemplo.com" });

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("objetivo_no_autorizado", await FabricaApiEgida.CodigoAsync(r));
    }

    [Fact]
    public async Task Duplicado_responde_409_activo_duplicado()
    {
        var http = api.ClienteCon(await api.CrearUsuarioAsync());
        await http.PostAsJsonAsync("/api/activos", new { nombre = "A", url = "http://juice-shop:3000" });

        var r = await http.PostAsJsonAsync("/api/activos", new { nombre = "B", url = "http://juice-shop:3000/" });

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("activo_duplicado", await FabricaApiEgida.CodigoAsync(r));
    }

    [Fact]
    public async Task Administrador_no_registra_activos_403()
    {
        var r = await api.ClienteCon(await api.CrearUsuarioAsync(Rol.Administrador))
            .PostAsJsonAsync("/api/activos", new { nombre = "A", url = "http://juice-shop:3000" });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Listar_incluye_ultimo_escaneo_o_null()
    {
        var u = await api.CrearUsuarioAsync();
        var sinEscaneo = await api.CrearActivoAsync(u.Id, "http://juice-shop:3000/a", "Sin escaneo");
        var conEscaneo = await api.CrearActivoAsync(u.Id, "http://juice-shop:3000/b", "Con escaneo");
        var escaneo = await api.CrearEscaneoTerminadoAsync(conEscaneo.Id, u.Id);

        var lista = await api.ClienteCon(u).GetFromJsonAsync<List<ActivoDto>>("/api/activos");

        Assert.Equal(2, lista!.Count);
        Assert.Null(lista.Single(a => a.Id == sinEscaneo.Id).UltimoEscaneo);
        var ultimo = lista.Single(a => a.Id == conEscaneo.Id).UltimoEscaneo;
        Assert.Equal(escaneo.Id, ultimo!.Id);
        Assert.Equal("Terminado", ultimo.Estado);
    }

    [Fact]
    public async Task Objetivos_permitidos_responde_200_con_la_lista_blanca()
    {
        var lista = await api.ClienteCon(await api.CrearUsuarioAsync())
            .GetFromJsonAsync<List<ObjetivoDto>>("/api/objetivos-permitidos");

        var objetivo = Assert.Single(lista!);
        Assert.Equal(FabricaApiEgida.ObjetivoPermitido, objetivo.Url);
        Assert.Equal("Juice Shop", objetivo.Nombre);
    }
}
