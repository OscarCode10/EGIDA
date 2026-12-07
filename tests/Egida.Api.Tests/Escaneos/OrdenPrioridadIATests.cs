using System.Net.Http.Json;
using Egida.Api.Tests.Infraestructura;
using Egida.Application.Comun;
using Egida.Domain.Escaneos;

namespace Egida.Api.Tests.Escaneos;

/// <summary>T099: orden=prioridadIA → Alta, Media, Baja, pendientes; dentro de cada grupo, severidad desc.</summary>
[Collection(ColeccionApi.Nombre)]
public class OrdenPrioridadIATests(FabricaApiEgida api)
{
    [Fact]
    public async Task Ordena_por_prioridad_ia_y_luego_por_severidad()
    {
        var u = await api.CrearUsuarioAsync();
        var escaneo = await api.CrearEscaneoTerminadoAsync((await api.CrearActivoAsync(u.Id)).Id, u.Id,
            (Severidad.Alta, null, "pend-alta"),
            (Severidad.Baja, PrioridadIA.Media, "media-baja"),
            (Severidad.Media, PrioridadIA.Alta, "alta-media"),
            (Severidad.Informativa, null, "pend-info"),
            (Severidad.Alta, PrioridadIA.Baja, "baja-alta"),
            (Severidad.Alta, PrioridadIA.Alta, "alta-alta"),
            (Severidad.Alta, PrioridadIA.Media, "media-alta"));

        var lista = await api.ClienteCon(u)
            .GetFromJsonAsync<List<HallazgoDto>>($"/api/escaneos/{escaneo.Id}/hallazgos?orden=prioridadIA");

        Assert.Equal(new[] { "alta-alta", "alta-media", "media-alta", "media-baja", "baja-alta", "pend-alta", "pend-info" },
            lista!.Select(h => h.Nombre));
    }
}
