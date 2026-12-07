using System.Net;
using System.Text;

namespace Egida.Api.Tests.Infraestructura;

/// <summary>HttpMessageHandler falso: registra las solicitudes y responde según una función.</summary>
public sealed class ManejadorHttpFalso(Func<HttpRequestMessage, string?, HttpResponseMessage> responder) : HttpMessageHandler
{
    public List<(HttpRequestMessage Solicitud, string? Cuerpo)> Solicitudes { get; } = [];

    public static HttpResponseMessage Json(string json, HttpStatusCode estado = HttpStatusCode.OK) =>
        new(estado) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage solicitud, CancellationToken ct)
    {
        var cuerpo = solicitud.Content is null ? null : await solicitud.Content.ReadAsStringAsync(ct);
        lock (Solicitudes) Solicitudes.Add((solicitud, cuerpo));
        return responder(solicitud, cuerpo);
    }
}
