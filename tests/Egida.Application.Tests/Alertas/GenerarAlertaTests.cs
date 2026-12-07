using Egida.Application.Alertas;
using Egida.Domain.Escaneos;
using Egida.Domain.Usuarios;
using Microsoft.EntityFrameworkCore;

namespace Egida.Application.Tests.Alertas;

/// <summary>T116: caso de uso GenerarAlerta (FR-027).</summary>
public class GenerarAlertaTests
{
    private readonly DbPrueba _db = DbPrueba.Nueva();
    private readonly RelojFijo _reloj = new();

    private (Usuario Propietario, Domain.Activos.Activo Activo, Escaneo Escaneo) Preparar()
    {
        var u = Semilla.CrearUsuario(_db);
        var activo = Semilla.CrearActivo(_db, u.Id);
        var escaneo = Semilla.CrearEscaneo(_db, activo.Id, u.Id, EstadoEscaneo.Terminado);
        return (u, activo, escaneo);
    }

    [Fact]
    public async Task Escaneo_con_altas_genera_una_alerta_para_el_propietario()
    {
        var (u, activo, escaneo) = Preparar();
        var hallazgos = Semilla.Hallazgos(escaneo.Id, Severidad.Alta, Severidad.Alta, Severidad.Media);
        hallazgos[0].RegistrarAnalisisIA(PrioridadIA.Alta, 0.8m, "posible FP", "rf", _reloj.Ahora);

        var alerta = await new GeneradorAlertas(_db, _reloj).CrearSiCorrespondeAsync(escaneo, activo, hallazgos, CancellationToken.None);
        await _db.SaveChangesAsync();

        Assert.NotNull(alerta);
        Assert.Equal(u.Id, alerta.DestinatarioId);
        Assert.Equal(u.Correo, alerta.CorreoDestino);
        Assert.Equal(escaneo.Id, alerta.EscaneoId);
        Assert.Equal(2, alerta.TotalAltas);
        Assert.Equal(1, alerta.TotalPosiblesFp);
        Assert.Contains(activo.Nombre, alerta.Resumen);
        Assert.Single(await _db.Alertas.ToListAsync());
    }

    [Fact]
    public async Task Todas_las_altas_como_posible_falso_positivo_generan_alerta_igual()
    {
        var (_, activo, escaneo) = Preparar();
        var hallazgos = Semilla.Hallazgos(escaneo.Id, Severidad.Alta, Severidad.Alta);
        foreach (var h in hallazgos) h.RegistrarAnalisisIA(PrioridadIA.Baja, 0.9m, "posible FP", "rf", _reloj.Ahora);

        var alerta = await new GeneradorAlertas(_db, _reloj).CrearSiCorrespondeAsync(escaneo, activo, hallazgos, CancellationToken.None);

        Assert.NotNull(alerta);
        Assert.Equal(2, alerta.TotalAltas);
        Assert.Equal(2, alerta.TotalPosiblesFp);
    }

    [Fact]
    public async Task Sin_altas_no_genera_alerta()
    {
        var (_, activo, escaneo) = Preparar();
        var hallazgos = Semilla.Hallazgos(escaneo.Id, Severidad.Media, Severidad.Baja, Severidad.Informativa);

        var alerta = await new GeneradorAlertas(_db, _reloj).CrearSiCorrespondeAsync(escaneo, activo, hallazgos, CancellationToken.None);
        await _db.SaveChangesAsync();

        Assert.Null(alerta);
        Assert.Empty(await _db.Alertas.ToListAsync());
    }
}
