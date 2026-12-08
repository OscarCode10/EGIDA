using Egida.Application.Abstracciones;
using Egida.Application.Comun;
using Egida.Application.Escaneos;
using Egida.Domain.Activos;
using Egida.Domain.Alertas;
using Egida.Domain.Auditoria;
using Egida.Domain.Escaneos;
using Egida.Domain.Usuarios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Egida.Application.Tests.Escaneos;

/// <summary>Plan de fases (omitidas y progreso global) del escaneo.</summary>
public class PlanFasesTests
{
    private const string Origen = "http://juice-shop:3000";

    private static ObjetivoPermitido Objetivo(bool ajax = false, string? urlLogin = null, params string[] semillas) => new()
    {
        Url = Origen, Nombre = "Juice Shop", UrlsSemilla = [.. semillas], UsarSpiderAjax = ajax,
        Autenticacion = urlLogin is null ? null : new AutenticacionObjetivo
        {
            UrlLogin = urlLogin, RutaToken = "authentication.token", Usuario = "usuario", Contrasena = "ficticia",
        },
    };

    [Fact]
    public void Sin_login_ni_spider_ajax_esas_fases_quedan_omitidas_con_peso_cero()
    {
        var plan = PlanFases.Crear(Objetivo(), OpcionesPerfilEscaneo.RapidoPorDefecto());

        Assert.Equal([FaseEscaneo.InicioSesion, FaseEscaneo.SpiderAjax], plan.Omitidas);
        Assert.Equal(0, plan.Peso(FaseEscaneo.InicioSesion));
        Assert.Equal(0, plan.Peso(FaseEscaneo.SpiderAjax));
        Assert.Equal(PlanFases.SegundosPorUrlSemilla, plan.Peso(FaseEscaneo.UrlsSemilla));
        Assert.Equal(120 + PlanFases.SegundosPasivoTrasActivo, plan.Peso(FaseEscaneo.EscaneoActivo));
    }

    [Fact]
    public void Con_login_valido_y_spider_ajax_no_se_omite_nada()
    {
        var plan = PlanFases.Crear(Objetivo(ajax: true, urlLogin: "/rest/user/login", "/a", "/b"),
            OpcionesPerfilEscaneo.RapidoPorDefecto());

        Assert.Empty(plan.Omitidas);
        Assert.Equal(3 * PlanFases.SegundosPorUrlSemilla, plan.Peso(FaseEscaneo.UrlsSemilla));
    }

    [Fact]
    public void Login_fuera_del_origen_o_perfil_sin_ajax_ni_activo_omiten_sus_fases()
    {
        var perfil = OpcionesPerfilEscaneo.RapidoPorDefecto();
        perfil.SpiderAjax = false;
        perfil.EscaneoActivo = false;

        var plan = PlanFases.Crear(Objetivo(ajax: true, urlLogin: "//otro-sitio/login"), perfil);

        Assert.Equal([FaseEscaneo.InicioSesion, FaseEscaneo.SpiderAjax, FaseEscaneo.EscaneoActivo], plan.Omitidas);
        Assert.False(PlanFases.UsaInicioSesion(Objetivo(urlLogin: "http://otro-sitio/login")));
        Assert.True(PlanFases.UsaInicioSesion(Objetivo(urlLogin: "/rest/user/login")));
    }

    [Fact]
    public void Global_pondera_por_peso_de_las_fases_aplicables()
    {
        // Pesos Rápido sin login ni AJAX: 3 + 2 + 60 + 60 + 135 + 3 + 5 = 268.
        var plan = PlanFases.Crear(Objetivo(), OpcionesPerfilEscaneo.RapidoPorDefecto());

        Assert.Equal(0, plan.Global(FaseEscaneo.Preparacion, 0));
        Assert.Equal(5 * 100 / 268, plan.Global(FaseEscaneo.Spider, 0));
        Assert.Equal(35 * 100 / 268, plan.Global(FaseEscaneo.Spider, 50));
        // Una fase omitida no suma: SpiderAjax al 100 % equivale al inicio de AnalisisPasivo.
        Assert.Equal(plan.Global(FaseEscaneo.AnalisisPasivo, 0), plan.Global(FaseEscaneo.SpiderAjax, 100));
        Assert.Equal(99, plan.Global(FaseEscaneo.AnalisisIA, 100));
        Assert.Equal(plan.Global(FaseEscaneo.Spider, 0), plan.Global(FaseEscaneo.Spider, null));
    }

    [Fact]
    public void Global_es_creciente_al_recorrer_las_fases_en_orden()
    {
        var plan = PlanFases.Crear(Objetivo(ajax: true, urlLogin: "/rest/user/login"), OpcionesPerfilEscaneo.RapidoPorDefecto());
        var previo = -1;
        foreach (var fase in FasesEscaneo.Orden)
            foreach (var p in new[] { 0, 50, 100 })
            {
                var g = plan.Global(fase, p);
                Assert.True(g >= previo, $"{fase} {p}% retrocedió ({g} < {previo})");
                Assert.InRange(g, 0, 99);
                previo = g;
            }
    }
}

/// <summary>ReportadorProgresoEscaneo: persistencia, throttling de 2 s y tolerancia a fallos.</summary>
public class ReportadorProgresoEscaneoTests
{
    private readonly DbPrueba _db = DbPrueba.Nueva();
    private readonly RelojFijo _reloj = new();
    private readonly EventosEnMemoria _eventos = new();
    private readonly Escaneo _escaneo;
    private readonly Guid _propietario;
    private readonly PlanFases _plan = PlanFases.Crear(
        new ObjetivoPermitido { Url = "http://juice-shop:3000", Nombre = "Juice Shop" }, OpcionesPerfilEscaneo.RapidoPorDefecto());

    public ReportadorProgresoEscaneoTests()
    {
        var u = Semilla.CrearUsuario(_db);
        _propietario = u.Id;
        var activo = Semilla.CrearActivo(_db, u.Id);
        _escaneo = Semilla.CrearEscaneo(_db, activo.Id, u.Id, EstadoEscaneo.EnCurso);
        _escaneo.PlanificarFases(_plan.Omitidas);
    }

    private ReportadorProgresoEscaneo Reportador(IEgidaDbContext? db = null) =>
        new(db ?? _db, _escaneo, _propietario, _plan, _eventos, _reloj, NullLogger.Instance);

    private List<ProgresoEscaneoDto> Progresos() => _eventos.Publicados
        .Where(p => p.Tipo == TiposEvento.ProgresoEscaneo)
        .Select(p => (ProgresoEscaneoDto)p.Datos.GetType().GetProperty("progreso")!.GetValue(p.Datos)!)
        .ToList();

    [Fact]
    public async Task Publica_como_maximo_un_evento_cada_dos_segundos_y_luego_lo_pendiente()
    {
        var r = Reportador();

        await r.ReportarAsync(FaseEscaneo.Preparacion, 0);
        _reloj.Ahora += TimeSpan.FromSeconds(1);
        await r.ReportarAsync(FaseEscaneo.UrlsSemilla, 50);
        await r.ReportarAsync(FaseEscaneo.Spider, 10, 7);

        Assert.Equal(1, r.Publicados);
        Assert.Equal(FaseEscaneo.Spider, _escaneo.FaseActual); // la entidad sí avanza

        _reloj.Ahora += TimeSpan.FromSeconds(1);
        await r.ReportarAsync(FaseEscaneo.Spider, 10); // sin cambios, pero había avance pendiente

        Assert.Equal(2, r.Publicados);
        var ultimo = Progresos().Last();
        Assert.Equal("Spider", ultimo.Fase);
        Assert.Equal(10, ultimo.ProgresoFase);
        Assert.Equal(7, ultimo.UrlsDescubiertas);

        _reloj.Ahora += TimeSpan.FromSeconds(5);
        await r.ReportarAsync(FaseEscaneo.Spider, 10); // nada nuevo: no publica
        Assert.Equal(2, r.Publicados);
    }

    [Fact]
    public async Task Forzar_publica_sin_esperar_el_intervalo()
    {
        var r = Reportador();

        await r.ReportarAsync(FaseEscaneo.Normalizacion, 100);
        await r.ForzarAsync(FaseEscaneo.AnalisisIA, 0);

        Assert.Equal(2, r.Publicados);
        Assert.Equal("AnalisisIA", Progresos().Last().Fase);
        var guardado = await _db.Escaneos.AsNoTracking().SingleAsync(e => e.Id == _escaneo.Id);
        Assert.Equal(FaseEscaneo.AnalisisIA, guardado.FaseActual);
    }

    [Fact]
    public async Task El_evento_lleva_escaneo_activo_estado_y_fases_para_el_stepper()
    {
        await Reportador().ForzarAsync(FaseEscaneo.Spider, 50);

        var (tipo, propietario, datos) = Assert.Single(_eventos.Publicados);
        Assert.Equal(TiposEvento.ProgresoEscaneo, tipo);
        Assert.Equal(_propietario, propietario);
        Assert.Equal(_escaneo.Id, datos.GetType().GetProperty("escaneoId")!.GetValue(datos));
        Assert.Equal(_escaneo.ActivoId, datos.GetType().GetProperty("activoId")!.GetValue(datos));
        Assert.Equal("EnCurso", datos.GetType().GetProperty("estado")!.GetValue(datos));
        var p = Progresos().Single();
        Assert.Equal("Spider", p.Fase);
        Assert.Equal(FasesEscaneo.Orden.Count, p.Fases.Count);
        Assert.Equal("omitida", p.Fases.Single(f => f.Clave == "InicioSesion").Estado);
        Assert.Equal("en_curso", p.Fases.Single(f => f.Clave == "Spider").Estado);
        Assert.Equal("completada", p.Fases.Single(f => f.Clave == "Preparacion").Estado);
    }

    [Fact]
    public async Task Si_falla_el_guardado_no_lanza_ni_publica()
    {
        var r = Reportador(new DbQueFalla(_db));

        await r.ForzarAsync(FaseEscaneo.Spider, 10);
        await r.ReportarAsync(FaseEscaneo.Spider, 20);

        Assert.Equal(0, r.Publicados);
        Assert.Empty(_eventos.Publicados);
    }

    [Fact]
    public async Task Un_reporte_invalido_se_ignora_sin_lanzar()
    {
        var r = Reportador();
        await r.ForzarAsync(FaseEscaneo.EscaneoActivo, 10);

        await r.ForzarAsync(FaseEscaneo.Spider, 0); // retroceso
        await r.ForzarAsync(FaseEscaneo.SpiderAjax, 0); // omitida

        Assert.Equal(1, r.Publicados);
        Assert.Equal(FaseEscaneo.EscaneoActivo, _escaneo.FaseActual);
    }

    [Fact]
    public async Task La_cancelacion_si_se_propaga()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Reportador().ForzarAsync(FaseEscaneo.Spider, 10, cts.Token));
    }

    /// <summary>Contexto cuyo SaveChanges falla (p. ej. Postgres caído) para probar que el progreso no tumba el escaneo.</summary>
    private sealed class DbQueFalla(DbPrueba db) : IEgidaDbContext
    {
        public DbSet<Usuario> Usuarios => db.Usuarios;
        public DbSet<Activo> Activos => db.Activos;
        public DbSet<Escaneo> Escaneos => db.Escaneos;
        public DbSet<Hallazgo> Hallazgos => db.Hallazgos;
        public DbSet<Alerta> Alertas => db.Alertas;
        public DbSet<RegistroAuditoria> RegistrosAuditoria => db.RegistrosAuditoria;
        public Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade Database => db.Database;

        public Task<int> SaveChangesAsync(CancellationToken ct = default) =>
            throw new DbUpdateException("conexión perdida");
    }
}
