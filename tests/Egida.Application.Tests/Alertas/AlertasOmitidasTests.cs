using Egida.Application.Alertas;
using Egida.Domain.Alertas;
using Egida.Domain.Escaneos;
using Egida.Domain.Usuarios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Egida.Application.Tests.Alertas;

/// <summary>T164: con la preferencia de correo desactivada la alerta se crea (web) pero no se envía.</summary>
public class AlertasOmitidasTests
{
    private readonly DbPrueba _db = DbPrueba.Nueva();
    private readonly RelojFijo _reloj = new();
    private readonly CorreoFalso _correo = new();
    private readonly EventosEnMemoria _eventos = new();

    private ServicioEnvioAlertas Enviador() => new(_db, _correo, _eventos, _reloj, Options.Create(new OpcionesAlertas()),
        NullLogger<ServicioEnvioAlertas>.Instance);

    private async Task<Alerta> AlertaParaAsync(Usuario dueno)
    {
        var activo = Semilla.CrearActivo(_db, dueno.Id);
        var escaneo = Semilla.CrearEscaneo(_db, activo.Id, dueno.Id, EstadoEscaneo.Terminado);
        var hallazgos = Semilla.Hallazgos(escaneo.Id, Severidad.Alta);
        _db.Hallazgos.AddRange(hallazgos);
        var alerta = await new GeneradorAlertas(_db, _reloj).CrearSiCorrespondeAsync(escaneo, activo, hallazgos, CancellationToken.None);
        await _db.SaveChangesAsync();
        return alerta!;
    }

    [Fact]
    public async Task Preferencia_desactivada_crea_la_alerta_como_omitida_y_no_envia_correo()
    {
        var u = Semilla.CrearUsuario(_db);
        u.CambiarPreferenciaAlertas(false);
        _db.SaveChanges();

        var alerta = await AlertaParaAsync(u);
        var procesadas = await Enviador().EnviarPendientesAsync(CancellationToken.None);

        Assert.Equal(EstadoEnvio.Omitido, alerta.EstadoEnvio);
        Assert.Equal(0, procesadas);
        Assert.Empty(_correo.Enviados);
    }

    [Fact]
    public async Task Si_la_preferencia_cambia_antes_del_envio_se_omite_y_se_notifica()
    {
        var u = Semilla.CrearUsuario(_db);
        var alerta = await AlertaParaAsync(u);
        Assert.Equal(EstadoEnvio.Pendiente, alerta.EstadoEnvio);
        u.CambiarPreferenciaAlertas(false);
        _db.SaveChanges();

        await Enviador().EnviarPendientesAsync(CancellationToken.None);

        Assert.Equal(EstadoEnvio.Omitido, (await _db.Alertas.SingleAsync()).EstadoEnvio);
        Assert.Empty(_correo.Enviados);
        Assert.Contains(_eventos.Publicados, e => e.Tipo == Abstracciones.TiposEvento.AlertaEnvioActualizado && e.Propietario == u.Id);
    }

    [Fact]
    public async Task Con_preferencia_activa_se_envia_normalmente()
    {
        var u = Semilla.CrearUsuario(_db);
        await AlertaParaAsync(u);

        await Enviador().EnviarPendientesAsync(CancellationToken.None);

        Assert.Equal(EstadoEnvio.Enviado, (await _db.Alertas.SingleAsync()).EstadoEnvio);
        Assert.Equal(u.Correo, Assert.Single(_correo.Enviados).Para);
    }
}
