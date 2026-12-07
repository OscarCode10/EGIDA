using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Egida.Api.Tests.Infraestructura;
using Egida.Application.Comun;
using Egida.Domain.Alertas;
using Egida.Domain.Auditoria;
using Egida.Domain.Escaneos;
using Egida.Domain.Usuarios;

namespace Egida.Api.Tests.Configuracion;

/// <summary>T166: /api/perfil, /api/perfil/contrasena, /api/configuracion/escaneo y estado de alerta Omitido.</summary>
[Collection(ColeccionApi.Nombre)]
public class ConfiguracionTests(FabricaApiEgida api)
{
    private const string Actual = "Clave-Actual-2026";

    [Fact]
    public async Task Perfil_propio_se_lee_y_actualiza()
    {
        var u = await api.CrearUsuarioAsync();
        var http = api.ClienteCon(u);

        var antes = await http.GetFromJsonAsync<PerfilUsuarioDto>("/api/perfil");
        var r = await http.PutAsJsonAsync("/api/perfil", new { nombre = "Nombre Editado", recibirAlertasCorreo = false });
        var despues = await http.GetFromJsonAsync<PerfilUsuarioDto>("/api/perfil");
        var invalido = await http.PutAsJsonAsync("/api/perfil", new { nombre = "" });

        Assert.Equal(u.Id, antes!.Id);
        Assert.True(antes.RecibirAlertasCorreo);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("Nombre Editado", despues!.Nombre);
        Assert.False(despues.RecibirAlertasCorreo);
        Assert.Equal(HttpStatusCode.BadRequest, invalido.StatusCode);
        Assert.True(await api.EnBdAsync(db => Task.FromResult(db.RegistrosAuditoria.Any(a =>
            a.UsuarioId == u.Id && a.Accion == AccionesAuditoria.PreferenciasActualizadas))));
    }

    [Fact]
    public async Task Cambio_de_contrasena_propia()
    {
        var u = await api.CrearUsuarioAsync(Rol.Cliente, Actual);
        var http = api.ClienteCon(u);

        var incorrecta = await http.PutAsJsonAsync("/api/perfil/contrasena",
            new { contrasenaActual = "no-es", contrasenaNueva = "Clave-Nueva-2026" });
        var ok = await http.PutAsJsonAsync("/api/perfil/contrasena",
            new { contrasenaActual = Actual, contrasenaNueva = "Clave-Nueva-2026" });
        var login = await api.ClienteAnonimo().PostAsJsonAsync("/api/auth/login",
            new { correo = u.Correo, contrasena = "Clave-Nueva-2026" });

        Assert.Equal(HttpStatusCode.BadRequest, incorrecta.StatusCode);
        Assert.Equal("contrasena_actual_incorrecta", await FabricaApiEgida.CodigoAsync(incorrecta));
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task Configuracion_de_escaneo_solo_admin_y_sin_credenciales()
    {
        var cliente = api.ClienteCon(await api.CrearUsuarioAsync());
        var admin = api.ClienteCon(await api.CrearUsuarioAsync(Rol.Administrador));

        var prohibido = await cliente.GetAsync("/api/configuracion/escaneo");
        var r = await admin.GetAsync("/api/configuracion/escaneo");
        var texto = await r.Content.ReadAsStringAsync();
        var dto = JsonSerializer.Deserialize<ConfiguracionEscaneoDto>(texto, JsonSerializerOptions.Web);

        Assert.Equal(HttpStatusCode.Forbidden, prohibido.StatusCode);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.DoesNotContain(FabricaApiEgida.UsuarioObjetivoFicticio, texto);
        Assert.DoesNotContain(FabricaApiEgida.ContrasenaObjetivoFicticia, texto);
        Assert.DoesNotContain("authentication.token", texto);
        var objetivo = Assert.Single(dto!.Objetivos);
        Assert.Equal(FabricaApiEgida.ObjetivoPermitido, objetivo.Url);
        Assert.True(objetivo.Autenticado);
        Assert.Contains(dto.Perfiles, p => p.Perfil == "Rapido" && p.Disponible);
    }

    [Fact]
    public async Task Alerta_omitida_se_ve_en_el_listado_con_su_estado()
    {
        var u = await api.CrearUsuarioAsync();
        var e = await api.CrearEscaneoTerminadoAsync((await api.CrearActivoAsync(u.Id)).Id, u.Id, (Severidad.Alta, null, "SQLi"));
        await api.EnBdAsync(async db =>
        {
            var a = new Alerta(e.Id, u.Id, u.Correo, 1, 0, "r", DateTimeOffset.UtcNow);
            a.OmitirEnvio();
            db.Alertas.Add(a);
            await db.SaveChangesAsync();
        });

        var alertas = await api.ClienteCon(u).GetFromJsonAsync<List<AlertaDto>>("/api/alertas");

        Assert.Equal("Omitido", Assert.Single(alertas!).EstadoEnvio);
    }
}
