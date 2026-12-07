using System.Net.Http.Json;
using System.Text.Json;
using Egida.Api.Tests.Infraestructura;
using Egida.Domain.Escaneos;

namespace Egida.Api.Tests.Dashboard;

/// <summary>T130: GET /api/dashboard con el formato del contrato.</summary>
[Collection(ColeccionApi.Nombre)]
public class DashboardTests(FabricaApiEgida api)
{
    [Fact]
    public async Task Responde_con_el_formato_del_contrato()
    {
        var u = await api.CrearUsuarioAsync();
        var activo = await api.CrearActivoAsync(u.Id);
        await api.CrearEscaneoTerminadoAsync(activo.Id, u.Id, (Severidad.Alta, null, "a"), (Severidad.Baja, null, "b"));

        var json = await api.ClienteCon(u).GetFromJsonAsync<JsonElement>("/api/dashboard");

        Assert.Equal(1, json.GetProperty("totalActivos").GetInt32());
        var conteo = json.GetProperty("hallazgosPorSeveridad");
        Assert.Equal(1, conteo.GetProperty("alta").GetInt32());
        Assert.Equal(0, conteo.GetProperty("media").GetInt32());
        Assert.Equal(1, conteo.GetProperty("baja").GetInt32());
        Assert.Equal(0, conteo.GetProperty("informativa").GetInt32());
        Assert.Equal(JsonValueKind.Array, json.GetProperty("alertasRecientes").ValueKind);
        var escaneo = Assert.Single(json.GetProperty("escaneosRecientes").EnumerateArray());
        foreach (var campo in new[] { "id", "activo", "estado", "solicitadoEn", "iniciadoEn", "finalizadoEn", "motivoFallo",
                     "totalHallazgos", "conteoPorSeveridad" })
            Assert.True(escaneo.TryGetProperty(campo, out _), $"Falta el campo {campo}");
        Assert.Equal(u.Id, escaneo.GetProperty("activo").GetProperty("propietario").GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Cliente_nuevo_tiene_todo_en_cero()
    {
        var json = await api.ClienteCon(await api.CrearUsuarioAsync()).GetFromJsonAsync<JsonElement>("/api/dashboard");

        Assert.Equal(0, json.GetProperty("totalActivos").GetInt32());
        Assert.Equal(0, json.GetProperty("escaneosRecientes").GetArrayLength());
        Assert.Equal(0, json.GetProperty("alertasRecientes").GetArrayLength());
        Assert.Equal(0, json.GetProperty("hallazgosPorSeveridad").GetProperty("alta").GetInt32());
    }
}
