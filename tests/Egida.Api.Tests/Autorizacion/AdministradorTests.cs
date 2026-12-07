using System.Net;
using System.Net.Http.Json;
using Egida.Api.Tests.Infraestructura;
using Egida.Application.Comun;
using Egida.Domain.Auditoria;
using Egida.Domain.Usuarios;

namespace Egida.Api.Tests.Autorizacion;

/// <summary>T135: el Administrador ve todo, puede escanear activos de clientes y no registra activos.</summary>
[Collection(ColeccionApi.Nombre)]
public class AdministradorTests(FabricaApiEgida api)
{
    [Fact]
    public async Task Lista_activos_y_escaneos_de_todos_con_propietario()
    {
        var a = await api.CrearUsuarioAsync();
        var b = await api.CrearUsuarioAsync();
        var activoA = await api.CrearActivoAsync(a.Id);
        var activoB = await api.CrearActivoAsync(b.Id);
        var escaneoB = await api.CrearEscaneoTerminadoAsync(activoB.Id, b.Id);
        var http = api.ClienteCon(await api.CrearUsuarioAsync(Rol.Administrador));

        var activos = await http.GetFromJsonAsync<List<ActivoDto>>("/api/activos");
        var escaneos = await http.GetFromJsonAsync<List<EscaneoDto>>($"/api/escaneos?activoId={activoB.Id}");

        Assert.Equal(a.Id, activos!.Single(x => x.Id == activoA.Id).Propietario.Id);
        Assert.Equal(b.Id, activos!.Single(x => x.Id == activoB.Id).Propietario.Id);
        var e = Assert.Single(escaneos!);
        Assert.Equal(escaneoB.Id, e.Id);
        Assert.Equal(b.Id, e.Activo.Propietario.Id);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"/api/escaneos/{escaneoB.Id}/hallazgos")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"/api/activos/{activoA.Id}")).StatusCode);
    }

    [Fact]
    public async Task Escanea_activo_de_cliente_202_y_audita_escaneo_solicitado_por_admin()
    {
        var cliente = await api.CrearUsuarioAsync();
        var admin = await api.CrearUsuarioAsync(Rol.Administrador);
        var activo = await api.CrearActivoAsync(cliente.Id);

        var r = await api.ClienteCon(admin).PostAsync($"/api/activos/{activo.Id}/escaneos", null);

        Assert.Equal(HttpStatusCode.Accepted, r.StatusCode);
        var dto = await r.Content.ReadFromJsonAsync<EscaneoSolicitadoDto>();
        Assert.Equal("Administrador", dto!.SolicitadoPor.Rol);
        Assert.Equal(admin.Id, dto.SolicitadoPor.Id);
        Assert.True(await api.EnBdAsync(db => Task.FromResult(db.RegistrosAuditoria.Any(x =>
            x.UsuarioId == admin.Id && x.Accion == AccionesAuditoria.EscaneoSolicitadoPorAdmin &&
            x.Recurso == $"escaneos/{dto.Id}"))));
    }

    [Fact]
    public async Task No_registra_activos_403()
    {
        var r = await api.ClienteCon(await api.CrearUsuarioAsync(Rol.Administrador))
            .PostAsJsonAsync("/api/activos", new { nombre = "X", url = FabricaApiEgida.ObjetivoPermitido });

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }
}
