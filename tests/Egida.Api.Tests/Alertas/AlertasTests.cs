using System.Net.Http.Json;
using Egida.Api.Tests.Infraestructura;
using Egida.Application.Comun;
using Egida.Domain.Alertas;
using Egida.Domain.Escaneos;
using Egida.Domain.Usuarios;
using Microsoft.EntityFrameworkCore;

namespace Egida.Api.Tests.Alertas;

/// <summary>T118: listado de alertas por alcance y unicidad por escaneo (FR-027, FR-030).</summary>
[Collection(ColeccionApi.Nombre)]
public class AlertasTests(FabricaApiEgida api)
{
    private Task<Alerta> CrearAlertaAsync(Usuario dueno, Guid escaneoId) => api.EnBdAsync(async db =>
    {
        var a = new Alerta(escaneoId, dueno.Id, dueno.Correo, 1, 0, "1 hallazgo(s) de severidad Alta", DateTimeOffset.UtcNow);
        db.Alertas.Add(a);
        await db.SaveChangesAsync();
        return a;
    });

    private async Task<Guid> EscaneoConAltaAsync(Usuario dueno, string url) =>
        (await api.CrearEscaneoTerminadoAsync((await api.CrearActivoAsync(dueno.Id, url)).Id, dueno.Id,
            (Severidad.Alta, null, "SQLi"))).Id;

    [Fact]
    public async Task Cliente_solo_ve_sus_alertas_con_estado_de_envio_y_limite()
    {
        var a = await api.CrearUsuarioAsync();
        var b = await api.CrearUsuarioAsync();
        for (var i = 0; i < 3; i++) await CrearAlertaAsync(a, await EscaneoConAltaAsync(a, $"http://juice-shop:3000/{i}"));
        var ajena = await CrearAlertaAsync(b, await EscaneoConAltaAsync(b, "http://juice-shop:3000"));
        var http = api.ClienteCon(a);

        var todas = await http.GetFromJsonAsync<List<AlertaDto>>("/api/alertas");
        var dos = await http.GetFromJsonAsync<List<AlertaDto>>("/api/alertas?limite=2");

        Assert.Equal(3, todas!.Count);
        Assert.DoesNotContain(todas, x => x.Id == ajena.Id);
        Assert.All(todas, x =>
        {
            Assert.Equal("Pendiente", x.EstadoEnvio);
            Assert.Equal(a.Id, x.Destinatario.Id);
        });
        Assert.Equal(2, dos!.Count);
        Assert.Equal(todas.OrderByDescending(x => x.CreadaEn).Select(x => x.Id), todas.Select(x => x.Id));
    }

    [Fact]
    public async Task Indice_unico_impide_dos_alertas_del_mismo_escaneo()
    {
        var a = await api.CrearUsuarioAsync();
        var escaneoId = await EscaneoConAltaAsync(a, "http://juice-shop:3000");
        await CrearAlertaAsync(a, escaneoId);

        await Assert.ThrowsAsync<DbUpdateException>(() => CrearAlertaAsync(a, escaneoId));
    }
}
