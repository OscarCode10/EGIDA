using Egida.Application.Abstracciones;
using Egida.Application.Escaneos;
using Egida.Domain.Activos;
using Egida.Domain.Alertas;
using Egida.Domain.Auditoria;
using Egida.Domain.Escaneos;
using Egida.Domain.Usuarios;
using Microsoft.EntityFrameworkCore;

namespace Egida.Application.Tests;

/// <summary>Base en memoria para probar casos de uso sin PostgreSQL.</summary>
public sealed class DbPrueba(DbContextOptions<DbPrueba> o) : DbContext(o), IEgidaDbContext
{
    public DbSet<Usuario> Usuarios => Set<Usuario>();
    public DbSet<Activo> Activos => Set<Activo>();
    public DbSet<Escaneo> Escaneos => Set<Escaneo>();
    public DbSet<Hallazgo> Hallazgos => Set<Hallazgo>();
    public DbSet<Alerta> Alertas => Set<Alerta>();
    public DbSet<RegistroAuditoria> RegistrosAuditoria => Set<RegistroAuditoria>();

    protected override void OnModelCreating(ModelBuilder mb)
    {
        mb.Entity<Hallazgo>().Ignore(h => h.EsPosibleFalsoPositivo);
        mb.Entity<Escaneo>().Ignore(e => e.EsFinal);
    }

    public static DbPrueba Nueva() =>
        new(new DbContextOptionsBuilder<DbPrueba>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            // InMemory no tiene transacciones: BeginTransaction es un no-op en vez de lanzar.
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options);
}

public sealed class RelojFijo : IReloj
{
    public DateTimeOffset Ahora { get; set; } = new(2026, 11, 8, 15, 0, 0, TimeSpan.Zero);
}

public sealed class UsuarioPrueba(Guid id, Rol rol) : IUsuarioActual
{
    public Guid Id { get; } = id;
    public Rol Rol { get; } = rol;
    public string? IpOrigen => "127.0.0.1";
}

public sealed class HasherFalso : IHasherContrasenas
{
    public string Hash(Usuario usuario, string contrasena) => "h:" + contrasena;
    public bool Verificar(Usuario usuario, string contrasena) => usuario.HashContrasena == "h:" + contrasena;
}

public sealed class TokensFalsos : IGeneradorTokens
{
    public (string Token, DateTimeOffset ExpiraEn) Generar(Usuario usuario) => ("token-" + usuario.Id, DateTimeOffset.UtcNow.AddMinutes(30));
}

public sealed class ListaBlancaFija : IListaBlancaObjetivos
{
    public List<ObjetivoPermitido> Lista { get; } = [new() { Url = "http://juice-shop:3000", Nombre = "Juice Shop" }];
    public IReadOnlyList<ObjetivoPermitido> Objetivos => Lista;
    public ObjetivoPermitido? Buscar(UrlNormalizada url) =>
        Lista.FirstOrDefault(o => UrlNormalizada.Crear(o.Url).Origen == url.Origen);
}

public sealed class EventosEnMemoria : IPublicadorEventos
{
    public List<(string Tipo, Guid Propietario, object Datos)> Publicados { get; } = [];

    public Task PublicarAsync(string tipo, Guid propietarioId, object datos, CancellationToken ct = default)
    {
        Publicados.Add((tipo, propietarioId, datos));
        return Task.CompletedTask;
    }
}

public sealed class EscanerFalso : IEscaner
{
    public PerfilEscaneo Perfil { get; init; } = PerfilEscaneo.Rapido;
    public Func<CancellationToken, Task<IReadOnlyList<DatosHallazgo>>> Comportamiento { get; set; } =
        _ => Task.FromResult<IReadOnlyList<DatosHallazgo>>([]);
    public int Llamadas { get; private set; }

    /// <summary>Avance que se informa antes de <see cref="Comportamiento"/> (simula las fases de ZAP).</summary>
    public List<(FaseEscaneo Fase, int? ProgresoFase)> Fases { get; } = [];

    public async Task<IReadOnlyList<DatosHallazgo>> EscanearAsync(ObjetivoPermitido objetivo, string urlActivo,
        IReportadorProgresoEscaneo progreso, CancellationToken ct)
    {
        Llamadas++;
        foreach (var (fase, p) in Fases) await progreso.ReportarAsync(fase, p, ct: ct);
        return await Comportamiento(ct);
    }
}

public sealed class IAFalsa : IAnalizadorIA
{
    public bool Disponible { get; set; } = true;
    public decimal Probabilidad { get; set; } = 0.1m;
    public int Llamadas { get; private set; }

    /// <summary>Si tiene valor, la IA deja de responder a partir de esa llamada (1 = la primera).</summary>
    public int? FallarDesdeLlamada { get; set; }

    public Task<RespuestaIA?> AnalizarAsync(Guid escaneoId, IReadOnlyList<Hallazgo> hallazgos, CancellationToken ct)
    {
        Llamadas++;
        if (!Disponible || Llamadas >= FallarDesdeLlamada) return Task.FromResult<RespuestaIA?>(null);
        return Task.FromResult<RespuestaIA?>(new RespuestaIA("rf-prueba",
            hallazgos.Select(h => new ResultadoIA(h.Id, h.Severidad == Severidad.Alta ? PrioridadIA.Alta : PrioridadIA.Baja,
                Probabilidad, "Justificación de prueba.")).ToList()));
    }

    public Task<bool> DisponibleAsync(CancellationToken ct) => Task.FromResult(Disponible);
}

public sealed class CorreoFalso : IEnviadorCorreo
{
    public List<MensajeCorreo> Enviados { get; } = [];
    public bool Falla { get; set; }

    public Task EnviarAsync(MensajeCorreo mensaje, CancellationToken ct)
    {
        if (Falla) throw new InvalidOperationException("SMTP caído");
        Enviados.Add(mensaje);
        return Task.CompletedTask;
    }
}

/// <summary>Datos de prueba comunes: usuarios, activos, escaneos y hallazgos.</summary>
public static class Semilla
{
    public static readonly DateTimeOffset T0 = new(2026, 11, 8, 15, 0, 0, TimeSpan.Zero);

    public static Usuario CrearUsuario(DbPrueba db, Rol rol = Rol.Cliente, string? contrasena = null)
    {
        var u = new Usuario(rol == Rol.Cliente ? "Cliente Prueba" : "Admin Prueba",
            $"{Guid.NewGuid():N}@egida.test", rol, T0);
        if (contrasena is not null) u.EstablecerHash("h:" + contrasena);
        db.Usuarios.Add(u);
        db.SaveChanges();
        return u;
    }

    public static Activo CrearActivo(DbPrueba db, Guid propietarioId, string url = "http://juice-shop:3000", string nombre = "Juice Shop")
    {
        var a = new Activo(nombre, UrlNormalizada.Crear(url), propietarioId, T0);
        db.Activos.Add(a);
        db.SaveChanges();
        return a;
    }

    public static Escaneo CrearEscaneo(DbPrueba db, Guid activoId, Guid solicitadoPorId, EstadoEscaneo estado = EstadoEscaneo.Pendiente,
        DateTimeOffset? solicitadoEn = null, PerfilEscaneo perfil = PerfilEscaneo.Rapido)
    {
        var e = new Escaneo(activoId, solicitadoPorId, solicitadoEn ?? T0, perfil);
        if (estado is EstadoEscaneo.EnCurso or EstadoEscaneo.Terminado) e.Iniciar(T0);
        if (estado == EstadoEscaneo.Terminado) e.Terminar(0, T0.AddMinutes(5));
        if (estado == EstadoEscaneo.Fallido) e.Fallar(MotivosFallo.Interrumpido, T0);
        db.Escaneos.Add(e);
        db.SaveChanges();
        return e;
    }

    public static DatosHallazgo Datos(Severidad severidad, string nombre = "Hallazgo de prueba") => new(
        nombre, "descripción", severidad, Domain.Clasificacion.MapeadorOwasp.Mapear(["OWASP_2025_A05"], 89),
        "http://juice-shop:3000/rest/products/search?q=a", "Use consultas parametrizadas.", 40018, 2, "GET", "q");

    public static List<Hallazgo> Hallazgos(Guid escaneoId, params Severidad[] severidades) =>
        severidades.Select((s, i) => new Hallazgo(escaneoId, Datos(s, $"Hallazgo {i:D3}"))).ToList();
}

public sealed class SesionesFalsas : IEstadoSesiones
{
    public List<Guid> Invalidados { get; } = [];
    public void Invalidar(Guid usuarioId) => Invalidados.Add(usuarioId);
}
