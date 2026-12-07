using System.Globalization;
using System.Text;
using Egida.Application.Abstracciones;
using Egida.Application.Comun;
using Egida.Application.Escaneos;
using Egida.Domain.Auditoria;
using Egida.Domain.Escaneos;
using Microsoft.EntityFrameworkCore;

namespace Egida.Application.Reportes;

public enum FormatoReporte
{
    Csv,
    Pdf,
}

/// <summary>Datos de un escaneo terminado listos para exportar (los hallazgos ya vienen ordenados).</summary>
public sealed record DatosReporte(EscaneoDto Escaneo, IReadOnlyList<HallazgoDto> Hallazgos, DateTimeOffset GeneradoEn)
{
    /// <summary>Zona horaria de los reportes y correos (Colombia, sin horario de verano).</summary>
    public static readonly TimeSpan Zona = TimeSpan.FromHours(-5);

    public static string FechaLocal(DateTimeOffset? fecha) =>
        fecha is { } f ? f.ToOffset(Zona).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " (GMT-5)" : "—";
}

public sealed record ArchivoReporte(byte[] Contenido, string TipoContenido, string NombreArchivo);

/// <summary>Genera el PDF del reporte (QuestPDF en Infrastructure).</summary>
public interface IGeneradorPdfReporte
{
    byte[] Generar(DatosReporte datos);
}

/// <summary>
/// Caso de uso ExportarReporte: CSV o PDF de un escaneo Terminado visible para el usuario (propietario del
/// activo o Administrador). Ajeno = 404 (y se audita AccesoDenegado); no terminado = 409.
/// </summary>
public sealed class ServicioReportes(IEgidaDbContext db, IUsuarioActual usuario, IReloj reloj, IGeneradorPdfReporte pdf)
{
    public const string MensajeNoTerminado = "Solo se pueden exportar escaneos terminados.";

    public async Task<ArchivoReporte> GenerarAsync(Guid escaneoId, string? formato, CancellationToken ct = default)
    {
        var fmt = LeerFormato(formato);
        await db.VerificarEscaneoVisibleAsync(usuario, reloj, escaneoId, ct);

        var escaneo = (await Consultas.ProyectarEscaneosAsync(db, db.Escaneos.Where(e => e.Id == escaneoId), 1, ct)).Single();
        if (escaneo.Estado != nameof(EstadoEscaneo.Terminado))
            throw new ErrorAplicacion(TipoError.Conflicto, "escaneo_no_terminado", MensajeNoTerminado);

        var hallazgos = await db.Hallazgos.AsNoTracking().Where(h => h.EscaneoId == escaneoId).ToListAsync(ct);
        var datos = new DatosReporte(escaneo,
            ServicioEscaneos.Ordenar(hallazgos, "severidad").Select(Consultas.AHallazgoDto).ToList(), reloj.Ahora);

        var archivo = fmt == FormatoReporte.Csv
            ? new ArchivoReporte(GeneradorCsvReporte.Generar(datos), "text/csv; charset=utf-8", NombreArchivo(escaneo, "csv"))
            : new ArchivoReporte(pdf.Generar(datos), "application/pdf", NombreArchivo(escaneo, "pdf"));

        db.RegistrosAuditoria.Add(new RegistroAuditoria(reloj.Ahora, usuario.Id, AccionesAuditoria.ReporteExportado,
            ResultadosAuditoria.Exito, recurso: $"escaneos/{escaneoId}/reporte.{fmt.ToString().ToLowerInvariant()}",
            ipOrigen: usuario.IpOrigen));
        await db.SaveChangesAsync(ct);
        return archivo;
    }

    public static FormatoReporte LeerFormato(string? formato) => formato?.Trim().ToLowerInvariant() switch
    {
        "csv" => FormatoReporte.Csv,
        "pdf" => FormatoReporte.Pdf,
        _ => throw ErrorAplicacion.Validacion("formato", "Use csv o pdf."),
    };

    /// <summary>egida-escaneo-{fecha}-{activo}.{ext} solo con [a-z0-9-] (sin tildes, espacios ni separadores de ruta).</summary>
    public static string NombreArchivo(EscaneoDto escaneo, string extension)
    {
        var fecha = (escaneo.FinalizadoEn ?? escaneo.SolicitadoEn).ToOffset(DatosReporte.Zona)
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return $"egida-escaneo-{fecha}-{Sanear(escaneo.Activo.Nombre)}.{extension}";
    }

    public static string Sanear(string texto)
    {
        var sb = new StringBuilder();
        foreach (var c in texto.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            var minuscula = char.ToLowerInvariant(c);
            if (minuscula is >= 'a' and <= 'z' or >= '0' and <= '9') sb.Append(minuscula);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var limpio = sb.ToString().Trim('-');
        if (limpio.Length > 50) limpio = limpio[..50].TrimEnd('-');
        return limpio.Length == 0 ? "activo" : limpio;
    }
}

/// <summary>
/// CSV para Excel en español: UTF-8 con BOM, separador ";", CRLF y protección contra CSV/formula injection
/// (las celdas de texto que empiezan por = + - @ tabulador o retorno se prefijan con ').
/// </summary>
public static class GeneradorCsvReporte
{
    private static readonly CultureInfo Es = CultureInfo.GetCultureInfo("es-CO");

    public static readonly string[] Encabezados =
    [
        "Severidad", "Hallazgo", "Categoría OWASP", "URL afectada", "Método", "Parámetro", "CWE", "Ocurrencias",
        "Prioridad IA", "Probabilidad falso positivo", "Posible falso positivo", "Recomendación", "Descripción",
        "Evidencia", "Activo", "URL del activo", "Perfil", "Fecha del escaneo",
    ];

    public static byte[] Generar(DatosReporte datos)
    {
        var e = datos.Escaneo;
        var sb = new StringBuilder();
        Linea(sb, Encabezados);
        foreach (var h in datos.Hallazgos)
        {
            Linea(sb,
            [
                h.Severidad, h.Nombre, h.CategoriaOwasp, h.UrlAfectada, h.MetodoHttp, h.Parametro,
                h.CweId?.ToString(CultureInfo.InvariantCulture), h.Ocurrencias.ToString(CultureInfo.InvariantCulture),
                h.Ia.Estado == "Pendiente" ? "Pendiente" : h.Ia.Prioridad,
                h.Ia.ProbabilidadFalsoPositivo?.ToString("0.00", Es),
                h.Ia.EsPosibleFalsoPositivo switch { true => "Sí", false => "No", null => "" },
                h.Recomendacion, h.Descripcion, h.Evidencia, e.Activo.Nombre, e.Activo.Url, e.Perfil,
                DatosReporte.FechaLocal(e.FinalizadoEn),
            ]);
        }
        var preambulo = Encoding.UTF8.GetPreamble();
        var cuerpo = new UTF8Encoding(false).GetBytes(sb.ToString());
        return [.. preambulo, .. cuerpo];
    }

    private static void Linea(StringBuilder sb, IEnumerable<string?> celdas)
    {
        sb.AppendJoin(';', celdas.Select(Celda));
        sb.Append("\r\n");
    }

    /// <summary>Neutraliza fórmulas y aplica el entrecomillado RFC 4180.</summary>
    public static string Celda(string? valor)
    {
        if (string.IsNullOrEmpty(valor)) return string.Empty;
        if (valor[0] is '=' or '+' or '-' or '@' or '\t' or '\r') valor = "'" + valor;
        return valor.IndexOfAny([';', '"', '\r', '\n']) >= 0 ? $"\"{valor.Replace("\"", "\"\"")}\"" : valor;
    }
}
