using System.Net;
using System.Net.Http.Json;
using Egida.Api.Tests.Infraestructura;
using Egida.Application.Comun;
using Egida.Domain.Escaneos;

namespace Egida.Api.Tests.Escaneos;

/// <summary>T051: solicitud de escaneo (FR-012, FR-015) y listado.</summary>
[Collection(ColeccionApi.Nombre)]
public class SolicitarEscaneoTests(FabricaApiEgida api)
{
    [Fact]
    public async Task Solicitar_responde_202_pendiente_y_el_segundo_409()
    {
        var u = await api.CrearUsuarioAsync();
        var activo = await api.CrearActivoAsync(u.Id);
        var http = api.ClienteCon(u);

        var r = await http.PostAsync($"/api/activos/{activo.Id}/escaneos", null);

        Assert.Equal(HttpStatusCode.Accepted, r.StatusCode);
        var dto = await r.Content.ReadFromJsonAsync<EscaneoSolicitadoDto>();
        Assert.Equal("Pendiente", dto!.Estado);
        Assert.Equal(activo.Id, dto.ActivoId);
        Assert.Equal("Cliente", dto.SolicitadoPor.Rol);
        Assert.Equal($"/api/escaneos/{dto.Id}", r.Headers.Location!.OriginalString);

        var segundo = await http.PostAsync($"/api/activos/{activo.Id}/escaneos", null);
        Assert.Equal(HttpStatusCode.Conflict, segundo.StatusCode);
        Assert.Equal("escaneo_en_curso", await FabricaApiEgida.CodigoAsync(segundo));
    }

    [Fact]
    public async Task Dos_solicitudes_simultaneas_solo_una_es_aceptada()
    {
        var u = await api.CrearUsuarioAsync();
        var activo = await api.CrearActivoAsync(u.Id);

        for (var ronda = 0; ronda < 3; ronda++)
        {
            var respuestas = await Task.WhenAll(Enumerable.Range(0, 4)
                .Select(_ => api.ClienteCon(u).PostAsync($"/api/activos/{activo.Id}/escaneos", null)));

            Assert.Single(respuestas, x => x.StatusCode == HttpStatusCode.Accepted);
            Assert.All(respuestas.Where(x => x.StatusCode != HttpStatusCode.Accepted),
                x => Assert.Equal(HttpStatusCode.Conflict, x.StatusCode));
            var activos = await api.EnBdAsync(db => Task.FromResult(db.Escaneos.Count(e => e.ActivoId == activo.Id &&
                (e.Estado == EstadoEscaneo.Pendiente || e.Estado == EstadoEscaneo.EnCurso))));
            Assert.Equal(1, activos);

            // Libera el activo para la siguiente ronda.
            await api.EnBdAsync(async db =>
            {
                var e = db.Escaneos.Single(x => x.ActivoId == activo.Id && x.Estado == EstadoEscaneo.Pendiente);
                e.Fallar(MotivosFallo.Interrumpido, DateTimeOffset.UtcNow);
                await db.SaveChangesAsync();
            });
        }
    }

    [Fact]
    public async Task Solicitar_sobre_activo_inexistente_responde_404()
    {
        var r = await api.ClienteCon(await api.CrearUsuarioAsync()).PostAsync($"/api/activos/{Guid.NewGuid()}/escaneos", null);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Solicitar_si_el_objetivo_ya_no_esta_en_la_lista_blanca_responde_400()
    {
        var u = await api.CrearUsuarioAsync();
        var activo = await api.CrearActivoAsync(u.Id, "http://antiguo-objetivo:8080");

        var r = await api.ClienteCon(u).PostAsync($"/api/activos/{activo.Id}/escaneos", null);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("objetivo_no_autorizado", await FabricaApiEgida.CodigoAsync(r));
    }

    [Fact]
    public async Task Listar_por_activo_ordena_desc_con_limite_por_defecto_20_y_maximo_100()
    {
        var u = await api.CrearUsuarioAsync();
        var activo = await api.CrearActivoAsync(u.Id);
        await api.EnBdAsync(async db =>
        {
            var t0 = DateTimeOffset.UtcNow.AddDays(-1);
            for (var i = 0; i < 105; i++)
            {
                var e = new Escaneo(activo.Id, u.Id, t0.AddMinutes(i));
                e.Fallar(MotivosFallo.Interrumpido, t0.AddMinutes(i));
                db.Escaneos.Add(e);
            }
            await db.SaveChangesAsync();
        });
        var http = api.ClienteCon(u);

        var porDefecto = await http.GetFromJsonAsync<List<EscaneoDto>>($"/api/escaneos?activoId={activo.Id}");
        var maximo = await http.GetFromJsonAsync<List<EscaneoDto>>($"/api/escaneos?activoId={activo.Id}&limite=500");
        var tres = await http.GetFromJsonAsync<List<EscaneoDto>>($"/api/escaneos?activoId={activo.Id}&limite=3");

        Assert.Equal(20, porDefecto!.Count);
        Assert.Equal(100, maximo!.Count);
        Assert.Equal(3, tres!.Count);
        Assert.Equal(porDefecto.OrderByDescending(e => e.SolicitadoEn).Select(e => e.Id), porDefecto.Select(e => e.Id));
        Assert.All(maximo, e => Assert.Equal(activo.Id, e.Activo.Id));
    }
}
