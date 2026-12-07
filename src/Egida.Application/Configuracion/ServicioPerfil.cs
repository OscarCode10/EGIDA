using Egida.Application.Abstracciones;
using Egida.Application.Comun;
using Egida.Application.Escaneos;
using Egida.Domain.Auditoria;
using Egida.Domain.Escaneos;
using Egida.Domain.Usuarios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Egida.Application.Configuracion;

public sealed record DatosPerfil(string? Nombre, bool? RecibirAlertasCorreo);

public sealed record DatosCambioContrasena(string? ContrasenaActual, string? ContrasenaNueva);

/// <summary>Caso de uso "Mi perfil" (cualquier rol): nombre, preferencia de alertas por correo y contraseña.</summary>
public sealed class ServicioPerfil(IEgidaDbContext db, IUsuarioActual usuario, IHasherContrasenas hasher, IReloj reloj)
{
    public async Task<PerfilUsuarioDto> ObtenerAsync(CancellationToken ct = default) => ADto(await ActualAsync(ct));

    public async Task<PerfilUsuarioDto> ActualizarAsync(DatosPerfil datos, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(datos.Nombre) || datos.Nombre.Trim().Length > 100)
            throw ErrorAplicacion.Validacion("nombre", "El nombre es obligatorio (máx. 100 caracteres).");

        var u = await ActualAsync(ct);
        if (u.Nombre != datos.Nombre.Trim())
        {
            u.CambiarNombre(datos.Nombre);
            Auditar(AccionesAuditoria.PerfilActualizado, ResultadosAuditoria.Exito, "perfil");
        }
        if (datos.RecibirAlertasCorreo is { } recibir && recibir != u.RecibirAlertasCorreo)
        {
            u.CambiarPreferenciaAlertas(recibir);
            Auditar(AccionesAuditoria.PreferenciasActualizadas, ResultadosAuditoria.Exito,
                $"perfil/preferencias (alertas por correo: {(recibir ? "sí" : "no")})");
        }
        await db.SaveChangesAsync(ct);
        return ADto(u);
    }

    public async Task CambiarContrasenaAsync(DatosCambioContrasena datos, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(datos.ContrasenaActual))
            throw ErrorAplicacion.Validacion("contrasenaActual", "La contraseña actual es obligatoria.");
        var politica = PoliticaContrasenas.Incumplimientos(datos.ContrasenaNueva);
        if (politica.Count > 0)
            throw new ErrorAplicacion(TipoError.Validacion, "validacion", "La solicitud tiene datos inválidos.",
                new Dictionary<string, string[]> { ["contrasenaNueva"] = [.. politica] });

        var u = await ActualAsync(ct);
        if (!hasher.Verificar(u, datos.ContrasenaActual))
        {
            Auditar(AccionesAuditoria.ContrasenaCambiada, ResultadosAuditoria.Fallo, "perfil/contrasena");
            await db.SaveChangesAsync(ct);
            throw new ErrorAplicacion(TipoError.Validacion, "contrasena_actual_incorrecta",
                "La contraseña actual no es correcta.",
                new Dictionary<string, string[]> { ["contrasenaActual"] = ["La contraseña actual no es correcta."] });
        }
        if (datos.ContrasenaNueva == datos.ContrasenaActual)
            throw ErrorAplicacion.Validacion("contrasenaNueva", "La nueva contraseña debe ser distinta de la actual.");

        u.EstablecerHash(hasher.Hash(u, datos.ContrasenaNueva!));
        Auditar(AccionesAuditoria.ContrasenaCambiada, ResultadosAuditoria.Exito, "perfil/contrasena");
        await db.SaveChangesAsync(ct);
    }

    private async Task<Usuario> ActualAsync(CancellationToken ct) =>
        await db.Usuarios.FirstOrDefaultAsync(u => u.Id == usuario.Id, ct)
        ?? throw new ErrorAplicacion(TipoError.NoAutorizado, "no_autenticado", "Sesión no válida.");

    private void Auditar(string accion, string resultado, string recurso) =>
        db.RegistrosAuditoria.Add(new RegistroAuditoria(reloj.Ahora, usuario.Id, accion, resultado, recurso: recurso,
            ipOrigen: usuario.IpOrigen));

    private static PerfilUsuarioDto ADto(Usuario u) =>
        new(u.Id, u.Nombre, u.Correo, u.Rol.ToString(), u.RecibirAlertasCorreo);
}

/// <summary>
/// Parámetros de escaneo vigentes (solo lectura, solo Administrador). Nunca incluye credenciales ni tokens del
/// escaneo autenticado: solo si hay autenticación configurada y de qué tipo.
/// </summary>
public sealed class ServicioConfiguracion(IUsuarioActual usuario, IOptions<OpcionesEscaneo> opciones)
{
    public ConfiguracionEscaneoDto ObtenerEscaneo()
    {
        if (!usuario.EsAdministrador)
            throw new ErrorAplicacion(TipoError.Prohibido, "prohibido", "Solo el Administrador puede ver esta configuración.");

        var o = opciones.Value;
        var perfiles = Enum.GetValues<PerfilEscaneo>().Select(p =>
        {
            var c = o.Perfil(p);
            return new PerfilEscaneoConfigDto(p.ToString(), o.Disponible(p), c.TiempoMaximoMinutos, c.Politica,
                c.ReglasActivas, c.ReglasExcluidas, c.IntensidadAtaque, c.SpiderAjax, c.EscaneoActivo, c.SegundosSpider,
                c.SegundosSpiderAjax, c.SegundosEscaneoActivo, c.SegundosPasivo);
        }).ToList();

        // La API no recibe las credenciales (solo el Worker): "autenticado" = login configurado (tipo + URL).
        var objetivos = o.Objetivos.Select(x =>
        {
            var auth = x.Autenticacion is { } a && !string.IsNullOrWhiteSpace(a.UrlLogin) ? a : null;
            return new ObjetivoConfigDto(x.Nombre, x.Url, x.UrlsSemilla.Count, x.UsarSpiderAjax, auth is not null,
                auth?.Tipo.ToString());
        }).ToList();

        return new ConfiguracionEscaneoDto(o.Disponible(PerfilEscaneo.Completo), perfiles, objetivos);
    }
}
