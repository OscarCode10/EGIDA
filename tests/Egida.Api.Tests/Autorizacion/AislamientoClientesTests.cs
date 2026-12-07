using System.Net;
using System.Net.Http.Json;
using Egida.Api.Tests.Infraestructura;
using Egida.Application.Comun;
using Egida.Domain.Alertas;
using Egida.Domain.Auditoria;
using Egida.Domain.Escaneos;

namespace Egida.Api.Tests.Autorizacion;

/// <summary>T134 (SC-008): un cliente no ve ni opera recursos de otro; cada intento se audita.</summary>
[Collection(ColeccionApi.Nombre)]
public class AislamientoClientesTests(FabricaApiEgida api)
{
    [Fact]
    public async Task Cliente_recibe_404_sobre_recursos_ajenos_y_no_los_ve_en_listas()
    {
        var dueno = await api.CrearUsuarioAsync();
        var intruso = await api.CrearUsuarioAsync();
        var activo = await api.CrearActivoAsync(dueno.Id);
        var escaneo = await api.CrearEscaneoTerminadoAsync(activo.Id, dueno.Id, (Severidad.Alta, null, "SQLi"));
        await api.EnBdAsync(async db =>
        {
            db.Alertas.Add(new Alerta(escaneo.Id, dueno.Id, dueno.Correo, 1, 0, "r", DateTimeOffset.UtcNow));
            await db.SaveChangesAsync();
        });
        var http = api.ClienteCon(intruso);

        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/activos/{activo.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.PostAsync($"/api/activos/{activo.Id}/escaneos", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/escaneos/{escaneo.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/escaneos/{escaneo.Id}/hallazgos")).StatusCode);

        Assert.Empty((await http.GetFromJsonAsync<List<ActivoDto>>("/api/activos"))!);
        Assert.Empty((await http.GetFromJsonAsync<List<EscaneoDto>>("/api/escaneos"))!);
        Assert.Empty((await http.GetFromJsonAsync<List<EscaneoDto>>($"/api/escaneos?activoId={activo.Id}"))!);
        Assert.Empty((await http.GetFromJsonAsync<List<AlertaDto>>("/api/alertas"))!);
        var dashboard = await http.GetFromJsonAsync<DashboardDto>("/api/dashboard");
        Assert.Equal(0, dashboard!.TotalActivos);
        Assert.Empty(dashboard.EscaneosRecientes);
        Assert.Empty(dashboard.AlertasRecientes);
        Assert.Equal(ConteoSeveridadDto.Cero, dashboard.HallazgosPorSeveridad);

        var denegados = await api.EnBdAsync(db => Task.FromResult(db.RegistrosAuditoria
            .Where(a => a.UsuarioId == intruso.Id && a.Accion == AccionesAuditoria.AccesoDenegado)
            .Select(a => a.Recurso).ToList()));
        Assert.Equal(4, denegados.Count);
        Assert.Equal(2, denegados.Count(r => r == $"activos/{activo.Id}"));
        Assert.Equal(2, denegados.Count(r => r == $"escaneos/{escaneo.Id}"));

        // El dueño sigue sin escaneos nuevos.
        Assert.Equal(1, await api.EnBdAsync(db => Task.FromResult(db.Escaneos.Count(e => e.ActivoId == activo.Id))));
    }

    [Fact]
    public async Task Recurso_inexistente_responde_404_sin_auditar_acceso_denegado()
    {
        var u = await api.CrearUsuarioAsync();

        var r = await api.ClienteCon(u).GetAsync($"/api/escaneos/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.False(await api.EnBdAsync(db => Task.FromResult(db.RegistrosAuditoria.Any(a =>
            a.UsuarioId == u.Id && a.Accion == AccionesAuditoria.AccesoDenegado))));
    }
}
