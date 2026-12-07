using System.Net;
using System.Net.Http.Json;
using Egida.Api.Tests.Infraestructura;
using Egida.Application.Comun;
using Egida.Domain.Escaneos;
using Egida.Domain.Usuarios;

namespace Egida.Api.Tests.Metricas;

/// <summary>T151: GET /api/metricas sobre PostgreSQL, con aislamiento entre clientes.</summary>
[Collection(ColeccionApi.Nombre)]
public class MetricasTests(FabricaApiEgida api)
{
    [Fact]
    public async Task Cliente_solo_ve_metricas_de_sus_escaneos()
    {
        var a = await api.CrearUsuarioAsync();
        var b = await api.CrearUsuarioAsync();
        var activoA = await api.CrearActivoAsync(a.Id);
        var activoB = await api.CrearActivoAsync(b.Id);
        await api.CrearEscaneoTerminadoAsync(activoA.Id, a.Id, (Severidad.Alta, PrioridadIA.Alta, "SQLi"),
            (Severidad.Media, null, "XSS"));
        await api.CrearEscaneoTerminadoAsync(activoB.Id, b.Id, (Severidad.Alta, null, "SQLi"),
            (Severidad.Alta, null, "SQLi 2"), (Severidad.Baja, null, "Cabecera"));

        var m = await api.ClienteCon(a).GetFromJsonAsync<MetricasDto>("/api/metricas");

        Assert.Equal(new ConteoSeveridadDto(1, 1, 0, 0), m!.PorSeveridad);
        Assert.Equal(2, m.PorCategoria.Single(c => c.Codigo == "A05").Total);
        var punto = Assert.Single(m.Evolucion);
        Assert.Equal(activoA.Nombre, punto.Activo);
        Assert.Equal(new PrioridadIAMetricaDto(1, 0, 0, 1), m.PrioridadIA);
        Assert.Equal(1, m.Totales.Activos);
        Assert.Equal(1, m.DuracionPorPerfil.Single(p => p.Perfil == "Rapido").Escaneos);
    }

    [Fact]
    public async Task Administrador_ve_metricas_globales_y_rango_vacio()
    {
        var admin = await api.CrearUsuarioAsync(Rol.Administrador);
        var c = await api.CrearUsuarioAsync();
        await api.CrearEscaneoTerminadoAsync((await api.CrearActivoAsync(c.Id)).Id, c.Id, (Severidad.Alta, null, "SQLi"));
        var http = api.ClienteCon(admin);
        var futuro = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(1).ToString("O"));

        var global = await http.GetFromJsonAsync<MetricasDto>("/api/metricas");
        var vacio = await http.GetFromJsonAsync<MetricasDto>($"/api/metricas?desde={futuro}");

        Assert.True(global!.PorSeveridad.Alta >= 1);
        Assert.True(global.Totales.EscaneosTerminados >= 1);
        Assert.Equal(0, vacio!.Totales.Escaneos);
        Assert.Empty(vacio.Evolucion);
    }

    [Fact]
    public async Task Rango_invalido_400_y_sin_sesion_401()
    {
        var u = await api.CrearUsuarioAsync();

        var r = await api.ClienteCon(u).GetAsync("/api/metricas?desde=2026-12-31T00:00:00Z&hasta=2026-01-01T00:00:00Z");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.ClienteAnonimo().GetAsync("/api/metricas")).StatusCode);
    }
}
