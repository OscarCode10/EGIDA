using Egida.Application.Abstracciones;
using Egida.Application.AnalisisIA;
using Egida.Domain.Escaneos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Egida.Application.Tests.AnalisisIA;

/// <summary>T098: AnalizarHallazgos y ReintentarPendientes (FR-022 a FR-025).</summary>
public class AnalizarHallazgosTests
{
    private readonly DbPrueba _db = DbPrueba.Nueva();
    private readonly RelojFijo _reloj = new();
    private readonly EventosEnMemoria _eventos = new();
    private readonly IAFalsa _ia = new();

    private ServicioAnalisisIA Servicio() => new(_db, _ia, _eventos, _reloj, NullLogger<ServicioAnalisisIA>.Instance);

    private (Guid PropietarioId, Escaneo Escaneo, List<Hallazgo> Hallazgos) Preparar(int cantidad,
        EstadoEscaneo estado = EstadoEscaneo.Terminado)
    {
        var u = Semilla.CrearUsuario(_db);
        var activo = Semilla.CrearActivo(_db, u.Id);
        var escaneo = Semilla.CrearEscaneo(_db, activo.Id, u.Id, estado);
        var hallazgos = Semilla.Hallazgos(escaneo.Id,
            Enumerable.Range(0, cantidad).Select(i => (Severidad)(i % 4)).ToArray());
        _db.Hallazgos.AddRange(hallazgos);
        _db.SaveChanges();
        return (u.Id, escaneo, hallazgos);
    }

    [Fact]
    public async Task IA_disponible_analiza_todo_sin_cambiar_la_severidad()
    {
        var (_, escaneo, hallazgos) = Preparar(4);
        var severidades = hallazgos.Select(h => h.Severidad).ToList();

        var (analizados, pendientes) = await Servicio().AnalizarAsync(escaneo.Id, hallazgos, CancellationToken.None);

        Assert.Equal((4, 0), (analizados, pendientes));
        Assert.All(hallazgos, h =>
        {
            Assert.Equal(EstadoAnalisisIA.Analizado, h.EstadoIA);
            Assert.Equal("rf-prueba", h.VersionModeloIA);
            Assert.Equal(1, h.IntentosIA);
        });
        Assert.Equal(severidades, hallazgos.Select(h => h.Severidad).ToList());
    }

    [Fact]
    public async Task IA_caida_deja_pendientes_e_incrementa_intentos()
    {
        var (_, escaneo, hallazgos) = Preparar(3);
        _ia.Disponible = false;

        var (analizados, pendientes) = await Servicio().AnalizarAsync(escaneo.Id, hallazgos, CancellationToken.None);

        Assert.Equal((0, 3), (analizados, pendientes));
        var guardados = await _db.Hallazgos.ToListAsync();
        Assert.All(guardados, h =>
        {
            Assert.Equal(EstadoAnalisisIA.Pendiente, h.EstadoIA);
            Assert.Equal(1, h.IntentosIA);
            Assert.Null(h.PrioridadIA);
        });
        Assert.Equal(EstadoEscaneo.Terminado, escaneo.Estado);
    }

    [Fact]
    public async Task Fallo_a_mitad_conserva_los_lotes_ya_analizados()
    {
        var total = ServicioAnalisisIA.TamanoLote + 50;
        var (_, escaneo, hallazgos) = Preparar(total);
        _ia.FallarDesdeLlamada = 2;

        var (analizados, pendientes) = await Servicio().AnalizarAsync(escaneo.Id, hallazgos, CancellationToken.None);

        Assert.Equal(ServicioAnalisisIA.TamanoLote, analizados);
        Assert.Equal(50, pendientes);
        Assert.Equal(2, _ia.Llamadas);
        Assert.All(hallazgos.Take(ServicioAnalisisIA.TamanoLote), h => Assert.Equal(EstadoAnalisisIA.Analizado, h.EstadoIA));
        Assert.All(hallazgos.Skip(ServicioAnalisisIA.TamanoLote), h => Assert.Equal(EstadoAnalisisIA.Pendiente, h.EstadoIA));
    }

    [Fact]
    public async Task Reintento_exitoso_analiza_pendientes_y_publica_hallazgos_analizados()
    {
        var (propietario, escaneo, hallazgos) = Preparar(3);
        _ia.Disponible = false;
        await Servicio().AnalizarAsync(escaneo.Id, hallazgos, CancellationToken.None);
        _ia.Disponible = true;

        var total = await Servicio().ReintentarPendientesAsync(CancellationToken.None);

        Assert.Equal(3, total);
        Assert.All(await _db.Hallazgos.ToListAsync(), h =>
        {
            Assert.Equal(EstadoAnalisisIA.Analizado, h.EstadoIA);
            Assert.Equal(2, h.IntentosIA);
        });
        var evento = Assert.Single(_eventos.Publicados);
        Assert.Equal(TiposEvento.HallazgosAnalizados, evento.Tipo);
        Assert.Equal(propietario, evento.Propietario);
    }

    [Fact]
    public async Task Reintento_con_IA_no_disponible_no_hace_nada()
    {
        var (_, escaneo, hallazgos) = Preparar(2);
        _ia.Disponible = false;
        await Servicio().AnalizarAsync(escaneo.Id, hallazgos, CancellationToken.None);
        var llamadas = _ia.Llamadas;

        Assert.Equal(0, await Servicio().ReintentarPendientesAsync(CancellationToken.None));
        Assert.Equal(llamadas, _ia.Llamadas);
        Assert.Empty(_eventos.Publicados);
    }

    [Fact]
    public async Task Reintento_ignora_escaneos_que_no_estan_terminados()
    {
        Preparar(2, EstadoEscaneo.EnCurso);

        Assert.Equal(0, await Servicio().ReintentarPendientesAsync(CancellationToken.None));
        Assert.Equal(0, _ia.Llamadas);
    }
}
