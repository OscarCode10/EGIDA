using System.Text.Json;
using Egida.Domain.Clasificacion;
using Egida.Domain.Escaneos;
using Egida.Infrastructure.Zap;

namespace Egida.Api.Tests.Infraestructura;

/// <summary>T080: normalización de alertas de ZAP (research R3) con un JSON de ejemplo de Juice Shop.</summary>
public class NormalizadorAlertasZapTests
{
    private static IReadOnlyList<DatosHallazgo> Normalizar()
    {
        var ruta = Path.Combine(AppContext.BaseDirectory, "Infraestructura", "Datos", "alertas-juice-shop.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(ruta));
        return NormalizadorAlertasZap.Normalizar(doc.RootElement);
    }

    private static DatosHallazgo Por(IReadOnlyList<DatosHallazgo> lista, int plugin) => lista.Single(h => h.PluginId == plugin);

    [Fact]
    public void Riesgo_se_traduce_a_severidad_de_4_niveles()
    {
        var lista = Normalizar();

        Assert.Equal(Severidad.Alta, Por(lista, 40018).Severidad);
        Assert.Equal(Severidad.Media, Por(lista, 10038).Severidad);
        Assert.Equal(Severidad.Baja, Por(lista, 10021).Severidad); // solo texto "Low"
        Assert.Equal(Severidad.Informativa, Por(lista, 10027).Severidad);
    }

    [Fact]
    public void Confianza_cero_se_descarta()
    {
        Assert.DoesNotContain(Normalizar(), h => h.PluginId == 90022);
    }

    [Fact]
    public void Repetidas_se_agrupan_con_ocurrencias()
    {
        var lista = Normalizar();

        Assert.Equal(5, lista.Count);
        Assert.Equal(2, Por(lista, 40018).Ocurrencias); // mismo plugin + URL + parámetro
        Assert.Equal(2, Por(lista, 10038).Ocurrencias); // sin parámetro: se agrupa por plugin
        Assert.Equal(1, Por(lista, 40012).Ocurrencias);
    }

    [Fact]
    public void Clasifica_owasp_2025_y_completa_recomendacion_vacia()
    {
        var lista = Normalizar();

        var sqli = Por(lista, 40018);
        Assert.Equal(OrigenCategoriaOwasp.EtiquetaZap2025, sqli.Categoria!.Origen);
        Assert.Equal("Use consultas parametrizadas.", sqli.Recomendacion);
        Assert.Equal("q", sqli.Parametro);
        Assert.Equal(89, sqli.CweId);
        Assert.Equal(2, sqli.ConfianzaEscaner);

        var xss = Por(lista, 40012);
        Assert.Equal("A05:2025 - Injection", xss.Categoria!.Texto);
        Assert.Equal(OrigenCategoriaOwasp.EtiquetaZap2021, xss.Categoria.Origen);
        Assert.Equal(MapeadorOwasp.RecomendacionPara(xss.Categoria), xss.Recomendacion);

        var comentarios = Por(lista, 10027);
        Assert.Null(comentarios.CweId);
        Assert.False(string.IsNullOrWhiteSpace(comentarios.Recomendacion));
    }

    [Fact]
    public void Todos_los_hallazgos_construyen_un_Hallazgo_valido()
    {
        foreach (var d in Normalizar())
        {
            var h = new Hallazgo(Guid.NewGuid(), d);
            Assert.Matches(@"^A(0[1-9]|10):2025 - .+$", h.CategoriaOwasp);
        }
    }
}
