using Egida.Application.Auditoria;
using Egida.Application.Comun;
using Egida.Domain.Auditoria;
using Egida.Domain.Usuarios;

namespace Egida.Application.Tests.Auditoria;

/// <summary>T146: consulta de auditoría con alcance por rol, filtros y paginación.</summary>
public class ConsultarAuditoriaTests
{
    private readonly DbPrueba _db = DbPrueba.Nueva();

    private void Registrar(Guid? usuarioId, string accion, string resultado, int minutos, string? correo = null)
    {
        _db.RegistrosAuditoria.Add(new RegistroAuditoria(Semilla.T0.AddMinutes(minutos), usuarioId, accion, resultado,
            recurso: "auth/login", correoIntentado: correo, ipOrigen: "10.0.0.1"));
        _db.SaveChanges();
    }

    private ServicioAuditoria Servicio(Usuario u) => new(_db, new UsuarioPrueba(u.Id, u.Rol));

    [Fact]
    public async Task Cliente_solo_ve_sus_registros_y_admin_ve_todos_en_orden_desc()
    {
        var a = Semilla.CrearUsuario(_db);
        var b = Semilla.CrearUsuario(_db);
        var admin = Semilla.CrearUsuario(_db, Rol.Administrador);
        Registrar(a.Id, AccionesAuditoria.LoginExitoso, ResultadosAuditoria.Exito, 1);
        Registrar(b.Id, AccionesAuditoria.LoginExitoso, ResultadosAuditoria.Exito, 2);
        Registrar(a.Id, AccionesAuditoria.ActivoRegistrado, ResultadosAuditoria.Exito, 3);
        Registrar(null, AccionesAuditoria.LoginFallido, ResultadosAuditoria.Fallo, 4, "nadie@egida.test");

        var deA = await Servicio(a).ListarAsync(new FiltroAuditoria());
        var todos = await Servicio(admin).ListarAsync(new FiltroAuditoria());

        Assert.Equal(2, deA.Total);
        Assert.All(deA.Elementos, r => Assert.Equal(a.Id, r.Usuario!.Id));
        Assert.Equal(4, todos.Total);
        Assert.Equal(todos.Elementos.OrderByDescending(r => r.Fecha).Select(r => r.Id), todos.Elementos.Select(r => r.Id));
        var sinUsuario = Assert.Single(todos.Elementos, r => r.Usuario is null);
        Assert.Equal("nadie@egida.test", sinUsuario.CorreoIntentado);
    }

    [Fact]
    public async Task Filtra_por_fechas_accion_resultado_y_correo()
    {
        var a = Semilla.CrearUsuario(_db);
        var admin = Semilla.CrearUsuario(_db, Rol.Administrador);
        Registrar(a.Id, AccionesAuditoria.LoginExitoso, ResultadosAuditoria.Exito, 1);
        Registrar(a.Id, AccionesAuditoria.LoginFallido, ResultadosAuditoria.Fallo, 10);
        Registrar(admin.Id, AccionesAuditoria.LoginFallido, ResultadosAuditoria.Fallo, 20);
        var s = Servicio(admin);

        var porFecha = await s.ListarAsync(new FiltroAuditoria(Semilla.T0.AddMinutes(5), Semilla.T0.AddMinutes(15)));
        var porAccion = await s.ListarAsync(new FiltroAuditoria(Accion: "loginfallido"));
        var porResultado = await s.ListarAsync(new FiltroAuditoria(Resultado: ResultadosAuditoria.Exito));
        var porCorreo = await s.ListarAsync(new FiltroAuditoria(Correo: a.Correo[..10].ToUpperInvariant()));

        Assert.Equal(10, Assert.Single(porFecha.Elementos).Fecha.Subtract(Semilla.T0).TotalMinutes);
        Assert.Equal(2, porAccion.Total);
        Assert.All(porAccion.Elementos, r => Assert.Equal(AccionesAuditoria.LoginFallido, r.Accion));
        Assert.Equal(1, porResultado.Total);
        Assert.Equal(2, porCorreo.Total);
    }

    [Fact]
    public async Task Pagina_con_tamano_maximo_100()
    {
        var admin = Semilla.CrearUsuario(_db, Rol.Administrador);
        for (var i = 0; i < 105; i++) Registrar(admin.Id, AccionesAuditoria.LoginExitoso, ResultadosAuditoria.Exito, i);
        var s = Servicio(admin);

        var grande = await s.ListarAsync(new FiltroAuditoria(Tamano: 500));
        var segunda = await s.ListarAsync(new FiltroAuditoria(Pagina: 2, Tamano: 100));
        var porDefecto = await s.ListarAsync(new FiltroAuditoria(Pagina: 0));

        Assert.Equal(ServicioAuditoria.TamanoMaximo, grande.Elementos.Count);
        Assert.Equal(105, grande.Total);
        Assert.Equal(5, segunda.Elementos.Count);
        Assert.Equal(1, porDefecto.Pagina);
        Assert.Equal(ServicioAuditoria.TamanoPorDefecto, porDefecto.Elementos.Count);
    }

    [Theory]
    [InlineData("Inventada", null, "accion")]
    [InlineData(null, "Quizas", "resultado")]
    public async Task Filtros_invalidos_dan_validacion(string? accion, string? resultado, string campo)
    {
        var admin = Semilla.CrearUsuario(_db, Rol.Administrador);

        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() =>
            Servicio(admin).ListarAsync(new FiltroAuditoria(Accion: accion, Resultado: resultado)));

        Assert.Equal(TipoError.Validacion, ex.Tipo);
        Assert.True(ex.Errores!.ContainsKey(campo));
    }

    [Fact]
    public async Task Desde_posterior_a_hasta_es_invalido()
    {
        var admin = Semilla.CrearUsuario(_db, Rol.Administrador);

        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() =>
            Servicio(admin).ListarAsync(new FiltroAuditoria(Semilla.T0, Semilla.T0.AddDays(-1))));

        Assert.Equal(TipoError.Validacion, ex.Tipo);
    }
}
