using Egida.Application.Abstracciones;
using Egida.Infrastructure.Persistencia;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Egida.Api.Servicios;

/// <summary>
/// Revocación de tokens sin lista negra: en cada solicitud autenticada (JwtBearer OnTokenValidated, también al
/// conectar a SignalR) se comprueba que la cuenta siga activa y que el rol del token coincida con el vigente.
/// El estado se cachea <see cref="Vigencia"/> por usuario para no consultar la BD en cada solicitud; los casos de
/// uso invalidan la entrada al desactivar/activar o cambiar el rol, así que en esta instancia el efecto es
/// inmediato (con varias instancias de la API, como máximo tras <see cref="Vigencia"/>).
/// </summary>
public sealed class VerificadorSesiones(IMemoryCache cache, IServiceScopeFactory scopes) : IEstadoSesiones
{
    public static readonly TimeSpan Vigencia = TimeSpan.FromSeconds(30);

    private sealed record Estado(bool Activo, string Rol);

    private static string Clave(Guid id) => $"egida:sesion:{id}";

    public async Task<bool> EsVigenteAsync(Guid usuarioId, string? rolToken, CancellationToken ct)
    {
        var estado = await cache.GetOrCreateAsync(Clave(usuarioId), async entrada =>
        {
            entrada.AbsoluteExpirationRelativeToNow = Vigencia;
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<EgidaDbContext>();
            return await db.Usuarios.AsNoTracking().Where(u => u.Id == usuarioId)
                .Select(u => new Estado(u.EstaActivo, u.Rol.ToString())).FirstOrDefaultAsync(ct);
        });
        return estado is { Activo: true } && string.Equals(estado.Rol, rolToken, StringComparison.Ordinal);
    }

    public void Invalidar(Guid usuarioId) => cache.Remove(Clave(usuarioId));
}
