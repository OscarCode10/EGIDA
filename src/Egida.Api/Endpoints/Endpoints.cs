using Egida.Application.Abstracciones;
using Egida.Application.Activos;
using Egida.Application.Alertas;
using Egida.Application.Auditoria;
using Egida.Application.Autenticacion;
using Egida.Application.Configuracion;
using Egida.Application.Dashboard;
using Egida.Application.Escaneos;
using Egida.Application.Metricas;
using Egida.Application.Reportes;
using Egida.Application.Usuarios;

namespace Egida.Api.Endpoints;

/// <summary>Minimal APIs según contracts/api-rest.md. Roles declarados explícitamente en cada grupo.</summary>
public static class EndpointsEgida
{
    private const string Ambos = "Cliente,Administrador";

    public sealed record SolicitudLogin(string? Correo, string? Contrasena);

    public sealed record SolicitudActivo(string? Nombre, string? Url);

    /// <summary>Cuerpo opcional de POST /api/activos/{id}/escaneos; sin cuerpo o sin perfil = Rapido.</summary>
    public sealed record SolicitudEscaneo(string? Perfil);

    public sealed record SolicitudEstadoUsuario(bool? Activo);

    public sealed record SolicitudContrasena(string? Contrasena);

    public static void MapEndpointsAutenticacion(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth").WithTags("Autenticación");

        g.MapPost("/login", async (SolicitudLogin? s, ServicioAutenticacion auth, HttpContext ctx, CancellationToken ct) =>
                Results.Ok(await auth.IniciarSesionAsync(s?.Correo, s?.Contrasena,
                    ctx.Connection.RemoteIpAddress?.ToString(), ct)))
            .AllowAnonymous()
            .RequireRateLimiting("login");

        g.MapGet("/yo", async (IUsuarioActual u, ServicioAutenticacion auth, CancellationToken ct) =>
                Results.Ok(await auth.ObtenerAsync(u.Id, ct)))
            .RequireAuthorization(p => p.RequireRole("Cliente", "Administrador"));
    }

    public static void MapEndpointsActivos(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/objetivos-permitidos", (ServicioActivos s) => Results.Ok(s.ObjetivosPermitidos()))
            .RequireAuthorization(p => p.RequireRole("Cliente", "Administrador")).WithTags("Activos");

        var g = app.MapGroup("/api/activos").WithTags("Activos")
            .RequireAuthorization(p => p.RequireRole("Cliente", "Administrador"));

        g.MapGet("/", async (ServicioActivos s, CancellationToken ct) => Results.Ok(await s.ListarAsync(ct)));

        g.MapPost("/", async (SolicitudActivo? body, ServicioActivos s, CancellationToken ct) =>
        {
            var activo = await s.RegistrarAsync(body?.Nombre, body?.Url, ct);
            return Results.Created($"/api/activos/{activo.Id}", activo);
        }).RequireAuthorization(p => p.RequireRole("Cliente"));

        g.MapGet("/{id:guid}", async (Guid id, ServicioActivos s, CancellationToken ct) =>
            Results.Ok(await s.ObtenerAsync(id, ct)));

        g.MapPost("/{id:guid}/escaneos", async (Guid id, SolicitudEscaneo? body, ServicioEscaneos s,
            CancellationToken ct) =>
        {
            var escaneo = await s.SolicitarAsync(id, body?.Perfil, ct);
            return Results.Accepted($"/api/escaneos/{escaneo.Id}", escaneo);
        });
    }

    public static void MapEndpointsEscaneos(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/escaneos").WithTags("Escaneos")
            .RequireAuthorization(p => p.RequireRole("Cliente", "Administrador"));

        g.MapGet("/", async (Guid? activoId, int? limite, string? estado, ServicioEscaneos s, CancellationToken ct) =>
            Results.Ok(await s.ListarAsync(activoId, limite, ct, estado)));

        g.MapGet("/perfiles", (ServicioEscaneos s) => Results.Ok(s.Perfiles()));

        g.MapGet("/{id:guid}", async (Guid id, ServicioEscaneos s, CancellationToken ct) =>
            Results.Ok(await s.ObtenerAsync(id, ct)));

        g.MapGet("/{id:guid}/hallazgos", async (Guid id, string? severidad, string? orden, ServicioEscaneos s,
                CancellationToken ct) => Results.Ok(await s.HallazgosAsync(id, severidad, orden, ct)));

        // Reporte exportable (CSV o PDF) de un escaneo Terminado: propietario o Administrador.
        g.MapGet("/{id:guid}/reporte", async (Guid id, string? formato, ServicioReportes s, HttpContext ctx,
            CancellationToken ct) =>
        {
            var archivo = await s.GenerarAsync(id, formato, ct);
            ctx.Response.Headers.CacheControl = "no-store";
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(archivo.Contenido, archivo.TipoContenido, archivo.NombreArchivo);
        });
    }

    public static void MapEndpointsAlertas(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/alertas", async (int? limite, ServicioAlertas s, IUsuarioActual u, CancellationToken ct) =>
                Results.Ok(await s.ListarAsync(u, limite, ct)))
            .RequireAuthorization(p => p.RequireRole("Cliente", "Administrador")).WithTags("Alertas");

    public static void MapEndpointsDashboard(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/dashboard", async (ServicioDashboard s, CancellationToken ct) => Results.Ok(await s.ObtenerAsync(ct)))
            .RequireAuthorization(p => p.RequireRole("Cliente", "Administrador")).WithTags("Dashboard");

    /// <summary>Registro de auditoría paginado: el Administrador ve todo; el Cliente, solo lo suyo.</summary>
    public static void MapEndpointsAuditoria(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/auditoria", async (DateTimeOffset? desde, DateTimeOffset? hasta, string? accion,
                    string? resultado, string? correo, int? pagina, int? tamano, ServicioAuditoria s,
                    CancellationToken ct) =>
                Results.Ok(await s.ListarAsync(new FiltroAuditoria(desde, hasta, accion, resultado, correo, pagina, tamano), ct)))
            .RequireAuthorization(p => p.RequireRole("Cliente", "Administrador")).WithTags("Auditoría");

    /// <summary>Métricas agregadas con el mismo alcance por rol que el panel.</summary>
    public static void MapEndpointsMetricas(this IEndpointRouteBuilder app) =>
        app.MapGet("/api/metricas", async (DateTimeOffset? desde, DateTimeOffset? hasta, ServicioMetricas s,
                    CancellationToken ct) => Results.Ok(await s.ObtenerAsync(desde, hasta, ct)))
            .RequireAuthorization(p => p.RequireRole("Cliente", "Administrador")).WithTags("Métricas");

    /// <summary>Gestión de usuarios: solo Administrador (el Cliente recibe 403).</summary>
    public static void MapEndpointsUsuarios(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/usuarios").WithTags("Usuarios")
            .RequireAuthorization(p => p.RequireRole("Administrador"));

        g.MapGet("/", async (string? rol, bool? activo, string? busqueda, ServicioUsuarios s, CancellationToken ct) =>
            Results.Ok(await s.ListarAsync(rol, activo, busqueda, ct)));

        g.MapPost("/", async (DatosUsuarioNuevo? body, ServicioUsuarios s, CancellationToken ct) =>
        {
            var u = await s.CrearAsync(body ?? new DatosUsuarioNuevo(null, null, null, null), ct);
            return Results.Created($"/api/usuarios/{u.Id}", u);
        });

        g.MapPut("/{id:guid}", async (Guid id, DatosEdicionUsuario? body, ServicioUsuarios s, CancellationToken ct) =>
            Results.Ok(await s.EditarAsync(id, body ?? new DatosEdicionUsuario(null, null), ct)));

        g.MapPut("/{id:guid}/estado", async (Guid id, SolicitudEstadoUsuario? body, ServicioUsuarios s,
            CancellationToken ct) => body?.Activo is { } activo
            ? Results.Ok(await s.CambiarEstadoAsync(id, activo, ct))
            : throw Application.Comun.ErrorAplicacion.Validacion("activo", "Indique true o false."));

        g.MapPut("/{id:guid}/contrasena", async (Guid id, SolicitudContrasena? body, ServicioUsuarios s,
            CancellationToken ct) =>
        {
            await s.RestablecerContrasenaAsync(id, body?.Contrasena, ct);
            return Results.NoContent();
        });
    }

    /// <summary>Mi perfil (cualquier rol) y parámetros de escaneo vigentes (solo Administrador).</summary>
    public static void MapEndpointsConfiguracion(this IEndpointRouteBuilder app)
    {
        var perfil = app.MapGroup("/api/perfil").WithTags("Configuración")
            .RequireAuthorization(p => p.RequireRole("Cliente", "Administrador"));

        perfil.MapGet("/", async (ServicioPerfil s, CancellationToken ct) => Results.Ok(await s.ObtenerAsync(ct)));

        perfil.MapPut("/", async (DatosPerfil? body, ServicioPerfil s, CancellationToken ct) =>
            Results.Ok(await s.ActualizarAsync(body ?? new DatosPerfil(null, null), ct)));

        // Misma política de tasa que el login: la contraseña actual no se puede adivinar por fuerza bruta.
        perfil.MapPut("/contrasena", async (DatosCambioContrasena? body, ServicioPerfil s, CancellationToken ct) =>
        {
            await s.CambiarContrasenaAsync(body ?? new DatosCambioContrasena(null, null), ct);
            return Results.NoContent();
        }).RequireRateLimiting("login");

        app.MapGet("/api/configuracion/escaneo", (ServicioConfiguracion s) => Results.Ok(s.ObtenerEscaneo()))
            .RequireAuthorization(p => p.RequireRole("Administrador")).WithTags("Configuración");
    }

    internal static string RolesAmbos => Ambos;
}
