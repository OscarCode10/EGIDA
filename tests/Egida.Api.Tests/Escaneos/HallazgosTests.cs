using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Egida.Api.Tests.Infraestructura;
using Egida.Application.Comun;
using Egida.Domain.Auditoria;
using Egida.Domain.Escaneos;

namespace Egida.Api.Tests.Escaneos;

/// <summary>T081: consulta de hallazgos y detalle del escaneo (FR-019 a FR-021).</summary>
[Collection(ColeccionApi.Nombre)]
public class HallazgosTests(FabricaApiEgida api)
{
    [Fact]
    public async Task Devuelve_los_campos_del_contrato()
    {
        var u = await api.CrearUsuarioAsync();
        var activo = await api.CrearActivoAsync(u.Id);
        var escaneo = await api.CrearEscaneoTerminadoAsync(activo.Id, u.Id,
            (Severidad.Alta, PrioridadIA.Alta, "SQL Injection"), (Severidad.Media, null, "XSS"));

        var json = await api.ClienteCon(u).GetFromJsonAsync<JsonElement>($"/api/escaneos/{escaneo.Id}/hallazgos");

        Assert.Equal(2, json.GetArrayLength());
        var alta = json[0];
        foreach (var campo in new[] { "id", "nombre", "descripcion", "severidad", "categoriaOwasp", "origenCategoria",
                     "urlAfectada", "recomendacion", "metodoHttp", "parametro", "cweId", "ocurrencias", "ia" })
            Assert.True(alta.TryGetProperty(campo, out _), $"Falta el campo {campo}");
        Assert.Equal("Alta", alta.GetProperty("severidad").GetString());
        Assert.Equal("A05:2025 - Injection", alta.GetProperty("categoriaOwasp").GetString());
        Assert.Equal("EtiquetaZap2025", alta.GetProperty("origenCategoria").GetString());
        var ia = alta.GetProperty("ia");
        Assert.Equal("Analizado", ia.GetProperty("estado").GetString());
        Assert.Equal("Alta", ia.GetProperty("prioridad").GetString());
        Assert.False(ia.GetProperty("esPosibleFalsoPositivo").GetBoolean());

        var pendiente = json[1].GetProperty("ia");
        Assert.Equal("Pendiente", pendiente.GetProperty("estado").GetString());
        foreach (var campo in new[] { "prioridad", "probabilidadFalsoPositivo", "esPosibleFalsoPositivo", "justificacion", "versionModelo" })
            Assert.Equal(JsonValueKind.Null, pendiente.GetProperty(campo).ValueKind);
    }

    [Fact]
    public async Task Filtra_por_severidad_y_ordena_por_severidad_y_prioridad_ia()
    {
        var u = await api.CrearUsuarioAsync();
        var activo = await api.CrearActivoAsync(u.Id);
        var escaneo = await api.CrearEscaneoTerminadoAsync(activo.Id, u.Id,
            (Severidad.Media, PrioridadIA.Alta, "m-alta"),
            (Severidad.Alta, PrioridadIA.Baja, "a-baja"),
            (Severidad.Alta, PrioridadIA.Alta, "a-alta"),
            (Severidad.Baja, null, "b-pendiente"),
            (Severidad.Alta, null, "a-pendiente"));
        var http = api.ClienteCon(u);

        var altas = await http.GetFromJsonAsync<List<HallazgoDto>>($"/api/escaneos/{escaneo.Id}/hallazgos?severidad=Alta");
        var ordenados = await http.GetFromJsonAsync<List<HallazgoDto>>($"/api/escaneos/{escaneo.Id}/hallazgos?orden=severidad");

        Assert.Equal(3, altas!.Count);
        Assert.All(altas, h => Assert.Equal("Alta", h.Severidad));
        Assert.Equal(new[] { "a-alta", "a-baja", "a-pendiente", "m-alta", "b-pendiente" }, ordenados!.Select(h => h.Nombre));
    }

    [Fact]
    public async Task Severidad_desconocida_responde_400()
    {
        var u = await api.CrearUsuarioAsync();
        var escaneo = await api.CrearEscaneoTerminadoAsync((await api.CrearActivoAsync(u.Id)).Id, u.Id);

        var r = await api.ClienteCon(u).GetAsync($"/api/escaneos/{escaneo.Id}/hallazgos?severidad=Critica");

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("validacion", await FabricaApiEgida.CodigoAsync(r));
    }

    [Fact]
    public async Task Escaneo_sin_hallazgos_devuelve_lista_vacia()
    {
        var u = await api.CrearUsuarioAsync();
        var escaneo = await api.CrearEscaneoTerminadoAsync((await api.CrearActivoAsync(u.Id)).Id, u.Id);

        var lista = await api.ClienteCon(u).GetFromJsonAsync<List<HallazgoDto>>($"/api/escaneos/{escaneo.Id}/hallazgos");

        Assert.Empty(lista!);
    }

    [Fact]
    public async Task Detalle_incluye_conteo_por_severidad_y_audita_la_consulta()
    {
        var u = await api.CrearUsuarioAsync();
        var escaneo = await api.CrearEscaneoTerminadoAsync((await api.CrearActivoAsync(u.Id)).Id, u.Id,
            (Severidad.Alta, null, "a"), (Severidad.Alta, null, "b"), (Severidad.Informativa, null, "c"));

        var dto = await api.ClienteCon(u).GetFromJsonAsync<EscaneoDto>($"/api/escaneos/{escaneo.Id}");

        Assert.Equal("Terminado", dto!.Estado);
        Assert.Equal(3, dto.TotalHallazgos);
        Assert.Equal(new ConteoSeveridadDto(2, 0, 0, 1), dto.ConteoPorSeveridad);
        Assert.Null(dto.Alerta);
        Assert.True(await api.EnBdAsync(db => Task.FromResult(db.RegistrosAuditoria.Any(a => a.UsuarioId == u.Id &&
            a.Accion == AccionesAuditoria.ResultadoEscaneoConsultado && a.Recurso == $"escaneos/{escaneo.Id}"))));
    }
}
