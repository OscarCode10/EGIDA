using Egida.Application.Comun;
using Egida.Application.Metricas;
using Egida.Domain.Escaneos;
using Egida.Domain.Usuarios;

namespace Egida.Application.Tests.Metricas;

/// <summary>T150: métricas agregadas con alcance por rol, rango de fechas y estado vacío.</summary>
public class ObtenerMetricasTests
{
    private readonly DbPrueba _db = DbPrueba.Nueva();

    private Escaneo EscaneoCon(Usuario dueno, string url, DateTimeOffset solicitado, PerfilEscaneo perfil,
        params Severidad[] severidades)
    {
        var activo = _db.Activos.FirstOrDefault(a => a.PropietarioId == dueno.Id && a.Url == url)
                     ?? Semilla.CrearActivo(_db, dueno.Id, url);
        var e = Semilla.CrearEscaneo(_db, activo.Id, dueno.Id, EstadoEscaneo.Terminado, solicitado, perfil);
        _db.Hallazgos.AddRange(Semilla.Hallazgos(e.Id, severidades));
        _db.SaveChanges();
        return e;
    }

    private Task<MetricasDto> Obtener(Usuario u, DateTimeOffset? desde = null, DateTimeOffset? hasta = null) =>
        new ServicioMetricas(_db, new UsuarioPrueba(u.Id, u.Rol)).ObtenerAsync(desde, hasta);

    [Fact]
    public async Task Cliente_solo_cuenta_lo_suyo_y_admin_todo()
    {
        var a = Semilla.CrearUsuario(_db);
        var b = Semilla.CrearUsuario(_db);
        var admin = Semilla.CrearUsuario(_db, Rol.Administrador);
        EscaneoCon(a, "http://juice-shop:3000", Semilla.T0, PerfilEscaneo.Rapido, Severidad.Alta, Severidad.Media);
        EscaneoCon(b, "http://juice-shop:3000", Semilla.T0, PerfilEscaneo.Completo, Severidad.Alta, Severidad.Alta, Severidad.Baja);

        var deA = await Obtener(a);
        var todo = await Obtener(admin);

        Assert.Equal(new ConteoSeveridadDto(1, 1, 0, 0), deA.PorSeveridad);
        Assert.Equal(1, deA.Totales.Activos);
        Assert.Single(deA.Evolucion);
        Assert.Equal(new ConteoSeveridadDto(3, 1, 1, 0), todo.PorSeveridad);
        Assert.Equal(2, todo.Totales.EscaneosTerminados);
        Assert.Equal(5, todo.Totales.Hallazgos);
    }

    [Fact]
    public async Task Categorias_A01_a_A10_evolucion_duracion_e_IA()
    {
        var a = Semilla.CrearUsuario(_db);
        var e1 = EscaneoCon(a, "http://juice-shop:3000", Semilla.T0, PerfilEscaneo.Rapido, Severidad.Alta, Severidad.Media);
        EscaneoCon(a, "http://juice-shop:3000", Semilla.T0.AddMinutes(1), PerfilEscaneo.Rapido, Severidad.Baja);
        var h = _db.Hallazgos.Where(x => x.EscaneoId == e1.Id).ToList();
        h[0].RegistrarAnalisisIA(PrioridadIA.Alta, 0.8m, "posible FP", "rf", Semilla.T0);
        h[1].RegistrarAnalisisIA(PrioridadIA.Media, 0.1m, "real", "rf", Semilla.T0);
        _db.SaveChanges();

        var m = await Obtener(a);

        Assert.Equal(10, m.PorCategoria.Count);
        Assert.Equal(["A01", "A02", "A03", "A04", "A05", "A06", "A07", "A08", "A09", "A10"], m.PorCategoria.Select(c => c.Codigo));
        Assert.Equal(3, m.PorCategoria.Single(c => c.Codigo == "A05").Total);
        Assert.Equal("Injection", m.PorCategoria.Single(c => c.Codigo == "A05").Nombre);
        Assert.Equal(2, m.Evolucion.Count);
        Assert.Equal(1, m.Evolucion[0].Alta);
        Assert.Equal(1, m.Evolucion[1].Baja);
        var rapido = m.DuracionPorPerfil.Single(p => p.Perfil == "Rapido");
        Assert.Equal(2, rapido.Escaneos);
        Assert.Equal(300, rapido.PromedioSegundos);
        Assert.Null(m.DuracionPorPerfil.Single(p => p.Perfil == "Completo").PromedioSegundos);
        Assert.Equal(new PrioridadIAMetricaDto(1, 1, 0, 1), m.PrioridadIA);
        Assert.Equal(2, m.Totales.HallazgosAnalizados);
        Assert.Equal(1, m.Totales.PosiblesFalsosPositivos);
        Assert.Equal(50, m.Totales.PorcentajePosiblesFp);
    }

    [Fact]
    public async Task Rango_de_fechas_y_escaneos_no_terminados()
    {
        var a = Semilla.CrearUsuario(_db);
        EscaneoCon(a, "http://juice-shop:3000", Semilla.T0.AddDays(-10), PerfilEscaneo.Rapido, Severidad.Alta);
        EscaneoCon(a, "http://juice-shop:3000", Semilla.T0, PerfilEscaneo.Rapido, Severidad.Media);
        var activo = _db.Activos.First(x => x.PropietarioId == a.Id);
        Semilla.CrearEscaneo(_db, activo.Id, a.Id, EstadoEscaneo.Fallido, Semilla.T0);

        var m = await Obtener(a, Semilla.T0.AddDays(-1), Semilla.T0.AddDays(1));

        Assert.Equal(new ConteoSeveridadDto(0, 1, 0, 0), m.PorSeveridad);
        Assert.Equal(2, m.Totales.Escaneos);
        Assert.Equal(1, m.Totales.EscaneosFallidos);
        Assert.Single(m.Evolucion);
    }

    [Fact]
    public async Task Sin_datos_todo_en_cero_y_rango_invalido_da_validacion()
    {
        var a = Semilla.CrearUsuario(_db);

        var m = await Obtener(a);
        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() => Obtener(a, Semilla.T0, Semilla.T0.AddDays(-1)));

        Assert.Equal(ConteoSeveridadDto.Cero, m.PorSeveridad);
        Assert.All(m.PorCategoria, c => Assert.Equal(0, c.Total));
        Assert.Empty(m.Evolucion);
        Assert.Equal(0, m.Totales.PorcentajePosiblesFp);
        Assert.Equal(TipoError.Validacion, ex.Tipo);
    }
}
