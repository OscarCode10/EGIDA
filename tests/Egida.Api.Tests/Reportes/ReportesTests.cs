using System.Net;
using System.Text;
using Egida.Api.Tests.Infraestructura;
using Egida.Domain.Auditoria;
using Egida.Domain.Escaneos;
using Egida.Domain.Usuarios;

namespace Egida.Api.Tests.Reportes;

/// <summary>T155: GET /api/escaneos/{id}/reporte (CSV y PDF reales con QuestPDF) y aislamiento entre clientes.</summary>
[Collection(ColeccionApi.Nombre)]
public class ReportesTests(FabricaApiEgida api)
{
    private async Task<(Usuario Dueno, Escaneo Escaneo)> EscaneoAsync()
    {
        var dueno = await api.CrearUsuarioAsync();
        var activo = await api.CrearActivoAsync(dueno.Id, nombre: "Juice Shop Demo");
        var e = await api.CrearEscaneoTerminadoAsync(activo.Id, dueno.Id, (Severidad.Alta, PrioridadIA.Alta, "=cmd|' /C calc'!A0"),
            (Severidad.Media, null, "Cabecera CSP ausente"));
        return (dueno, e);
    }

    [Fact]
    public async Task Csv_con_cabeceras_de_descarga_bom_y_neutralizacion()
    {
        var (dueno, e) = await EscaneoAsync();

        var r = await api.ClienteCon(dueno).GetAsync($"/api/escaneos/{e.Id}/reporte?formato=csv");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("text/csv", r.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", r.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Matches(@"^egida-escaneo-\d{4}-\d{2}-\d{2}-juice-shop-demo\.csv$", r.Content.Headers.ContentDisposition.FileName!.Trim('"'));
        Assert.Contains("no-store", r.Headers.CacheControl!.ToString());
        var bytes = await r.Content.ReadAsByteArrayAsync();
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
        var texto = Encoding.UTF8.GetString(bytes[3..]);
        Assert.Contains("'=cmd|' /C calc'!A0", texto);
        Assert.Equal(3, texto.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Length);
        Assert.True(await api.EnBdAsync(db => Task.FromResult(db.RegistrosAuditoria.Any(a =>
            a.UsuarioId == dueno.Id && a.Accion == AccionesAuditoria.ReporteExportado && a.Recurso == $"escaneos/{e.Id}/reporte.csv"))));
    }

    [Fact]
    public async Task Pdf_real_empieza_con_cabecera_pdf_y_admin_puede_descargar()
    {
        var (_, e) = await EscaneoAsync();
        var admin = await api.CrearUsuarioAsync(Rol.Administrador);

        var r = await api.ClienteCon(admin).GetAsync($"/api/escaneos/{e.Id}/reporte?formato=pdf");

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("application/pdf", r.Content.Headers.ContentType!.MediaType);
        Assert.EndsWith(".pdf", r.Content.Headers.ContentDisposition!.FileName!.Trim('"'));
        var bytes = await r.Content.ReadAsByteArrayAsync();
        Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.True(bytes.Length > 1000);
    }

    [Fact]
    public async Task Ajeno_404_no_terminado_409_y_formato_invalido_400()
    {
        var (dueno, e) = await EscaneoAsync();
        var intruso = await api.CrearUsuarioAsync();
        var otroActivo = await api.CrearActivoAsync(dueno.Id, FabricaApiEgida.ObjetivoPermitido + "/otro");
        var pendiente = await api.EnBdAsync(async db =>
        {
            var p = new Escaneo(otroActivo.Id, dueno.Id, DateTimeOffset.UtcNow);
            db.Escaneos.Add(p);
            await db.SaveChangesAsync();
            return p;
        });
        var http = api.ClienteCon(dueno);

        var ajeno = await api.ClienteCon(intruso).GetAsync($"/api/escaneos/{e.Id}/reporte?formato=pdf");
        var noTerminado = await http.GetAsync($"/api/escaneos/{pendiente.Id}/reporte?formato=csv");
        var invalido = await http.GetAsync($"/api/escaneos/{e.Id}/reporte?formato=xlsx");
        var sinFormato = await http.GetAsync($"/api/escaneos/{e.Id}/reporte");

        Assert.Equal(HttpStatusCode.NotFound, ajeno.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, noTerminado.StatusCode);
        Assert.Equal("escaneo_no_terminado", await FabricaApiEgida.CodigoAsync(noTerminado));
        Assert.Equal(HttpStatusCode.BadRequest, invalido.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, sinFormato.StatusCode);
    }

    [Fact]
    public async Task Listado_filtra_por_estado_terminado()
    {
        var (dueno, e) = await EscaneoAsync();

        var r = await api.ClienteCon(dueno).GetStringAsync("/api/escaneos?estado=Terminado");
        var malo = await api.ClienteCon(dueno).GetAsync("/api/escaneos?estado=Raro");

        Assert.Contains(e.Id.ToString(), r);
        Assert.Equal(HttpStatusCode.BadRequest, malo.StatusCode);
    }
}
