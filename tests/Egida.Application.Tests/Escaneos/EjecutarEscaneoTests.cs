using Egida.Application.Abstracciones;
using Egida.Application.Alertas;
using Egida.Application.AnalisisIA;
using Egida.Application.Escaneos;
using Egida.Domain.Escaneos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Egida.Application.Tests.Escaneos;

/// <summary>T049: caso de uso EjecutarEscaneo con escáner falso (FR-013, FR-016, FR-017).</summary>
public class EjecutarEscaneoTests
{
    private readonly DbPrueba _db = DbPrueba.Nueva();
    private readonly RelojFijo _reloj = new();
    private readonly ListaBlancaFija _lista = new();
    private readonly EventosEnMemoria _eventos = new();
    private readonly EscanerFalso _escaner = new();
    private readonly IAFalsa _ia = new();
    private readonly OpcionesEscaneo _opciones = new();

    private readonly EscanerFalso _escanerCompleto = new() { Perfil = PerfilEscaneo.Completo };

    private EjecutorEscaneos Ejecutor(params IEscaner[] escaneres) => new(_db, _lista,
        escaneres.Length == 0 ? [_escaner] : escaneres,
        new ServicioAnalisisIA(_db, _ia, _eventos, _reloj, NullLogger<ServicioAnalisisIA>.Instance),
        new GeneradorAlertas(_db, _reloj), _eventos, _reloj, Options.Create(_opciones),
        NullLogger<EjecutorEscaneos>.Instance);

    private Escaneo Preparar(EstadoEscaneo estado = EstadoEscaneo.EnCurso, PerfilEscaneo perfil = PerfilEscaneo.Rapido)
    {
        var u = Semilla.CrearUsuario(_db);
        var activo = Semilla.CrearActivo(_db, u.Id);
        return Semilla.CrearEscaneo(_db, activo.Id, u.Id, estado, perfil: perfil);
    }

    private List<string> EstadosPublicados() => _eventos.Publicados
        .Where(p => p.Tipo == TiposEvento.EscaneoActualizado)
        .Select(p => (string)p.Datos.GetType().GetProperty("estado")!.GetValue(p.Datos)!)
        .ToList();

    [Fact]
    public async Task Objetivo_que_salio_de_la_lista_blanca_falla_sin_llamar_al_escaner()
    {
        var escaneo = Preparar();
        _lista.Lista.Clear();

        await Ejecutor().EjecutarAsync(escaneo.Id, CancellationToken.None);

        Assert.Equal(EstadoEscaneo.Fallido, escaneo.Estado);
        Assert.Equal(MotivosFallo.ObjetivoNoAutorizado, escaneo.MotivoFallo);
        Assert.Equal(0, _escaner.Llamadas);
        Assert.Equal("Fallido", EstadosPublicados().Last());
    }

    [Fact]
    public async Task Error_del_escaner_falla_con_objetivo_no_disponible()
    {
        var escaneo = Preparar();
        _escaner.Comportamiento = _ => throw new HttpRequestException("conexión rechazada");

        await Ejecutor().EjecutarAsync(escaneo.Id, CancellationToken.None);

        Assert.Equal(EstadoEscaneo.Fallido, escaneo.Estado);
        Assert.StartsWith(MotivosFallo.ObjetivoNoDisponible, escaneo.MotivoFallo);
        Assert.Equal(1, _escaner.Llamadas);
        Assert.Empty(await _db.Hallazgos.ToListAsync());
    }

    [Fact]
    public async Task Superar_el_tiempo_maximo_falla_con_tiempo_excedido()
    {
        var escaneo = Preparar();
        _opciones.Perfiles.Rapido.TiempoMaximoMinutos = 0; // se cancela de inmediato
        _escaner.Comportamiento = async ct =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return [];
        };

        await Ejecutor().EjecutarAsync(escaneo.Id, CancellationToken.None);

        Assert.Equal(EstadoEscaneo.Fallido, escaneo.Estado);
        // Sin avance del escáner, el fallo ocurre en la fase inicial (Preparación).
        Assert.Equal(EjecutorEscaneos.MotivoConFase(MotivosFallo.TiempoExcedido, FaseEscaneo.Preparacion), escaneo.MotivoFallo);
        Assert.Equal(FaseEscaneo.Preparacion, escaneo.FaseFallo);
    }

    [Fact]
    public void Tiempo_maximo_por_defecto_es_15_minutos_en_rapido_y_60_en_completo()
    {
        var o = new OpcionesEscaneo();
        Assert.Equal(15, o.Perfil(PerfilEscaneo.Rapido).TiempoMaximoMinutos);
        Assert.Equal(60, o.Perfil(PerfilEscaneo.Completo).TiempoMaximoMinutos);
        Assert.True(o.Disponible(PerfilEscaneo.Rapido));
        Assert.False(o.Disponible(PerfilEscaneo.Completo));
        Assert.Null(o.Perfil(PerfilEscaneo.Completo).Reglas()); // todas las reglas
        Assert.False(o.Perfil(PerfilEscaneo.Completo).SpiderAjax);
    }

    [Fact]
    public async Task Escaneo_completo_usa_solo_el_escaner_de_su_carril()
    {
        var escaneo = Preparar(perfil: PerfilEscaneo.Completo);

        await Ejecutor(_escaner, _escanerCompleto).EjecutarAsync(escaneo.Id, CancellationToken.None);

        Assert.Equal(EstadoEscaneo.Terminado, escaneo.Estado);
        Assert.Equal(1, _escanerCompleto.Llamadas);
        Assert.Equal(0, _escaner.Llamadas);
    }

    [Fact]
    public async Task Escaneo_completo_sin_carril_falla_sin_usar_el_zap_rapido()
    {
        var escaneo = Preparar(perfil: PerfilEscaneo.Completo);

        await Ejecutor(_escaner).EjecutarAsync(escaneo.Id, CancellationToken.None);

        Assert.Equal(EstadoEscaneo.Fallido, escaneo.Estado);
        Assert.Equal(MotivosFallo.PerfilNoDisponible, escaneo.MotivoFallo);
        Assert.Equal(0, _escaner.Llamadas);
    }

    [Fact]
    public async Task Escaneo_completo_usa_el_tiempo_maximo_de_su_perfil()
    {
        var escaneo = Preparar(perfil: PerfilEscaneo.Completo);
        _opciones.Perfiles.Completo.TiempoMaximoMinutos = 0;
        _escanerCompleto.Comportamiento = async ct =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return [];
        };

        await Ejecutor(_escaner, _escanerCompleto).EjecutarAsync(escaneo.Id, CancellationToken.None);

        Assert.StartsWith(MotivosFallo.TiempoExcedido + " (fase: ", escaneo.MotivoFallo);
    }

    [Fact]
    public async Task Exito_termina_con_hallazgos_analizados_y_publica_cada_transicion()
    {
        var escaneo = Preparar(EstadoEscaneo.Pendiente);
        _escaner.Comportamiento = _ => Task.FromResult<IReadOnlyList<DatosHallazgo>>(
            [Semilla.Datos(Severidad.Alta), Semilla.Datos(Severidad.Media), Semilla.Datos(Severidad.Baja)]);

        await Ejecutor().EjecutarAsync(escaneo.Id, CancellationToken.None);

        Assert.Equal(EstadoEscaneo.Terminado, escaneo.Estado);
        Assert.Equal(3, escaneo.TotalHallazgos);
        Assert.NotNull(escaneo.IniciadoEn);
        var hallazgos = await _db.Hallazgos.ToListAsync();
        Assert.Equal(3, hallazgos.Count);
        Assert.All(hallazgos, h => Assert.Equal(EstadoAnalisisIA.Analizado, h.EstadoIA));
        Assert.Equal(new[] { "EnCurso", "Terminado" }, EstadosPublicados());
        Assert.Contains(_eventos.Publicados, p => p.Tipo == TiposEvento.HallazgosAnalizados);
        Assert.Contains(_eventos.Publicados, p => p.Tipo == TiposEvento.AlertaCreada);
        Assert.Single(await _db.Alertas.ToListAsync());
    }

    [Fact]
    public async Task Hallazgo_incompleto_se_descarta_sin_fallar_el_escaneo()
    {
        var escaneo = Preparar();
        var incompleto = Semilla.Datos(Severidad.Media) with { Severidad = null };
        _escaner.Comportamiento = _ => Task.FromResult<IReadOnlyList<DatosHallazgo>>([Semilla.Datos(Severidad.Media), incompleto]);

        await Ejecutor().EjecutarAsync(escaneo.Id, CancellationToken.None);

        Assert.Equal(EstadoEscaneo.Terminado, escaneo.Estado);
        Assert.Equal(1, escaneo.TotalHallazgos);
        Assert.Empty(await _db.Alertas.ToListAsync());
        Assert.DoesNotContain(_eventos.Publicados, p => p.Tipo == TiposEvento.AlertaCreada);
    }

    [Fact]
    public async Task IA_caida_deja_hallazgos_pendientes_y_el_escaneo_igual_terminado()
    {
        var escaneo = Preparar();
        _ia.Disponible = false;
        _escaner.Comportamiento = _ => Task.FromResult<IReadOnlyList<DatosHallazgo>>([Semilla.Datos(Severidad.Alta)]);

        await Ejecutor().EjecutarAsync(escaneo.Id, CancellationToken.None);

        Assert.Equal(EstadoEscaneo.Terminado, escaneo.Estado);
        var h = await _db.Hallazgos.SingleAsync();
        Assert.Equal(EstadoAnalisisIA.Pendiente, h.EstadoIA);
        Assert.Equal(1, h.IntentosIA);
        // La alerta se genera igual (la IA no bloquea FR-027).
        Assert.Single(await _db.Alertas.ToListAsync());
    }

    [Fact]
    public async Task Excepcion_de_la_IA_no_falla_el_escaneo()
    {
        var escaneo = Preparar();
        _escaner.Comportamiento = _ => Task.FromResult<IReadOnlyList<DatosHallazgo>>([Semilla.Datos(Severidad.Baja)]);
        var ejecutor = new EjecutorEscaneos(_db, _lista, [_escaner],
            new ServicioAnalisisIA(_db, new IAQueLanza(), _eventos, _reloj, NullLogger<ServicioAnalisisIA>.Instance),
            new GeneradorAlertas(_db, _reloj), _eventos, _reloj, Options.Create(_opciones),
            NullLogger<EjecutorEscaneos>.Instance);

        await ejecutor.EjecutarAsync(escaneo.Id, CancellationToken.None);

        Assert.Equal(EstadoEscaneo.Terminado, escaneo.Estado);
        Assert.Equal(EstadoAnalisisIA.Pendiente, (await _db.Hallazgos.SingleAsync()).EstadoIA);
    }

    [Fact]
    public async Task Fallo_del_escaner_indica_la_fase_en_el_motivo_y_en_el_evento()
    {
        var escaneo = Preparar();
        _escaner.Fases.AddRange([(FaseEscaneo.Spider, 100), (FaseEscaneo.EscaneoActivo, 40)]);
        _escaner.Comportamiento = _ => throw new HttpRequestException("conexión rechazada");

        await Ejecutor().EjecutarAsync(escaneo.Id, CancellationToken.None);

        Assert.Equal(EstadoEscaneo.Fallido, escaneo.Estado);
        Assert.StartsWith(MotivosFallo.ObjetivoNoDisponible, escaneo.MotivoFallo);
        Assert.EndsWith("(fase: Escaneo activo)", escaneo.MotivoFallo);
        Assert.Equal(FaseEscaneo.EscaneoActivo, escaneo.FaseFallo);
        var evento = _eventos.Publicados.Last(p => p.Tipo == TiposEvento.EscaneoActualizado).Datos;
        Assert.Equal("EscaneoActivo", evento.GetType().GetProperty("faseFallo")!.GetValue(evento));
    }

    [Fact]
    public async Task Fallo_antes_de_escanear_no_lleva_fase()
    {
        var escaneo = Preparar();
        _lista.Lista.Clear();

        await Ejecutor().EjecutarAsync(escaneo.Id, CancellationToken.None);

        Assert.Equal(MotivosFallo.ObjetivoNoAutorizado, escaneo.MotivoFallo);
        Assert.Null(escaneo.FaseFallo);
        Assert.DoesNotContain(_eventos.Publicados, p => p.Tipo == TiposEvento.ProgresoEscaneo);
    }

    [Fact]
    public async Task Exito_planifica_fases_publica_progreso_y_termina_al_100()
    {
        var escaneo = Preparar();
        _escaner.Fases.AddRange([(FaseEscaneo.Spider, 50), (FaseEscaneo.EscaneoActivo, 100)]);

        await Ejecutor().EjecutarAsync(escaneo.Id, CancellationToken.None);

        Assert.Equal(EstadoEscaneo.Terminado, escaneo.Estado);
        Assert.Equal(100, escaneo.ProgresoGlobal);
        Assert.Null(escaneo.FaseActual);
        // Lista blanca de prueba: sin login ni spider AJAX.
        Assert.Equal("InicioSesion,SpiderAjax", escaneo.FasesOmitidas);
        var progresos = _eventos.Publicados.Where(p => p.Tipo == TiposEvento.ProgresoEscaneo).ToList();
        Assert.True(progresos.Count >= 2);
        var ultimo = progresos.Last().Datos;
        var dto = (Comun.ProgresoEscaneoDto)ultimo.GetType().GetProperty("progreso")!.GetValue(ultimo)!;
        Assert.Equal("AnalisisIA", dto.Fase); // ForzarAsync antes de la IA
        var terminado = _eventos.Publicados.Last(p => p.Tipo == TiposEvento.EscaneoActualizado).Datos;
        Assert.Equal("Juice Shop", terminado.GetType().GetProperty("activo")!.GetValue(terminado));
        Assert.Equal(0, terminado.GetType().GetProperty("totalAltas")!.GetValue(terminado));
    }

    [Fact]
    public void Motivo_con_fase_respeta_el_maximo_de_500_caracteres()
    {
        Assert.Equal("Interrumpido", EjecutorEscaneos.MotivoConFase("Interrumpido", null));
        Assert.Equal("Tiempo excedido (fase: Spider AJAX)",
            EjecutorEscaneos.MotivoConFase(MotivosFallo.TiempoExcedido, FaseEscaneo.SpiderAjax));

        var largo = EjecutorEscaneos.MotivoConFase(new string('x', 600), FaseEscaneo.EscaneoActivo);
        Assert.Equal(500, largo.Length);
        Assert.EndsWith(" (fase: Escaneo activo)", largo);
    }

    private sealed class IAQueLanza : IAnalizadorIA
    {
        public Task<RespuestaIA?> AnalizarAsync(Guid escaneoId, IReadOnlyList<Hallazgo> hallazgos, CancellationToken ct) =>
            throw new HttpRequestException("IA caída");

        public Task<bool> DisponibleAsync(CancellationToken ct) => Task.FromResult(false);
    }
}
