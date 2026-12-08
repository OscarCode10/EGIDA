using Egida.Api.Tests.Infraestructura;
using Egida.Domain.Activos;
using Egida.Domain.Escaneos;
using Egida.Domain.Usuarios;
using Egida.Infrastructure.Comun;
using Egida.Infrastructure.Persistencia;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Egida.Api.Tests.Escaneos;

/// <summary>
/// T052: cola de escaneos sobre PostgreSQL (FOR UPDATE SKIP LOCKED). Usa una base aislada dentro del mismo
/// contenedor para no tomar escaneos pendientes de otras pruebas.
/// </summary>
[Collection(ColeccionApi.Nombre)]
public class ColaEscaneosTests(FabricaApiEgida api) : IAsyncLifetime
{
    private string _cadena = string.Empty;
    private NpgsqlDataSource _fuente = null!;

    public async Task InitializeAsync()
    {
        var nombre = $"cola_{Guid.NewGuid():N}";
        await using (var admin = NpgsqlDataSource.Create(api.CadenaConexion))
        await using (var cmd = admin.CreateCommand($"CREATE DATABASE {nombre}"))
            await cmd.ExecuteNonQueryAsync();
        _cadena = new NpgsqlConnectionStringBuilder(api.CadenaConexion) { Database = nombre }.ConnectionString;
        await using (var db = NuevoContexto()) await db.Database.MigrateAsync();
        _fuente = NpgsqlDataSource.Create(_cadena);
    }

    public async Task DisposeAsync() => await _fuente.DisposeAsync();

    private EgidaDbContext NuevoContexto() => new(new DbContextOptionsBuilder<EgidaDbContext>()
        .UseNpgsql(_cadena).UseSnakeCaseNamingConvention().Options);

    /// <summary>Crea un activo por escaneo (el índice único parcial solo admite uno activo por activo).</summary>
    private async Task<List<Guid>> CrearPendientesAsync(int cantidad, DateTimeOffset desde,
        PerfilEscaneo perfil = PerfilEscaneo.Rapido)
    {
        await using var db = NuevoContexto();
        var u = new Usuario("Cliente Cola", $"{Guid.NewGuid():N}@egida.test", Rol.Cliente, desde);
        db.Usuarios.Add(u);
        var ids = new List<Guid>();
        for (var i = 0; i < cantidad; i++)
        {
            var a = new Activo($"Activo {i}", UrlNormalizada.Crear($"http://juice-shop:3000/{perfil}/{i}"), u.Id, desde);
            var e = new Escaneo(a.Id, u.Id, desde.AddSeconds(i), perfil);
            db.Activos.Add(a);
            db.Escaneos.Add(e);
            ids.Add(e.Id);
        }
        await db.SaveChangesAsync();
        return ids;
    }

    private async Task<Escaneo> LeerAsync(Guid id)
    {
        await using var db = NuevoContexto();
        return await db.Escaneos.AsNoTracking().SingleAsync(e => e.Id == id);
    }

    [Fact]
    public async Task Toma_el_mas_antiguo_lo_pasa_a_en_curso_y_marca_interrumpidos()
    {
        var cola = new ColaEscaneosPostgres(_fuente);
        var ids = await CrearPendientesAsync(3, DateTimeOffset.UtcNow.AddHours(-1));

        var primero = await cola.TomarSiguienteAsync(PerfilEscaneo.Rapido, CancellationToken.None);
        Assert.Equal(ids[0], primero);
        var escaneo = await LeerAsync(ids[0]);
        Assert.Equal(EstadoEscaneo.EnCurso, escaneo.Estado);
        Assert.NotNull(escaneo.IniciadoEn);
        Assert.Equal(ids[1], await cola.TomarSiguienteAsync(PerfilEscaneo.Rapido, CancellationToken.None));

        var interrumpidos = await cola.MarcarInterrumpidosAsync(CancellationToken.None);

        Assert.Equal(new[] { ids[0], ids[1] }.Order(), interrumpidos.Order());
        foreach (var id in ids.Take(2))
        {
            var e = await LeerAsync(id);
            Assert.Equal(EstadoEscaneo.Fallido, e.Estado);
            Assert.Equal(MotivosFallo.Interrumpido, e.MotivoFallo);
            Assert.NotNull(e.FinalizadoEn);
        }
        Assert.Equal(EstadoEscaneo.Pendiente, (await LeerAsync(ids[2])).Estado);

        Assert.Equal(ids[2], await cola.TomarSiguienteAsync(PerfilEscaneo.Rapido, CancellationToken.None));
        Assert.Null(await cola.TomarSiguienteAsync(PerfilEscaneo.Rapido, CancellationToken.None));
    }

    [Fact]
    public async Task Interrumpido_guarda_la_fase_en_curso_como_fase_de_fallo()
    {
        var cola = new ColaEscaneosPostgres(_fuente);
        var ids = await CrearPendientesAsync(1, DateTimeOffset.UtcNow.AddHours(-1));
        Assert.Equal(ids[0], await cola.TomarSiguienteAsync(PerfilEscaneo.Rapido, CancellationToken.None));
        await using (var cmd = _fuente.CreateCommand(
            "UPDATE escaneos SET fase_actual = 'Spider', progreso_fase = 40 WHERE id = $1"))
        {
            cmd.Parameters.Add(new Npgsql.NpgsqlParameter { Value = ids[0] });
            await cmd.ExecuteNonQueryAsync();
        }

        await cola.MarcarInterrumpidosAsync(CancellationToken.None);

        var e = await LeerAsync(ids[0]);
        Assert.Equal(EstadoEscaneo.Fallido, e.Estado);
        Assert.Equal(FaseEscaneo.Spider, e.FaseFallo);
        Assert.Null(e.FaseActual);
        Assert.Null(e.ProgresoFase);
    }

    [Fact]
    public async Task Consumidores_concurrentes_no_toman_el_mismo_escaneo()
    {
        const int total = 20;
        var ids = await CrearPendientesAsync(total, DateTimeOffset.UtcNow.AddHours(-2));

        var tomados = await Task.WhenAll(Enumerable.Range(0, total + 5)
            .Select(_ => Task.Run(() => new ColaEscaneosPostgres(_fuente).TomarSiguienteAsync(PerfilEscaneo.Rapido, CancellationToken.None))));

        var validos = tomados.Where(t => t is not null).Select(t => t!.Value).ToList();
        Assert.Equal(validos.Count, validos.Distinct().Count());
        Assert.Subset(ids.ToHashSet(), validos.ToHashSet());

        // Los que quedaron (si algún consumidor no encontró fila libre por bloqueo) se pueden tomar después.
        while (await new ColaEscaneosPostgres(_fuente).TomarSiguienteAsync(PerfilEscaneo.Rapido, CancellationToken.None) is { } id)
            validos.Add(id);
        Assert.Equal(ids.Order(), validos.Order());
    }

    [Fact]
    public async Task Cada_carril_toma_solo_su_perfil_y_un_completo_en_curso_no_frena_al_rapido()
    {
        var cola = new ColaEscaneosPostgres(_fuente);
        // El Completo es el más antiguo: aun así el carril Rápido no lo toma.
        var completos = await CrearPendientesAsync(2, DateTimeOffset.UtcNow.AddHours(-4), PerfilEscaneo.Completo);
        var rapidos = await CrearPendientesAsync(2, DateTimeOffset.UtcNow.AddHours(-3));

        Assert.Equal(completos[0], await cola.TomarSiguienteAsync(PerfilEscaneo.Completo, CancellationToken.None));
        Assert.Equal(rapidos[0], await cola.TomarSiguienteAsync(PerfilEscaneo.Rapido, CancellationToken.None));
        Assert.Equal(rapidos[1], await cola.TomarSiguienteAsync(PerfilEscaneo.Rapido, CancellationToken.None));
        Assert.Null(await cola.TomarSiguienteAsync(PerfilEscaneo.Rapido, CancellationToken.None));
        Assert.Equal(EstadoEscaneo.EnCurso, (await LeerAsync(completos[0])).Estado);
        Assert.Equal(PerfilEscaneo.Completo, (await LeerAsync(completos[0])).Perfil);

        // Sin carril Completo, sus pendientes se fallan para no bloquear el activo; el EnCurso no se toca.
        var fallidos = await cola.FallarPendientesAsync(PerfilEscaneo.Completo, MotivosFallo.PerfilNoDisponible,
            CancellationToken.None);
        Assert.Equal([completos[1]], fallidos);
        Assert.Equal(MotivosFallo.PerfilNoDisponible, (await LeerAsync(completos[1])).MotivoFallo);
        Assert.Equal(EstadoEscaneo.EnCurso, (await LeerAsync(completos[0])).Estado);
        Assert.Null(await cola.TomarSiguienteAsync(PerfilEscaneo.Completo, CancellationToken.None));
    }

    [Fact]
    public async Task Migracion_pone_rapido_por_defecto_en_la_columna_perfil()
    {
        await using var db = NuevoContexto();
        var u = new Usuario("Cliente Cola", $"{Guid.NewGuid():N}@egida.test", Rol.Cliente, DateTimeOffset.UtcNow);
        var a = new Activo("Activo SQL", UrlNormalizada.Crear("http://juice-shop:3000/sql"), u.Id, DateTimeOffset.UtcNow);
        db.AddRange(u, a);
        await db.SaveChangesAsync();
        var id = Guid.CreateVersion7();

        // Inserción sin la columna perfil (como las filas anteriores a la migración).
        await using (var cmd = _fuente.CreateCommand("""
            INSERT INTO escaneos (id, activo_id, solicitado_por_id, estado, solicitado_en, total_hallazgos)
            VALUES (@id, @activo, @usuario, 'Terminado', now(), 0)
            """))
        {
            cmd.Parameters.AddWithValue("id", id);
            cmd.Parameters.AddWithValue("activo", a.Id);
            cmd.Parameters.AddWithValue("usuario", u.Id);
            await cmd.ExecuteNonQueryAsync();
        }

        Assert.Equal(PerfilEscaneo.Rapido, (await LeerAsync(id)).Perfil);
    }
}
