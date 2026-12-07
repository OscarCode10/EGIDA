using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Egida.Api.Tests.Infraestructura;

namespace Egida.Api.Tests;

/// <summary>T023: humo de la API y denegación por defecto (FR-002).</summary>
[Collection(ColeccionApi.Nombre)]
public class SaludTests(FabricaApiEgida api)
{
    [Fact]
    public async Task Salud_responde_200_sin_token()
    {
        var r = await api.ClienteAnonimo().GetAsync("/salud");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("ok", (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("estado").GetString());
    }

    [Theory]
    [InlineData("/api/activos")]
    [InlineData("/api/escaneos")]
    [InlineData("/api/alertas")]
    [InlineData("/api/dashboard")]
    [InlineData("/api/auth/yo")]
    [InlineData("/api/cualquier-cosa")]
    public async Task Sin_token_responde_401(string ruta)
    {
        var r = await api.ClienteAnonimo().GetAsync(ruta);

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task Token_firmado_con_otra_clave_responde_401()
    {
        var r = await api.ClienteConToken("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.firma-invalida").GetAsync("/api/activos");

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }
}
