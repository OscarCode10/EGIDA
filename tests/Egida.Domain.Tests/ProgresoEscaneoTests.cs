using Egida.Domain.Comun;
using Egida.Domain.Escaneos;

namespace Egida.Domain.Tests;

/// <summary>Progreso por fases del escaneo (RegistrarProgreso, PlanificarFases, FasesEscaneo.Estados).</summary>
public class ProgresoEscaneoTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private static Escaneo EnCurso(params FaseEscaneo[] omitidas)
    {
        var e = new Escaneo(Guid.NewGuid(), Guid.NewGuid(), T0);
        e.Iniciar(T0);
        e.PlanificarFases(omitidas);
        return e;
    }

    [Fact]
    public void Registrar_progreso_avanza_de_fase_y_marca_su_inicio()
    {
        var e = EnCurso();

        Assert.True(e.RegistrarProgreso(FaseEscaneo.Spider, 40, 30, 12, T0.AddSeconds(10)));

        Assert.Equal(FaseEscaneo.Spider, e.FaseActual);
        Assert.Equal(40, e.ProgresoFase);
        Assert.Equal(30, e.ProgresoGlobal);
        Assert.Equal(12, e.UrlsDescubiertas);
        Assert.Equal(T0.AddSeconds(10), e.FaseIniciadaEn);

        // Misma fase: el inicio no cambia; sin cambios devuelve false.
        Assert.True(e.RegistrarProgreso(FaseEscaneo.Spider, 60, 35, null, T0.AddSeconds(20)));
        Assert.Equal(T0.AddSeconds(10), e.FaseIniciadaEn);
        Assert.False(e.RegistrarProgreso(FaseEscaneo.Spider, 60, 35, null, T0.AddSeconds(25)));
    }

    [Fact]
    public void La_fase_no_retrocede()
    {
        var e = EnCurso();
        e.RegistrarProgreso(FaseEscaneo.EscaneoActivo, 10, 60, null, T0);

        var ex = Assert.Throws<ExcepcionDominio>(() => e.RegistrarProgreso(FaseEscaneo.Spider, 0, 60, null, T0));
        Assert.Equal("transicion_invalida", ex.Codigo);
        Assert.Equal(FaseEscaneo.EscaneoActivo, e.FaseActual);
    }

    [Fact]
    public void No_entra_en_una_fase_omitida()
    {
        var e = EnCurso(FaseEscaneo.InicioSesion, FaseEscaneo.SpiderAjax);

        var ex = Assert.Throws<ExcepcionDominio>(() => e.RegistrarProgreso(FaseEscaneo.SpiderAjax, 0, 40, null, T0));
        Assert.Equal("transicion_invalida", ex.Codigo);
        Assert.Null(e.FaseActual);
        Assert.Equal("InicioSesion,SpiderAjax", e.FasesOmitidas);
    }

    [Fact]
    public void Solo_las_fases_opcionales_pueden_omitirse()
    {
        var e = EnCurso(FaseEscaneo.Spider, FaseEscaneo.EscaneoActivo);
        Assert.Equal("EscaneoActivo", e.FasesOmitidas);
    }

    [Fact]
    public void Progreso_global_es_monotono_y_no_pasa_de_99_hasta_terminar()
    {
        var e = EnCurso();
        e.RegistrarProgreso(FaseEscaneo.Spider, 50, 40, null, T0);

        e.RegistrarProgreso(FaseEscaneo.Spider, 60, 20, null, T0);
        Assert.Equal(40, e.ProgresoGlobal);

        e.RegistrarProgreso(FaseEscaneo.AnalisisIA, 100, 150, null, T0);
        Assert.Equal(99, e.ProgresoGlobal);

        e.Terminar(3, T0.AddMinutes(1));
        Assert.Equal(100, e.ProgresoGlobal);
        Assert.Null(e.FaseActual);
        Assert.Null(e.ProgresoFase);
    }

    [Fact]
    public void Porcentaje_de_fase_se_acota_y_las_urls_no_disminuyen()
    {
        var e = EnCurso();
        e.RegistrarProgreso(FaseEscaneo.Spider, 140, 10, 20, T0);
        Assert.Equal(100, e.ProgresoFase);

        e.RegistrarProgreso(FaseEscaneo.Spider, -5, 10, 8, T0);
        Assert.Equal(0, e.ProgresoFase);
        Assert.Equal(20, e.UrlsDescubiertas);
    }

    [Fact]
    public void Fallar_guarda_la_fase_del_fallo()
    {
        var e = EnCurso();
        e.RegistrarProgreso(FaseEscaneo.EscaneoActivo, 30, 55, null, T0);

        e.Fallar(MotivosFallo.TiempoExcedido, T0.AddMinutes(15));

        Assert.Equal(FaseEscaneo.EscaneoActivo, e.FaseFallo);
        Assert.Null(e.FaseActual);
        Assert.Null(e.ProgresoFase);
        Assert.Equal(55, e.ProgresoGlobal);
    }

    [Fact]
    public void Fuera_de_en_curso_no_se_registra_progreso_ni_se_planifican_fases()
    {
        var pendiente = new Escaneo(Guid.NewGuid(), Guid.NewGuid(), T0);
        Assert.Throws<ExcepcionDominio>(() => pendiente.RegistrarProgreso(FaseEscaneo.Preparacion, 0, 0, null, T0));
        Assert.Throws<ExcepcionDominio>(() => pendiente.PlanificarFases([]));

        var terminado = EnCurso();
        terminado.Terminar(0, T0);
        Assert.Throws<ExcepcionDominio>(() => terminado.RegistrarProgreso(FaseEscaneo.AnalisisIA, 0, 0, null, T0));
    }

    [Fact]
    public void Fase_no_definida_es_invalida()
    {
        var e = EnCurso();
        var ex = Assert.Throws<ExcepcionDominio>(() => e.RegistrarProgreso((FaseEscaneo)99, 0, 0, null, T0));
        Assert.Equal("validacion", ex.Codigo);
    }

    [Fact]
    public void Estados_en_curso_marca_completadas_en_curso_omitidas_y_pendientes()
    {
        var e = EnCurso(FaseEscaneo.InicioSesion);
        e.RegistrarProgreso(FaseEscaneo.Spider, 10, 20, null, T0);

        var estados = FasesEscaneo.Estados(e).ToDictionary(x => x.Fase, x => x.Estado);

        Assert.Equal(FasesEscaneo.Orden.Count, estados.Count);
        Assert.Equal(EstadoFase.Completada, estados[FaseEscaneo.Preparacion]);
        Assert.Equal(EstadoFase.Omitida, estados[FaseEscaneo.InicioSesion]);
        Assert.Equal(EstadoFase.Completada, estados[FaseEscaneo.UrlsSemilla]);
        Assert.Equal(EstadoFase.EnCurso, estados[FaseEscaneo.Spider]);
        Assert.Equal(EstadoFase.Pendiente, estados[FaseEscaneo.SpiderAjax]);
        Assert.Equal(EstadoFase.Pendiente, estados[FaseEscaneo.AnalisisIA]);
    }

    [Fact]
    public void Estados_fallido_marca_la_fase_del_fallo()
    {
        var e = EnCurso(FaseEscaneo.SpiderAjax);
        e.RegistrarProgreso(FaseEscaneo.AnalisisPasivo, 10, 40, null, T0);
        e.Fallar(MotivosFallo.ObjetivoNoDisponible, T0);

        var estados = FasesEscaneo.Estados(e).ToDictionary(x => x.Fase, x => x.Estado);

        Assert.Equal(EstadoFase.Completada, estados[FaseEscaneo.Spider]);
        Assert.Equal(EstadoFase.Omitida, estados[FaseEscaneo.SpiderAjax]);
        Assert.Equal(EstadoFase.Fallida, estados[FaseEscaneo.AnalisisPasivo]);
        Assert.Equal(EstadoFase.Pendiente, estados[FaseEscaneo.EscaneoActivo]);
    }

    [Fact]
    public void Estados_terminado_y_pendiente()
    {
        var terminado = EnCurso(FaseEscaneo.EscaneoActivo);
        terminado.Terminar(0, T0);
        Assert.All(FasesEscaneo.Estados(terminado), x => Assert.Equal(
            x.Fase == FaseEscaneo.EscaneoActivo ? EstadoFase.Omitida : EstadoFase.Completada, x.Estado));

        var pendiente = new Escaneo(Guid.NewGuid(), Guid.NewGuid(), T0);
        Assert.All(FasesEscaneo.Estados(pendiente), x => Assert.Equal(EstadoFase.Pendiente, x.Estado));
    }

    [Fact]
    public void Serializar_y_leer_fases_omitidas()
    {
        var texto = FasesEscaneo.Serializar([FaseEscaneo.SpiderAjax, FaseEscaneo.InicioSesion, FaseEscaneo.SpiderAjax]);
        Assert.Equal("InicioSesion,SpiderAjax", texto);
        Assert.Equal([FaseEscaneo.InicioSesion, FaseEscaneo.SpiderAjax], FasesEscaneo.Leer(texto));
        Assert.Equal([FaseEscaneo.Spider], FasesEscaneo.Leer(" Spider , desconocida "));
        Assert.Empty(FasesEscaneo.Leer(null));
    }
}
