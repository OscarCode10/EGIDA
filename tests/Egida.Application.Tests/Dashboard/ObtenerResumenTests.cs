using Egida.Application.Alertas;
using Egida.Application.Dashboard;
using Egida.Domain.Escaneos;
using Egida.Domain.Usuarios;

namespace Egida.Application.Tests.Dashboard;

/// <summary>T129: ObtenerResumen con alcance Cliente vs Administrador (FR-031).</summary>
public class ObtenerResumenTests
{
    private readonly DbPrueba _db = DbPrueba.Nueva();
    private readonly RelojFijo _reloj = new();

    /// <summary>Crea un activo con <paramref name="escaneos"/> escaneos terminados, cada uno con una Alta y una Media y su alerta.</summary>
    private void ActivoConEscaneos(Usuario dueno, string url, int escaneos)
    {
        var activo = Semilla.CrearActivo(_db, dueno.Id, url);
        for (var i = 0; i < escaneos; i++)
        {
            var e = Semilla.CrearEscaneo(_db, activo.Id, dueno.Id, EstadoEscaneo.Terminado, Semilla.T0.AddMinutes(i));
            var hallazgos = Semilla.Hallazgos(e.Id, Severidad.Alta, Severidad.Media);
            _db.Hallazgos.AddRange(hallazgos);
            _reloj.Ahora = Semilla.T0.AddMinutes(i);
            new GeneradorAlertas(_db, _reloj).CrearSiCorrespondeAsync(e, activo, hallazgos, CancellationToken.None)
                .GetAwaiter().GetResult();
            _db.SaveChanges();
        }
    }

    [Fact]
    public async Task Cliente_solo_ve_lo_suyo()
    {
        var a = Semilla.CrearUsuario(_db);
        var b = Semilla.CrearUsuario(_db);
        ActivoConEscaneos(a, "http://juice-shop:3000", 2);
        ActivoConEscaneos(b, "http://juice-shop:3000", 3);

        var r = await new ServicioDashboard(_db, new UsuarioPrueba(a.Id, Rol.Cliente)).ObtenerAsync();

        Assert.Equal(1, r.TotalActivos);
        Assert.Equal(2, r.EscaneosRecientes.Count);
        Assert.All(r.EscaneosRecientes, e => Assert.Equal(a.Id, e.Activo.Propietario.Id));
        Assert.Equal(2, r.HallazgosPorSeveridad.Alta);
        Assert.Equal(2, r.HallazgosPorSeveridad.Media);
        Assert.Equal(0, r.HallazgosPorSeveridad.Baja);
        Assert.Equal(2, r.AlertasRecientes.Count);
        Assert.All(r.AlertasRecientes, al => Assert.Equal(a.Id, al.Destinatario.Id));
    }

    [Fact]
    public async Task Administrador_ve_todo_con_maximo_5_recientes_ordenados_desc()
    {
        var a = Semilla.CrearUsuario(_db);
        var b = Semilla.CrearUsuario(_db);
        var admin = Semilla.CrearUsuario(_db, Rol.Administrador);
        ActivoConEscaneos(a, "http://juice-shop:3000", 3);
        ActivoConEscaneos(b, "http://juice-shop:3000/otra", 4);

        var r = await new ServicioDashboard(_db, new UsuarioPrueba(admin.Id, Rol.Administrador)).ObtenerAsync();

        Assert.Equal(2, r.TotalActivos);
        Assert.Equal(ServicioDashboard.Recientes, r.EscaneosRecientes.Count);
        Assert.Equal(r.EscaneosRecientes.OrderByDescending(e => e.SolicitadoEn).Select(e => e.Id),
            r.EscaneosRecientes.Select(e => e.Id));
        Assert.Equal(7, r.HallazgosPorSeveridad.Alta);
        Assert.Equal(7, r.HallazgosPorSeveridad.Media);
        Assert.Equal(ServicioDashboard.Recientes, r.AlertasRecientes.Count);
        Assert.Equal(r.AlertasRecientes.OrderByDescending(al => al.CreadaEn).Select(al => al.Id),
            r.AlertasRecientes.Select(al => al.Id));
        Assert.Contains(r.EscaneosRecientes, e => e.Activo.Propietario.Id == a.Id);
        Assert.Contains(r.EscaneosRecientes, e => e.Activo.Propietario.Id == b.Id);
    }

    [Fact]
    public async Task Usuario_sin_datos_tiene_todo_en_cero()
    {
        var a = Semilla.CrearUsuario(_db);
        var otro = Semilla.CrearUsuario(_db);
        ActivoConEscaneos(otro, "http://juice-shop:3000", 1);

        var r = await new ServicioDashboard(_db, new UsuarioPrueba(a.Id, Rol.Cliente)).ObtenerAsync();

        Assert.Equal(0, r.TotalActivos);
        Assert.Empty(r.EscaneosRecientes);
        Assert.Empty(r.AlertasRecientes);
        Assert.Equal(new Comun.ConteoSeveridadDto(0, 0, 0, 0), r.HallazgosPorSeveridad);
    }
}
