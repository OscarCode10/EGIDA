using Egida.Application.Abstracciones;
using Egida.Application.Comun;
using Egida.Domain.Auditoria;
using Microsoft.EntityFrameworkCore;

namespace Egida.Application.Auditoria;

/// <summary>Filtros de GET /api/auditoria. Todos opcionales.</summary>
public sealed record FiltroAuditoria(DateTimeOffset? Desde = null, DateTimeOffset? Hasta = null, string? Accion = null,
    string? Resultado = null, string? Correo = null, int? Pagina = null, int? Tamano = null);

/// <summary>
/// Caso de uso ConsultarAuditoria: el Administrador ve todos los registros; el Cliente, solo los suyos
/// (usuario_id = él). Orden por fecha descendente, paginado (máx. 100 por página).
/// </summary>
public sealed class ServicioAuditoria(IEgidaDbContext db, IUsuarioActual usuario)
{
    public const int TamanoPorDefecto = 20;
    public const int TamanoMaximo = 100;

    public async Task<PaginaDto<RegistroAuditoriaDto>> ListarAsync(FiltroAuditoria filtro, CancellationToken ct = default)
    {
        var pagina = Math.Clamp(filtro.Pagina ?? 1, 1, 1_000_000); // evita desbordar Skip
        var tamano = Math.Clamp(filtro.Tamano ?? TamanoPorDefecto, 1, TamanoMaximo);
        // Npgsql solo admite DateTimeOffset en UTC para timestamptz.
        var desde = filtro.Desde?.ToUniversalTime();
        var hasta = filtro.Hasta?.ToUniversalTime();
        if (desde > hasta)
            throw ErrorAplicacion.Validacion("desde", "La fecha inicial no puede ser posterior a la final.");

        var accion = Normalizar(filtro.Accion, AccionesAuditoria.Todas, "accion", "La acción no es válida.");
        var resultado = Normalizar(filtro.Resultado, ResultadosAuditoria.Todos, "resultado",
            "Use Exito, Fallo o Denegado.");
        var correo = string.IsNullOrWhiteSpace(filtro.Correo) ? null : filtro.Correo.Trim().ToLowerInvariant();

        var registros = usuario.EsAdministrador
            ? db.RegistrosAuditoria
            : db.RegistrosAuditoria.Where(r => r.UsuarioId == usuario.Id);
        if (desde is { } d) registros = registros.Where(r => r.Fecha >= d);
        if (hasta is { } h) registros = registros.Where(r => r.Fecha <= h);
        if (accion is not null) registros = registros.Where(r => r.Accion == accion);
        if (resultado is not null) registros = registros.Where(r => r.Resultado == resultado);

        // LEFT JOIN: los intentos de login con correo inexistente no tienen usuario.
        var consulta =
            from r in registros
            join u in db.Usuarios on r.UsuarioId equals u.Id into usuarios
            from u in usuarios.DefaultIfEmpty()
            select new { r, u };
        if (correo is not null)
            consulta = consulta.Where(x => (x.r.CorreoIntentado != null && x.r.CorreoIntentado.Contains(correo))
                                           || (x.u != null && x.u.Correo.Contains(correo)));

        var total = await consulta.CountAsync(ct);
        var filas = await consulta.AsNoTracking()
            .OrderByDescending(x => x.r.Fecha).ThenByDescending(x => x.r.Id)
            .Skip((pagina - 1) * tamano).Take(tamano)
            .Select(x => new RegistroAuditoriaDto(x.r.Id, x.r.Fecha,
                x.u == null ? null : new UsuarioAuditoriaDto(x.u.Id, x.u.Nombre, x.u.Correo),
                x.r.CorreoIntentado, x.r.Accion, x.r.Recurso, x.r.Resultado, x.r.IpOrigen))
            .ToListAsync(ct);

        return new PaginaDto<RegistroAuditoriaDto>(filas, pagina, tamano, total);
    }

    /// <summary>Valor exacto de la lista (sin distinguir mayúsculas) o null si viene vacío; otro valor -> 400.</summary>
    private static string? Normalizar(string? valor, IReadOnlyList<string> validos, string campo, string mensaje)
    {
        if (string.IsNullOrWhiteSpace(valor)) return null;
        return validos.FirstOrDefault(v => string.Equals(v, valor.Trim(), StringComparison.OrdinalIgnoreCase))
               ?? throw ErrorAplicacion.Validacion(campo, mensaje);
    }
}
