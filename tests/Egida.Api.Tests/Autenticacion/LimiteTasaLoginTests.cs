using System.Net;
using System.Net.Http.Json;
using Egida.Api.Tests.Infraestructura;

namespace Egida.Api.Tests.Autenticacion;

/// <summary>T030: límite de 10 solicitudes/min por IP en /api/auth/login.</summary>
[Collection(ColeccionApi.Nombre)]
public class LimiteTasaLoginTests(FabricaApiEgida api)
{
    [Fact]
    public async Task La_solicitud_11_en_un_minuto_desde_la_misma_ip_responde_429()
    {
        var http = api.ClienteAnonimo();
        var cuerpo = new { correo = "limite@egida.test", contrasena = "x" };

        for (var i = 1; i <= 10; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/api/auth/login", cuerpo)).StatusCode);
        var r = await http.PostAsJsonAsync("/api/auth/login", cuerpo);

        Assert.Equal(HttpStatusCode.TooManyRequests, r.StatusCode);

        // Otra IP no se ve afectada.
        var otra = await api.ClienteAnonimo().PostAsJsonAsync("/api/auth/login", cuerpo);
        Assert.Equal(HttpStatusCode.Unauthorized, otra.StatusCode);
    }
}
