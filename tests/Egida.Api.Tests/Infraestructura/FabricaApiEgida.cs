using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Egida.Application.Abstracciones;
using Egida.Domain.Activos;
using Egida.Domain.Clasificacion;
using Egida.Domain.Escaneos;
using Egida.Domain.Usuarios;
using Egida.Infrastructure.Persistencia;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Egida.Api.Tests.Infraestructura;

/// <summary>
/// API real (WebApplicationFactory) sobre un PostgreSQL 17 efímero (Testcontainers). Un único contenedor
/// para toda la colección <see cref="ColeccionApi"/>. Toda la configuración es ficticia y solo de pruebas.
/// El Worker no se aloja aquí; el único HostedService de la API (ReenviadorEventos, LISTEN) se conserva
/// porque lo necesitan las pruebas del hub.
/// </summary>
public sealed class FabricaApiEgida : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string ClaveJwt = "clave-ficticia-solo-para-pruebas-egida-0123456789";
    public const string ContrasenaSemilla = "Contrasena-Ficticia-De-Pruebas-1";
    public const string ObjetivoPermitido = "http://juice-shop:3000";
    public const string UsuarioObjetivoFicticio = "usuario-objetivo-ficticio";
    public const string ContrasenaObjetivoFicticia = "contrasena-objetivo-ficticia";
    /// <summary>IP de conexión simulada del proxy confiable (TestServer no tiene RemoteIpAddress).</summary>
    public const string IpProxyConfiable = "192.0.2.10";
    /// <summary>Cabecera solo de pruebas que fija la IP de conexión (origen) de la solicitud.</summary>
    public const string CabeceraOrigen = "X-Prueba-Origen";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private int _ultimaIp;

    public string CadenaConexion => _postgres.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        _ = Services; // arranca la API: migra y siembra los usuarios demo
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // UseSetting: Program.cs lee la configuración antes de Build (JWT y cadena de conexión).
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Egida", CadenaConexion);
        builder.UseSetting("Jwt:Clave", ClaveJwt);
        builder.UseSetting("Semilla:AdminContrasena", ContrasenaSemilla);
        builder.UseSetting("Semilla:ClienteContrasena", ContrasenaSemilla);
        builder.UseSetting("Semilla:AdminCorreo", SembradorUsuarios.CorreoAdmin);
        builder.UseSetting("Semilla:ClienteCorreo", SembradorUsuarios.CorreoCliente);
        builder.UseSetting("Egida:Escaneo:Objetivos:0:Url", ObjetivoPermitido);
        builder.UseSetting("Egida:Escaneo:Objetivos:0:Nombre", "Juice Shop");
        // Credenciales ficticias: las pruebas de configuración verifican que la API nunca las expone.
        builder.UseSetting("Egida:Escaneo:Objetivos:0:Autenticacion:UrlLogin", "/rest/user/login");
        builder.UseSetting("Egida:Escaneo:Objetivos:0:Autenticacion:RutaToken", "authentication.token");
        builder.UseSetting("Egida:Escaneo:Objetivos:0:Autenticacion:Usuario", UsuarioObjetivoFicticio);
        builder.UseSetting("Egida:Escaneo:Objetivos:0:Autenticacion:Contrasena", ContrasenaObjetivoFicticia);
        builder.UseSetting("Egida:UrlPublica", "http://egida.pruebas");
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
        builder.UseSetting("Egida:ProxiesConfiables:0", IpProxyConfiable + "/32");
        builder.ConfigureServices(s => s.AddSingleton<IStartupFilter, FiltroOrigenConexion>());
    }

    /// <summary>
    /// Fija Connection.RemoteIpAddress antes de UseForwardedHeaders: por defecto el proxy confiable,
    /// o la IP de <see cref="CabeceraOrigen"/> para simular un cliente que llega directo (no confiable).
    /// </summary>
    private sealed class FiltroOrigenConexion : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> siguiente) => app =>
        {
            app.Use((ctx, next) =>
            {
                var origen = ctx.Request.Headers[CabeceraOrigen].ToString();
                ctx.Connection.RemoteIpAddress = IPAddress.Parse(origen.Length > 0 ? origen : IpProxyConfiable);
                return next(ctx);
            });
            siguiente(app);
        };
    }

    /// <summary>IP distinta por cliente: el límite de tasa del login es por IP (X-Forwarded-For del proxy confiable).</summary>
    public string NuevaIp()
    {
        var n = Interlocked.Increment(ref _ultimaIp);
        return $"10.{(n >> 16) & 255}.{(n >> 8) & 255}.{n & 255}";
    }

    public HttpClient ClienteAnonimo(string? ip = null)
    {
        var http = CreateClient();
        http.DefaultRequestHeaders.Add("X-Forwarded-For", ip ?? NuevaIp());
        return http;
    }

    public string Token(Usuario usuario) => Services.GetRequiredService<IGeneradorTokens>().Generar(usuario).Token;

    public HttpClient ClienteCon(Usuario usuario) => ClienteConToken(Token(usuario));

    public HttpClient ClienteConToken(string token)
    {
        var http = ClienteAnonimo();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return http;
    }

    public async Task<T> EnBdAsync<T>(Func<EgidaDbContext, Task<T>> accion)
    {
        await using var scope = Services.CreateAsyncScope();
        return await accion(scope.ServiceProvider.GetRequiredService<EgidaDbContext>());
    }

    public Task EnBdAsync(Func<EgidaDbContext, Task> accion) => EnBdAsync(async db =>
    {
        await accion(db);
        return true;
    });

    public Task<Usuario> CrearUsuarioAsync(Rol rol = Rol.Cliente, string? contrasena = null) => EnBdAsync(async db =>
    {
        var u = new Usuario(rol == Rol.Cliente ? "Cliente Prueba" : "Admin Prueba", $"{Guid.NewGuid():N}@egida.test",
            rol, DateTimeOffset.UtcNow);
        if (contrasena is not null)
            u.EstablecerHash(Services.GetRequiredService<IHasherContrasenas>().Hash(u, contrasena));
        db.Usuarios.Add(u);
        await db.SaveChangesAsync();
        return u;
    });

    public Task<Usuario> UsuarioPorCorreoAsync(string correo) =>
        EnBdAsync(db => Task.FromResult(db.Usuarios.Single(u => u.Correo == correo)));

    public Task<Activo> CrearActivoAsync(Guid propietarioId, string url = ObjetivoPermitido, string nombre = "Juice Shop") =>
        EnBdAsync(async db =>
        {
            var a = new Activo(nombre, UrlNormalizada.Crear(url), propietarioId, DateTimeOffset.UtcNow);
            db.Activos.Add(a);
            await db.SaveChangesAsync();
            return a;
        });

    /// <summary>Escaneo Terminado con los hallazgos dados (opcionalmente analizados por la IA).</summary>
    public Task<Escaneo> CrearEscaneoTerminadoAsync(Guid activoId, Guid solicitanteId,
        params (Severidad Severidad, PrioridadIA? Prioridad, string Nombre)[] hallazgos) => EnBdAsync(async db =>
    {
        var ahora = DateTimeOffset.UtcNow;
        var e = new Escaneo(activoId, solicitanteId, ahora);
        e.Iniciar(ahora);
        e.Terminar(hallazgos.Length, ahora.AddMinutes(1));
        db.Escaneos.Add(e);
        foreach (var (severidad, prioridad, nombre) in hallazgos)
        {
            var h = new Hallazgo(e.Id, Datos(severidad, nombre));
            if (prioridad is { } p) h.RegistrarAnalisisIA(p, 0.1m, "Justificación de prueba.", "rf-pruebas", ahora);
            db.Hallazgos.Add(h);
        }
        await db.SaveChangesAsync();
        return e;
    });

    public static DatosHallazgo Datos(Severidad severidad, string nombre = "SQL Injection") => new(
        nombre, "descripción", severidad, MapeadorOwasp.Mapear(["OWASP_2025_A05"], 89),
        ObjetivoPermitido + "/rest/products/search?q=a", "Use consultas parametrizadas.", 40018, 2, "GET", "q",
        "evidencia", 89);

    public static async Task<string?> CodigoAsync(HttpResponseMessage r)
    {
        var json = await r.Content.ReadFromJsonAsync<JsonElement>();
        return json.TryGetProperty("codigo", out var c) ? c.GetString() : null;
    }
}

[CollectionDefinition(Nombre)]
public sealed class ColeccionApi : ICollectionFixture<FabricaApiEgida>
{
    public const string Nombre = "API con PostgreSQL";
}
