using Egida.Application.Alertas;
using Egida.Domain.Activos;
using Egida.Domain.Alertas;
using Egida.Domain.Clasificacion;
using Egida.Domain.Escaneos;

namespace Egida.Api.Tests.Infraestructura;

/// <summary>T117: plantilla del correo de alerta (FR-028).</summary>
public class PlantillaCorreoTests
{
    private static readonly DateTimeOffset Fin = new(2026, 11, 8, 15, 30, 0, TimeSpan.Zero);

    private static (Activo Activo, Escaneo Escaneo, List<Hallazgo> Hallazgos, Alerta Alerta) Escenario(string nombreActivo = "Tienda Juice")
    {
        var activo = new Activo(nombreActivo, UrlNormalizada.Crear("http://juice-shop:3000"), Guid.NewGuid(), Fin);
        var escaneo = new Escaneo(activo.Id, activo.PropietarioId, Fin.AddMinutes(-10));
        escaneo.Iniciar(Fin.AddMinutes(-9));
        Hallazgo H(Severidad s, string nombre) => new(escaneo.Id, new DatosHallazgo(nombre, "d", s,
            MapeadorOwasp.Mapear(["OWASP_2025_A05"], 89), "http://juice-shop:3000/rest?q=1", "r", 40018, 2));
        var analizada = H(Severidad.Alta, "SQL Injection");
        analizada.RegistrarAnalisisIA(PrioridadIA.Alta, 0.1m, "j", "rf", Fin);
        var fp = H(Severidad.Alta, "Path Traversal");
        fp.RegistrarAnalisisIA(PrioridadIA.Baja, 0.7m, "j", "rf", Fin);
        var pendiente = H(Severidad.Alta, "XSS Reflejado");
        var hallazgos = new List<Hallazgo> { analizada, fp, pendiente, H(Severidad.Media, "CSP"), H(Severidad.Baja, "Cookie"),
            H(Severidad.Informativa, "Comentarios") };
        escaneo.Terminar(hallazgos.Count, Fin);
        var alerta = new Alerta(escaneo.Id, activo.PropietarioId, "cliente@egida.test", 3, 1, "resumen", Fin);
        return (activo, escaneo, hallazgos, alerta);
    }

    [Fact]
    public void Asunto_y_destinatario()
    {
        var (activo, escaneo, hallazgos, alerta) = Escenario();

        var m = ConstructorCorreoAlerta.Construir(alerta, activo, escaneo, hallazgos, "http://egida.pruebas");

        Assert.Equal("ÉGIDA – Alerta: 3 hallazgos de severidad Alta en Tienda Juice", m.Asunto);
        Assert.Equal("cliente@egida.test", m.Para);
    }

    [Fact]
    public void Contenido_incluye_fecha_conteo_altas_con_ia_y_enlace()
    {
        var (activo, escaneo, hallazgos, alerta) = Escenario();

        var m = ConstructorCorreoAlerta.Construir(alerta, activo, escaneo, hallazgos, "http://egida.pruebas/");

        foreach (var cuerpo in new[] { m.CuerpoTexto, m.CuerpoHtml })
        {
            Assert.Contains("08 de noviembre de 2026, 10:30 (GMT-5)", cuerpo);
            Assert.Contains("SQL Injection", cuerpo);
            Assert.Contains("Path Traversal", cuerpo);
            Assert.Contains("XSS Reflejado", cuerpo);
            Assert.DoesNotContain("Comentarios", cuerpo); // solo se listan las Altas
            Assert.Contains("posible falso positivo", cuerpo);
            Assert.Contains("análisis IA pendiente", cuerpo);
            Assert.Contains($"http://egida.pruebas/escaneos/{escaneo.Id}", cuerpo);
        }
        Assert.Contains("Alta 3 · Media 1 · Baja 1 · Informativa 1", m.CuerpoTexto);
        Assert.Contains("Prioridad IA Alta", m.CuerpoTexto);
        Assert.Contains("Prioridad IA <b>Alta</b>", m.CuerpoHtml);
    }

    [Fact]
    public void Html_codifica_los_datos_del_activo()
    {
        var (activo, escaneo, hallazgos, alerta) = Escenario("<script>alert(1)</script>");

        var m = ConstructorCorreoAlerta.Construir(alerta, activo, escaneo, hallazgos, "http://egida.pruebas");

        Assert.DoesNotContain("<script>", m.CuerpoHtml);
        Assert.Contains("&lt;script&gt;", m.CuerpoHtml);
    }
}
