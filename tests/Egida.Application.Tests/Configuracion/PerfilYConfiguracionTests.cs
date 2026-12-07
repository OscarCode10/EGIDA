using System.Text.Json;
using Egida.Application.Comun;
using Egida.Application.Configuracion;
using Egida.Application.Escaneos;
using Egida.Domain.Auditoria;
using Egida.Domain.Usuarios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Egida.Application.Tests.Configuracion;

/// <summary>T165: mi perfil (nombre, preferencia, contraseña) y configuración de escaneo sin secretos.</summary>
public class PerfilYConfiguracionTests
{
    private const string Actual = "Clave-Actual-2026";
    private const string Nueva = "Clave-Nueva-2026";
    private readonly DbPrueba _db = DbPrueba.Nueva();

    private ServicioPerfil Perfil(Usuario u) => new(_db, new UsuarioPrueba(u.Id, u.Rol), new HasherFalso(), new RelojFijo());

    [Fact]
    public async Task Actualiza_nombre_y_preferencia_auditando_cada_cambio()
    {
        var u = Semilla.CrearUsuario(_db);

        var dto = await Perfil(u).ActualizarAsync(new DatosPerfil(" Nuevo Nombre ", false));
        await Perfil(u).ActualizarAsync(new DatosPerfil("Nuevo Nombre", null)); // sin cambios: no audita

        Assert.Equal("Nuevo Nombre", dto.Nombre);
        Assert.False(dto.RecibirAlertasCorreo);
        Assert.False((await _db.Usuarios.SingleAsync(x => x.Id == u.Id)).RecibirAlertasCorreo);
        Assert.Equal(1, await _db.RegistrosAuditoria.CountAsync(r => r.Accion == AccionesAuditoria.PerfilActualizado));
        Assert.Equal(1, await _db.RegistrosAuditoria.CountAsync(r => r.Accion == AccionesAuditoria.PreferenciasActualizadas));
        await Assert.ThrowsAsync<ErrorAplicacion>(() => Perfil(u).ActualizarAsync(new DatosPerfil(" ", true)));
    }

    [Fact]
    public async Task Cambio_de_contrasena_exige_la_actual_y_la_politica()
    {
        var u = Semilla.CrearUsuario(_db, contrasena: Actual);
        var s = Perfil(u);

        var incorrecta = await Assert.ThrowsAsync<ErrorAplicacion>(() => s.CambiarContrasenaAsync(new DatosCambioContrasena("otra", Nueva)));
        var debil = await Assert.ThrowsAsync<ErrorAplicacion>(() => s.CambiarContrasenaAsync(new DatosCambioContrasena(Actual, "debil")));
        var igual = await Assert.ThrowsAsync<ErrorAplicacion>(() => s.CambiarContrasenaAsync(new DatosCambioContrasena(Actual, Actual)));
        await s.CambiarContrasenaAsync(new DatosCambioContrasena(Actual, Nueva));

        Assert.Equal("contrasena_actual_incorrecta", incorrecta.Codigo);
        Assert.True(incorrecta.Errores!.ContainsKey("contrasenaActual"));
        Assert.True(debil.Errores!.ContainsKey("contrasenaNueva"));
        Assert.Equal(TipoError.Validacion, igual.Tipo);
        Assert.Equal("h:" + Nueva, (await _db.Usuarios.SingleAsync(x => x.Id == u.Id)).HashContrasena);
        Assert.Equal(1, await _db.RegistrosAuditoria.CountAsync(r =>
            r.Accion == AccionesAuditoria.ContrasenaCambiada && r.Resultado == ResultadosAuditoria.Fallo));
        Assert.Equal(1, await _db.RegistrosAuditoria.CountAsync(r =>
            r.Accion == AccionesAuditoria.ContrasenaCambiada && r.Resultado == ResultadosAuditoria.Exito));
    }

    private static OpcionesEscaneo OpcionesConSecretos() => new()
    {
        Objetivos =
        [
            new ObjetivoPermitido
            {
                Url = "http://juice-shop:3000", Nombre = "Juice Shop", UrlsSemilla = ["/a", "/b"], UsarSpiderAjax = true,
                Autenticacion = new AutenticacionObjetivo
                {
                    UrlLogin = "/rest/user/login", RutaToken = "authentication.token",
                    Usuario = "usuario-secreto-x", Contrasena = "contrasena-secreta-x",
                },
            },
            new ObjetivoPermitido { Url = "http://otro:8080", Nombre = "Otro" },
        ],
    };

    [Fact]
    public void Configuracion_de_escaneo_no_expone_credenciales()
    {
        var admin = new UsuarioPrueba(Guid.NewGuid(), Rol.Administrador);

        var dto = new ServicioConfiguracion(admin, Options.Create(OpcionesConSecretos())).ObtenerEscaneo();
        var json = JsonSerializer.Serialize(dto);

        Assert.DoesNotContain("secreto", json);
        Assert.DoesNotContain("secreta", json);
        Assert.DoesNotContain("{usuario}", json);
        Assert.False(dto.CompletoHabilitado);
        Assert.Equal(2, dto.Perfiles.Count);
        var juice = dto.Objetivos[0];
        Assert.True(juice.Autenticado);
        Assert.Equal("TokenBearer", juice.TipoAutenticacion);
        Assert.True(juice.UsarSpiderAjax);
        Assert.Equal(2, juice.UrlsSemilla);
        Assert.False(dto.Objetivos[1].Autenticado);
    }

    [Fact]
    public void Configuracion_de_escaneo_solo_para_administrador()
    {
        var ex = Assert.Throws<ErrorAplicacion>(() => new ServicioConfiguracion(new UsuarioPrueba(Guid.NewGuid(), Rol.Cliente),
            Options.Create(OpcionesConSecretos())).ObtenerEscaneo());

        Assert.Equal(TipoError.Prohibido, ex.Tipo);
    }
}
