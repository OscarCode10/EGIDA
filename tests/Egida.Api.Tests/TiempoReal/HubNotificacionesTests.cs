using System.Collections.Concurrent;
using System.Text.Json;
using Egida.Api.Tests.Infraestructura;
using Egida.Application.Abstracciones;
using Egida.Domain.Usuarios;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Egida.Api.Tests.TiempoReal;

/// <summary>T131: hub de notificaciones. NOTIFY egida_eventos → SignalR al dueño y a los administradores.</summary>
[Collection(ColeccionApi.Nombre)]
public class HubNotificacionesTests(FabricaApiEgida api)
{
    private HubConnection Conexion(string? token) => new HubConnectionBuilder()
        .WithUrl(new Uri(api.Server.BaseAddress, "/hubs/notificaciones"), o =>
        {
            o.Transports = HttpTransportType.LongPolling;
            o.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
            if (token is not null) o.AccessTokenProvider = () => Task.FromResult<string?>(token);
        })
        .Build();

    private static ConcurrentBag<string> Escuchar(HubConnection c)
    {
        var recibidos = new ConcurrentBag<string>();
        c.On<JsonElement>("EscaneoActualizado", d => recibidos.Add(d.GetProperty("escaneoId").GetString()!));
        return recibidos;
    }

    [Fact]
    public async Task Conexion_sin_token_es_rechazada()
    {
        await using var c = Conexion(null);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => c.StartAsync());

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, ex.StatusCode);
    }

    [Fact]
    public async Task Notify_llega_al_dueno_y_al_admin_pero_no_a_otro_cliente()
    {
        var dueno = await api.CrearUsuarioAsync();
        var otro = await api.CrearUsuarioAsync();
        var admin = await api.CrearUsuarioAsync(Rol.Administrador);
        await using var cDueno = Conexion(api.Token(dueno));
        await using var cOtro = Conexion(api.Token(otro));
        await using var cAdmin = Conexion(api.Token(admin));
        var deDueno = Escuchar(cDueno);
        var deOtro = Escuchar(cOtro);
        var deAdmin = Escuchar(cAdmin);
        await Task.WhenAll(cDueno.StartAsync(), cOtro.StartAsync(), cAdmin.StartAsync());

        var escaneoId = Guid.NewGuid().ToString();
        var publicador = api.Services.GetRequiredService<IPublicadorEventos>();
        var limite = DateTime.UtcNow.AddSeconds(20);
        // Se reintenta el NOTIFY por si el LISTEN de ReenviadorEventos aún no está activo.
        while ((!deDueno.Contains(escaneoId) || !deAdmin.Contains(escaneoId)) && DateTime.UtcNow < limite)
        {
            await publicador.PublicarAsync(TiposEvento.EscaneoActualizado, dueno.Id,
                new { escaneoId, activoId = Guid.NewGuid(), estado = "EnCurso", motivoFallo = (string?)null, totalHallazgos = 0 });
            await Task.Delay(500);
        }
        await Task.Delay(1000);

        Assert.Contains(escaneoId, deDueno);
        Assert.Contains(escaneoId, deAdmin);
        Assert.Empty(deOtro);
    }
}
