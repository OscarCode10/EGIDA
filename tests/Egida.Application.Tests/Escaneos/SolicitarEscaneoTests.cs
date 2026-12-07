using Egida.Application.Abstracciones;
using Egida.Application.Activos;
using Egida.Application.Comun;
using Egida.Application.Escaneos;
using Egida.Domain.Auditoria;
using Egida.Domain.Escaneos;
using Egida.Domain.Usuarios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Egida.Application.Tests.Escaneos;

/// <summary>T048: casos de uso RegistrarActivo y SolicitarEscaneo.</summary>
public class SolicitarEscaneoTests
{
    private readonly DbPrueba _db = DbPrueba.Nueva();
    private readonly RelojFijo _reloj = new();
    private readonly ListaBlancaFija _lista = new();
    private readonly EventosEnMemoria _eventos = new();
    private readonly OpcionesEscaneo _opciones = new();

    private ServicioActivos Activos(IUsuarioActual u) => new(_db, u, _lista, _reloj);

    private ServicioEscaneos Escaneos(IUsuarioActual u) => new(_db, u, Activos(u), _lista, _eventos, _reloj,
        Options.Create(_opciones));

    private (Usuario Usuario, UsuarioPrueba Actual) Cliente()
    {
        var u = Semilla.CrearUsuario(_db);
        return (u, new UsuarioPrueba(u.Id, Rol.Cliente));
    }

    [Fact]
    public async Task Registrar_activo_valido_normaliza_url_y_audita()
    {
        var (u, actual) = Cliente();

        var dto = await Activos(actual).RegistrarAsync("  Mi Juice Shop ", "HTTP://Juice-Shop:3000/");

        Assert.Equal("Mi Juice Shop", dto.Nombre);
        Assert.Equal("http://juice-shop:3000", dto.Url);
        Assert.Equal(u.Id, dto.Propietario.Id);
        Assert.Null(dto.UltimoEscaneo);
        var auditoria = Assert.Single(await _db.RegistrosAuditoria.ToListAsync());
        Assert.Equal(AccionesAuditoria.ActivoRegistrado, auditoria.Accion);
        Assert.Equal($"activos/{dto.Id}", auditoria.Recurso);
    }

    [Theory]
    [InlineData("https://ejemplo.com")]
    [InlineData("https://juice-shop:3000")]
    [InlineData("http://juice-shop:3001")]
    public async Task Registrar_objetivo_fuera_de_la_lista_blanca_es_objetivo_no_autorizado(string url)
    {
        var (_, actual) = Cliente();

        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() => Activos(actual).RegistrarAsync("X", url));

        Assert.Equal(TipoError.Validacion, ex.Tipo);
        Assert.Equal("objetivo_no_autorizado", ex.Codigo);
        Assert.Empty(await _db.Activos.ToListAsync());
    }

    [Fact]
    public async Task Registrar_la_misma_url_dos_veces_es_activo_duplicado()
    {
        var (_, actual) = Cliente();
        await Activos(actual).RegistrarAsync("A", "http://juice-shop:3000");

        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() => Activos(actual).RegistrarAsync("B", "http://juice-shop:3000/"));

        Assert.Equal(TipoError.Conflicto, ex.Tipo);
        Assert.Equal("activo_duplicado", ex.Codigo);
    }

    [Fact]
    public async Task Otro_cliente_puede_registrar_la_misma_url()
    {
        var (_, a) = Cliente();
        var (_, b) = Cliente();
        await Activos(a).RegistrarAsync("A", "http://juice-shop:3000");

        await Activos(b).RegistrarAsync("B", "http://juice-shop:3000");

        Assert.Equal(2, await _db.Activos.CountAsync());
    }

    [Theory]
    [InlineData("", "http://juice-shop:3000", "nombre")]
    [InlineData("X", "ftp://juice-shop:3000", "url")]
    [InlineData("X", "juice-shop", "url")]
    public async Task Registrar_con_datos_invalidos_es_validacion(string nombre, string url, string campo)
    {
        var (_, actual) = Cliente();

        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() => Activos(actual).RegistrarAsync(nombre, url));

        Assert.Equal("validacion", ex.Codigo);
        Assert.True(ex.Errores!.ContainsKey(campo));
    }

    [Fact]
    public async Task Administrador_no_registra_activos()
    {
        var admin = Semilla.CrearUsuario(_db, Rol.Administrador);

        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() =>
            Activos(new UsuarioPrueba(admin.Id, Rol.Administrador)).RegistrarAsync("X", "http://juice-shop:3000"));

        Assert.Equal(TipoError.Prohibido, ex.Tipo);
    }

    [Fact]
    public async Task Solicitar_deja_pendiente_audita_y_publica_evento()
    {
        var (u, actual) = Cliente();
        var activo = Semilla.CrearActivo(_db, u.Id);

        var dto = await Escaneos(actual).SolicitarAsync(activo.Id);

        Assert.Equal("Pendiente", dto.Estado);
        Assert.Equal(activo.Id, dto.ActivoId);
        Assert.Equal("Cliente", dto.SolicitadoPor.Rol);
        Assert.Equal("Rapido", dto.Perfil);
        var escaneo = await _db.Escaneos.SingleAsync();
        Assert.Equal(EstadoEscaneo.Pendiente, escaneo.Estado);
        Assert.Equal(PerfilEscaneo.Rapido, escaneo.Perfil);
        var auditoria = Assert.Single(await _db.RegistrosAuditoria.ToListAsync());
        Assert.Equal(AccionesAuditoria.EscaneoSolicitado, auditoria.Accion);
        var evento = Assert.Single(_eventos.Publicados);
        Assert.Equal(TiposEvento.EscaneoActualizado, evento.Tipo);
        Assert.Equal(u.Id, evento.Propietario);
    }

    [Fact]
    public async Task Solicitar_completo_no_habilitado_es_perfil_no_disponible()
    {
        var (u, actual) = Cliente();
        var activo = Semilla.CrearActivo(_db, u.Id);

        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() => Escaneos(actual).SolicitarAsync(activo.Id, "Completo"));

        Assert.Equal(TipoError.Validacion, ex.Tipo);
        Assert.Equal("perfil_no_disponible", ex.Codigo);
        Assert.Empty(await _db.Escaneos.ToListAsync());
        Assert.Empty(_eventos.Publicados);
    }

    [Theory]
    [InlineData("Completo")]
    [InlineData("completo")]
    public async Task Solicitar_completo_habilitado_queda_pendiente_con_perfil_completo(string perfil)
    {
        var (u, actual) = Cliente();
        var activo = Semilla.CrearActivo(_db, u.Id);
        _opciones.Perfiles.Completo.Habilitado = true;

        var dto = await Escaneos(actual).SolicitarAsync(activo.Id, perfil);

        Assert.Equal("Completo", dto.Perfil);
        Assert.Equal("Pendiente", dto.Estado);
        var escaneo = await _db.Escaneos.SingleAsync();
        Assert.Equal(PerfilEscaneo.Completo, escaneo.Perfil);
        Assert.Equal(EstadoEscaneo.Pendiente, escaneo.Estado);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("Profundo")]
    public async Task Solicitar_con_perfil_desconocido_es_validacion(string perfil)
    {
        var (u, actual) = Cliente();
        var activo = Semilla.CrearActivo(_db, u.Id);

        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() => Escaneos(actual).SolicitarAsync(activo.Id, perfil));

        Assert.Equal("validacion", ex.Codigo);
        Assert.True(ex.Errores!.ContainsKey("perfil"));
    }

    [Fact]
    public void Perfiles_indica_disponibilidad_segun_configuracion()
    {
        var (_, actual) = Cliente();
        Assert.Equal([("Rapido", true), ("Completo", false)],
            Escaneos(actual).Perfiles().Select(p => (p.Perfil, p.Disponible)));

        _opciones.Perfiles.Completo.Habilitado = true;
        Assert.All(Escaneos(actual).Perfiles(), p => Assert.True(p.Disponible));
    }

    [Theory]
    [InlineData(EstadoEscaneo.Pendiente)]
    [InlineData(EstadoEscaneo.EnCurso)]
    public async Task Solicitar_con_otro_escaneo_activo_es_escaneo_en_curso(EstadoEscaneo estado)
    {
        var (u, actual) = Cliente();
        var activo = Semilla.CrearActivo(_db, u.Id);
        Semilla.CrearEscaneo(_db, activo.Id, u.Id, estado);

        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() => Escaneos(actual).SolicitarAsync(activo.Id));

        Assert.Equal(TipoError.Conflicto, ex.Tipo);
        Assert.Equal("escaneo_en_curso", ex.Codigo);
        Assert.Single(await _db.Escaneos.ToListAsync());
    }

    [Fact]
    public async Task Solicitar_tras_un_escaneo_terminado_se_permite()
    {
        var (u, actual) = Cliente();
        var activo = Semilla.CrearActivo(_db, u.Id);
        Semilla.CrearEscaneo(_db, activo.Id, u.Id, EstadoEscaneo.Terminado);

        await Escaneos(actual).SolicitarAsync(activo.Id);

        Assert.Equal(2, await _db.Escaneos.CountAsync());
    }

    [Fact]
    public async Task Solicitar_si_el_objetivo_salio_de_la_lista_blanca_es_objetivo_no_autorizado()
    {
        var (u, actual) = Cliente();
        var activo = Semilla.CrearActivo(_db, u.Id);
        _lista.Lista.Clear();

        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() => Escaneos(actual).SolicitarAsync(activo.Id));

        Assert.Equal("objetivo_no_autorizado", ex.Codigo);
        Assert.Empty(await _db.Escaneos.ToListAsync());
    }

    [Fact]
    public async Task Solicitar_sobre_activo_ajeno_es_no_encontrado_y_audita_acceso_denegado()
    {
        var (dueno, _) = Cliente();
        var (_, otro) = Cliente();
        var activo = Semilla.CrearActivo(_db, dueno.Id);

        var ex = await Assert.ThrowsAsync<ErrorAplicacion>(() => Escaneos(otro).SolicitarAsync(activo.Id));

        Assert.Equal(TipoError.NoEncontrado, ex.Tipo);
        var auditoria = Assert.Single(await _db.RegistrosAuditoria.ToListAsync());
        Assert.Equal(AccionesAuditoria.AccesoDenegado, auditoria.Accion);
        Assert.Equal(otro.Id, auditoria.UsuarioId);
        Assert.Empty(await _db.Escaneos.ToListAsync());
    }

    [Fact]
    public async Task Administrador_solicita_sobre_activo_de_cliente_y_se_audita_como_admin()
    {
        var (u, _) = Cliente();
        var admin = Semilla.CrearUsuario(_db, Rol.Administrador);
        var activo = Semilla.CrearActivo(_db, u.Id);

        var dto = await Escaneos(new UsuarioPrueba(admin.Id, Rol.Administrador)).SolicitarAsync(activo.Id);

        Assert.Equal("Administrador", dto.SolicitadoPor.Rol);
        var auditoria = Assert.Single(await _db.RegistrosAuditoria.ToListAsync());
        Assert.Equal(AccionesAuditoria.EscaneoSolicitadoPorAdmin, auditoria.Accion);
        Assert.Equal(u.Id, Assert.Single(_eventos.Publicados).Propietario);
    }
}
