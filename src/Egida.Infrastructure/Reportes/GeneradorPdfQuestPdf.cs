using System.Globalization;
using Egida.Application.Comun;
using Egida.Application.Reportes;
using QuestPDF;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Egida.Infrastructure.Reportes;

/// <summary>
/// Reporte PDF en español con QuestPDF. Licencia Community declarada explícitamente (ver README): gratuita para
/// uso académico, individuos, ONG y empresas con ingresos brutos anuales &lt; 1 M USD.
/// </summary>
public sealed class GeneradorPdfQuestPdf : IGeneradorPdfReporte
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-CO");
    private const string Primario = "#1d4ed8";
    private const string Tenue = "#6b7280";
    private const string Borde = "#e3e7ef";

    static GeneradorPdfQuestPdf() => Settings.License = LicenseType.Community;

    private static (string Texto, string Fondo) ColorSeveridad(string severidad) => severidad switch
    {
        "Alta" => ("#b91c1c", "#fee2e2"),
        "Media" => ("#c2410c", "#ffedd5"),
        "Baja" => ("#a16207", "#fef9c3"),
        _ => ("#475569", "#e2e8f0"),
    };

    public byte[] Generar(DatosReporte datos)
    {
        var e = datos.Escaneo;
        return Document.Create(doc => doc.Page(pagina =>
            {
                pagina.Size(PageSizes.A4.Landscape());
                pagina.Margin(28);
                pagina.DefaultTextStyle(t => t.FontSize(9).FontColor("#111827"));

                pagina.Header().PaddingBottom(10).BorderBottom(2).BorderColor(Primario).PaddingBottom(6).Row(fila =>
                {
                    fila.RelativeItem().Column(c =>
                    {
                        c.Item().Text("ÉGIDA").FontSize(20).Bold().FontColor(Primario).LetterSpacing(0.08f);
                        c.Item().Text("Reporte de escaneo de seguridad (DAST)").FontSize(11).SemiBold();
                    });
                    fila.ConstantItem(220).AlignRight().AlignBottom()
                        .Text($"Generado: {DatosReporte.FechaLocal(datos.GeneradoEn)}").FontColor(Tenue);
                });

                pagina.Content().PaddingVertical(8).Column(col =>
                {
                    col.Spacing(10);
                    col.Item().Element(c => Ficha(c, e));
                    col.Item().Element(c => Resumen(c, e.ConteoPorSeveridad, datos.Hallazgos));
                    col.Item().Text("Hallazgos").FontSize(12).Bold();
                    if (datos.Hallazgos.Count == 0)
                        col.Item().Background("#dcfce7").Padding(8).Text("No se encontraron vulnerabilidades en este escaneo.");
                    else
                        col.Item().Element(c => Tabla(c, datos.Hallazgos));
                    col.Item().Text("La severidad proviene del escáner (OWASP ZAP); la Prioridad IA y el posible falso positivo " +
                                    "son datos adicionales del modelo y no sustituyen la revisión manual.")
                        .FontSize(8).Italic().FontColor(Tenue);
                });

                pagina.Footer().AlignCenter().Text(t =>
                {
                    t.DefaultTextStyle(s => s.FontSize(8).FontColor(Tenue));
                    t.Span("ÉGIDA · prototipo académico · Página ");
                    t.CurrentPageNumber();
                    t.Span(" de ");
                    t.TotalPages();
                });
            }))
            .WithMetadata(new DocumentMetadata
            {
                Title = $"ÉGIDA - Reporte de escaneo de {e.Activo.Nombre}",
                Author = "ÉGIDA",
                Creator = "ÉGIDA",
                Producer = "ÉGIDA",
            })
            .GeneratePdf();
    }

    private static void Ficha(IContainer contenedor, EscaneoDto e) =>
        contenedor.Border(1).BorderColor(Borde).Padding(8).Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.ConstantColumn(95);
                c.RelativeColumn();
                c.ConstantColumn(95);
                c.RelativeColumn();
            });
            void Par(string etiqueta, string valor)
            {
                t.Cell().PaddingVertical(2).Text(etiqueta).FontColor(Tenue).SemiBold();
                t.Cell().PaddingVertical(2).Text(valor);
            }
            Par("Activo", e.Activo.Nombre);
            Par("URL", e.Activo.Url);
            Par("Propietario", e.Activo.Propietario.Nombre);
            Par("Perfil", e.Perfil == "Rapido" ? "Rápido" : e.Perfil);
            Par("Lanzado por", $"{e.SolicitadoPor.Nombre} ({e.SolicitadoPor.Rol})");
            Par("Solicitado", DatosReporte.FechaLocal(e.SolicitadoEn));
            Par("Iniciado", DatosReporte.FechaLocal(e.IniciadoEn));
            Par("Finalizado", DatosReporte.FechaLocal(e.FinalizadoEn));
            Par("Duración", Duracion(e.IniciadoEn, e.FinalizadoEn));
            Par("Total de hallazgos", e.TotalHallazgos.ToString(Es));
        });

    private static void Resumen(IContainer contenedor, ConteoSeveridadDto c, IReadOnlyList<HallazgoDto> hallazgos)
    {
        var posiblesFp = hallazgos.Count(h => h.Ia.EsPosibleFalsoPositivo == true);
        contenedor.Row(fila =>
        {
            fila.Spacing(8);
            foreach (var (nombre, total) in new[] { ("Alta", c.Alta), ("Media", c.Media), ("Baja", c.Baja), ("Informativa", c.Informativa) })
            {
                var (texto, fondo) = ColorSeveridad(nombre);
                fila.RelativeItem().Background(fondo).BorderLeft(4).BorderColor(texto).Padding(8).Column(col =>
                {
                    col.Item().Text(nombre.ToUpperInvariant()).FontSize(8).FontColor(texto).SemiBold();
                    col.Item().Text(total.ToString(Es)).FontSize(18).Bold().FontColor(texto);
                });
            }
            fila.RelativeItem().Background("#f5f3ff").BorderLeft(4).BorderColor("#6d28d9").Padding(8).Column(col =>
            {
                col.Item().Text("POSIBLES FALSOS POSITIVOS (IA)").FontSize(8).FontColor("#6d28d9").SemiBold();
                col.Item().Text(posiblesFp.ToString(Es)).FontSize(18).Bold().FontColor("#6d28d9");
            });
        });
    }

    private static void Tabla(IContainer contenedor, IReadOnlyList<HallazgoDto> hallazgos) =>
        contenedor.Table(t =>
        {
            t.ColumnsDefinition(c =>
            {
                c.ConstantColumn(22);
                c.ConstantColumn(62);
                c.RelativeColumn(3);
                c.RelativeColumn(2);
                c.ConstantColumn(70);
                c.ConstantColumn(62);
                c.RelativeColumn(3);
            });
            t.Header(h =>
            {
                foreach (var titulo in new[] { "#", "Severidad", "Hallazgo / URL", "Categoría OWASP", "Prioridad IA", "Posible FP", "Recomendación" })
                    h.Cell().Background("#f3f4f6").Padding(4).Text(titulo).SemiBold().FontSize(8);
            });
            var n = 0;
            foreach (var x in hallazgos)
            {
                n++;
                var (texto, fondo) = ColorSeveridad(x.Severidad);
                IContainer Celda(IContainer c) => c.BorderBottom(1).BorderColor(Borde).Padding(4);
                t.Cell().Element(Celda).Text(n.ToString(Es)).FontColor(Tenue);
                t.Cell().Element(Celda).AlignLeft().Background(fondo).PaddingHorizontal(4).Text(x.Severidad).FontColor(texto).SemiBold();
                t.Cell().Element(Celda).Column(c =>
                {
                    c.Item().Text(x.Nombre).SemiBold();
                    c.Item().Text(x.UrlAfectada).FontSize(7).FontColor(Tenue);
                });
                t.Cell().Element(Celda).Text(x.CategoriaOwasp);
                t.Cell().Element(Celda).Text(x.Ia.Estado == "Pendiente" ? "Pendiente" : x.Ia.Prioridad ?? "—").FontColor("#6d28d9");
                t.Cell().Element(Celda).Text(x.Ia.EsPosibleFalsoPositivo switch
                {
                    true => $"Sí ({x.Ia.ProbabilidadFalsoPositivo?.ToString("P0", Es)})",
                    false => "No",
                    null => "—",
                });
                t.Cell().Element(Celda).Text(x.Recomendacion).FontSize(8);
            }
        });

    private static string Duracion(DateTimeOffset? inicio, DateTimeOffset? fin)
    {
        if (inicio is null || fin is null) return "—";
        var s = (int)Math.Round((fin.Value - inicio.Value).TotalSeconds);
        return s >= 60 ? $"{s / 60} min {s % 60} s" : $"{s} s";
    }
}
