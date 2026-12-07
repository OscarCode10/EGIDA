using System.Text;
using Egida.Application.Comun;
using Egida.Application.Reportes;
using Egida.Domain.Auditoria;
using Egida.Domain.Escaneos;
using Egida.Domain.Usuarios;
using Microsoft.EntityFrameworkCore;

namespace Egida.Application.Tests.Reportes;

/// <summary>T154: exportar reporte CSV/PDF (alcance, estado, saneamiento de CSV y nombre de archivo).</summary>
public class ExportarReporteTests
{
    private sealed class PdfFalso : IGeneradorPdfReporte
    {
        public DatosReporte? Ultimo { get; private set; }

        public byte[] Generar(DatosReporte datos)
        {
            Ultimo = datos;
            return "%PDF-falso"u8.ToArray();
        }
    }

    private readonly DbPrueba _db = DbPrueba.Nueva();
    private readonly RelojFijo _reloj = new();
    private readonly PdfFalso _pdf = new();

    private ServicioReportes Servicio(Usuario u) => new(_db, new UsuarioPrueba(u.Id, u.Rol), _reloj, _pdf);

    private (Usuario Dueno, Escaneo Escaneo) EscaneoTerminado(string nombreActivo = "Juice Shop", params string[] nombres)
    {
        var u = Semilla.CrearUsuario(_db);
        var activo = Semilla.CrearActivo(_db, u.Id, nombre: nombreActivo);
        var e = Semilla.CrearEscaneo(_db, activo.Id, u.Id, EstadoEscaneo.Terminado);
        foreach (var n in nombres) _db.Hallazgos.Add(new Hallazgo(e.Id, Semilla.Datos(Severidad.Alta, n)));
        _db.SaveChanges();
        return (u, e);
    }

    [Fact]
    public async Task Csv_utf8_con_bom_punto_y_coma_y_celdas_neutralizadas()
    {
        var (u, e) = EscaneoTerminado("Tienda", "=HYPERLINK(\"http://x\")", "Inyección; con \"comillas\"", "-2+3", "@SUMA");

        var archivo = await Servicio(u).GenerarAsync(e.Id, "CSV");

        Assert.Equal("text/csv; charset=utf-8", archivo.TipoContenido);
        Assert.Equal(Encoding.UTF8.GetPreamble(), archivo.Contenido[..3]);
        var texto = Encoding.UTF8.GetString(archivo.Contenido[3..]);
        var lineas = texto.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, lineas.Length);
        Assert.StartsWith("Severidad;Hallazgo;Categoría OWASP", lineas[0]);
        Assert.Contains(";\"'=HYPERLINK(\"\"http://x\"\")\";", texto);
        Assert.Contains(";\"Inyección; con \"\"comillas\"\"\";", texto);
        Assert.Contains(";'-2+3;", texto);
        Assert.Contains(";'@SUMA;", texto);
    }

    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+cmd", "'+cmd")]
    [InlineData("\tx", "'\tx")]
    [InlineData("\rx", "\"'\rx\"")]
    [InlineData("normal", "normal")]
    [InlineData("a\nb", "\"a\nb\"")]
    [InlineData(null, "")]
    public void Celda_csv(string? valor, string esperado) => Assert.Equal(esperado, GeneradorCsvReporte.Celda(valor));

    [Fact]
    public async Task Pdf_usa_el_generador_y_audita_la_exportacion()
    {
        var (u, e) = EscaneoTerminado("Juice Shop", "SQLi");

        var archivo = await Servicio(u).GenerarAsync(e.Id, "pdf");

        Assert.Equal("application/pdf", archivo.TipoContenido);
        Assert.Equal($"egida-escaneo-{e.FinalizadoEn!.Value.ToOffset(TimeSpan.FromHours(-5)):yyyy-MM-dd}-juice-shop.pdf", archivo.NombreArchivo);
        Assert.Single(_pdf.Ultimo!.Hallazgos);
        var registro = await _db.RegistrosAuditoria.SingleAsync(r => r.Accion == AccionesAuditoria.ReporteExportado);
        Assert.Equal($"escaneos/{e.Id}/reporte.pdf", registro.Recurso);
        Assert.Equal(u.Id, registro.UsuarioId);
    }

    [Fact]
    public async Task Ajeno_es_404_con_auditoria_y_admin_puede_exportar()
    {
        var (_, e) = EscaneoTerminado();
        var intruso = Semilla.CrearUsuario(_db);
        var admin = Semilla.CrearUsuario(_db, Rol.Administrador);

        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() => Servicio(intruso).GenerarAsync(e.Id, "csv"));
        var archivo = await Servicio(admin).GenerarAsync(e.Id, "csv");

        Assert.Equal(TipoError.NoEncontrado, ex.Tipo);
        Assert.True(await _db.RegistrosAuditoria.AnyAsync(r => r.UsuarioId == intruso.Id && r.Accion == AccionesAuditoria.AccesoDenegado));
        Assert.NotEmpty(archivo.Contenido);
    }

    [Fact]
    public async Task No_terminado_es_conflicto_y_formato_invalido_validacion()
    {
        var u = Semilla.CrearUsuario(_db);
        var activo = Semilla.CrearActivo(_db, u.Id);
        var e = Semilla.CrearEscaneo(_db, activo.Id, u.Id, EstadoEscaneo.EnCurso);

        var conflicto = await Assert.ThrowsAsync<ErrorAplicacion>(() => Servicio(u).GenerarAsync(e.Id, "csv"));
        var invalido = await Assert.ThrowsAsync<ErrorAplicacion>(() => Servicio(u).GenerarAsync(e.Id, "xlsx"));

        Assert.Equal("escaneo_no_terminado", conflicto.Codigo);
        Assert.Equal(TipoError.Conflicto, conflicto.Tipo);
        Assert.Equal(TipoError.Validacion, invalido.Tipo);
        Assert.False(await _db.RegistrosAuditoria.AnyAsync(r => r.Accion == AccionesAuditoria.ReporteExportado));
    }

    [Theory]
    [InlineData("Tienda Ñandú / Producción", "tienda-nandu-produccion")]
    [InlineData("../../etc/passwd", "etc-passwd")]
    [InlineData("***", "activo")]
    [InlineData("App   con   espacios", "app-con-espacios")]
    public void Nombre_de_archivo_saneado(string nombre, string esperado) =>
        Assert.Equal(esperado, ServicioReportes.Sanear(nombre));
}
