using System.Net;
using System.Text.Json;
using Egida.Domain.Clasificacion;
using Egida.Domain.Escaneos;
using Egida.Infrastructure.IA;
using Microsoft.Extensions.Logging.Abstractions;

namespace Egida.Api.Tests.Infraestructura;

/// <summary>T097: ClienteIA (contracts/ia-analizar.md); respuestas fuera de contrato → lote no analizado (FR-024).</summary>
public class ClienteIATests
{
    private static readonly Guid EscaneoId = Guid.NewGuid();

    private static List<Hallazgo> Hallazgos(int n) => Enumerable.Range(0, n).Select(i => new Hallazgo(EscaneoId,
        new DatosHallazgo($"Hallazgo {i}", "d", Severidad.Alta, MapeadorOwasp.Mapear(["OWASP_2025_A05"], 89),
            "http://juice-shop:3000/rest?q=" + i, "r", 40018, 2, "GET", "q", "evidencia", 89))).ToList();

    private static ClienteIA Cliente(Func<HttpRequestMessage, string?, HttpResponseMessage> responder, out ManejadorHttpFalso m)
    {
        m = new ManejadorHttpFalso(responder);
        return new ClienteIA(new HttpClient(m) { BaseAddress = new Uri("http://egida-ia:8000/") }, NullLogger<ClienteIA>.Instance);
    }

    private static string Respuesta(IEnumerable<(string Id, string Prioridad, double Prob)> resultados) =>
        JsonSerializer.Serialize(new
        {
            escaneo_id = EscaneoId.ToString(),
            version_modelo = "rf-pruebas",
            resultados = resultados.Select(r => new
            {
                id = r.Id, prioridad = r.Prioridad, probabilidad_falso_positivo = r.Prob, justificacion = "Motivo de prueba.",
            }),
        });

    [Fact]
    public async Task Respuesta_valida_devuelve_resultados_y_envia_el_contrato_en_snake_case()
    {
        var hallazgos = Hallazgos(2);
        var cliente = Cliente((_, _) => ManejadorHttpFalso.Json(Respuesta(
            hallazgos.Select(h => (h.Id.ToString(), "Alta", 0.0812)))), out var m);

        var r = await cliente.AnalizarAsync(EscaneoId, hallazgos, CancellationToken.None);

        Assert.NotNull(r);
        Assert.Equal("rf-pruebas", r.VersionModelo);
        Assert.Equal(hallazgos.Select(h => h.Id), r.Resultados.Select(x => x.HallazgoId));
        Assert.All(r.Resultados, x => Assert.Equal(PrioridadIA.Alta, x.Prioridad));

        var (solicitud, cuerpo) = Assert.Single(m.Solicitudes);
        Assert.Equal(HttpMethod.Post, solicitud.Method);
        Assert.Equal("/analizar", solicitud.RequestUri!.AbsolutePath);
        var json = JsonDocument.Parse(cuerpo!).RootElement;
        Assert.Equal(EscaneoId.ToString(), json.GetProperty("escaneo_id").GetString());
        var primero = json.GetProperty("hallazgos")[0];
        foreach (var campo in new[] { "id", "nombre", "plugin_id", "severidad", "confianza_escaner", "cwe_id",
                     "categoria_owasp", "url", "metodo_http", "parametro", "evidencia", "ocurrencias" })
            Assert.True(primero.TryGetProperty(campo, out _), $"Falta {campo}");
    }

    public static TheoryData<string> RespuestasInvalidas()
    {
        return new TheoryData<string> { "falta_id", "sobra_id", "id_repetido", "prioridad_desconocida", "probabilidad_negativa", "probabilidad_mayor_a_1", "sin_resultados" };
    }

    [Theory]
    [MemberData(nameof(RespuestasInvalidas))]
    public async Task Respuesta_fuera_de_contrato_deja_el_lote_sin_analizar(string caso)
    {
        var hallazgos = Hallazgos(2);
        var a = hallazgos[0].Id.ToString();
        var b = hallazgos[1].Id.ToString();
        var cuerpo = caso switch
        {
            "falta_id" => Respuesta([(a, "Alta", 0.1)]),
            "sobra_id" => Respuesta([(a, "Alta", 0.1), (b, "Media", 0.1), (Guid.NewGuid().ToString(), "Baja", 0.1)]),
            "id_repetido" => Respuesta([(a, "Alta", 0.1), (a, "Alta", 0.1)]),
            "prioridad_desconocida" => Respuesta([(a, "Critica", 0.1), (b, "Media", 0.1)]),
            "probabilidad_negativa" => Respuesta([(a, "Alta", -0.01), (b, "Media", 0.1)]),
            "probabilidad_mayor_a_1" => Respuesta([(a, "Alta", 1.01), (b, "Media", 0.1)]),
            _ => """{"version_modelo":"rf"}""",
        };
        var cliente = Cliente((_, _) => ManejadorHttpFalso.Json(cuerpo), out _);

        Assert.Null(await cliente.AnalizarAsync(EscaneoId, hallazgos, CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task Error_http_deja_el_lote_sin_analizar(HttpStatusCode estado)
    {
        var cliente = Cliente((_, _) => ManejadorHttpFalso.Json("{}", estado), out _);

        Assert.Null(await cliente.AnalizarAsync(EscaneoId, Hallazgos(1), CancellationToken.None));
    }

    [Fact]
    public async Task Timeout_o_conexion_rechazada_deja_el_lote_sin_analizar()
    {
        var timeout = Cliente((_, _) => throw new TaskCanceledException("timeout"), out _);
        var caida = Cliente((_, _) => throw new HttpRequestException("conexión rechazada"), out _);
        var basura = Cliente((_, _) => ManejadorHttpFalso.Json("<html>no es json"), out _);

        Assert.Null(await timeout.AnalizarAsync(EscaneoId, Hallazgos(1), CancellationToken.None));
        Assert.Null(await caida.AnalizarAsync(EscaneoId, Hallazgos(1), CancellationToken.None));
        Assert.Null(await basura.AnalizarAsync(EscaneoId, Hallazgos(1), CancellationToken.None));
    }

    [Fact]
    public async Task Lote_vacio_no_llama_a_la_IA()
    {
        var cliente = Cliente((_, _) => throw new InvalidOperationException("no debía llamarse"), out var m);

        var r = await cliente.AnalizarAsync(EscaneoId, [], CancellationToken.None);

        Assert.NotNull(r);
        Assert.Empty(r.Resultados);
        Assert.Empty(m.Solicitudes);
    }

    [Fact]
    public async Task Disponible_refleja_el_estado_de_salud()
    {
        var ok = Cliente((_, _) => ManejadorHttpFalso.Json("""{"estado":"ok"}"""), out var m);
        var sinModelo = Cliente((_, _) => ManejadorHttpFalso.Json("""{"estado":"sin_modelo"}""", HttpStatusCode.ServiceUnavailable), out _);
        var caida = Cliente((_, _) => throw new HttpRequestException("caída"), out _);

        Assert.True(await ok.DisponibleAsync(CancellationToken.None));
        Assert.Equal("/salud", m.Solicitudes.Single().Solicitud.RequestUri!.AbsolutePath);
        Assert.False(await sinModelo.DisponibleAsync(CancellationToken.None));
        Assert.False(await caida.DisponibleAsync(CancellationToken.None));
    }
}
