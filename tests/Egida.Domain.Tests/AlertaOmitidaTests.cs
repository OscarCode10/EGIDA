using Egida.Domain.Alertas;
using Egida.Domain.Comun;

namespace Egida.Domain.Tests;

/// <summary>T163: estado de envío Omitido (preferencia "recibir alertas por correo" desactivada).</summary>
public class AlertaOmitidaTests
{
    private static Alerta Nueva() => new(Guid.NewGuid(), Guid.NewGuid(), "c@egida.test", 1, 0, "r", DateTimeOffset.UtcNow);

    [Fact]
    public void Omitir_desde_pendiente_no_programa_reintentos()
    {
        var a = Nueva();

        a.OmitirEnvio();

        Assert.Equal(EstadoEnvio.Omitido, a.EstadoEnvio);
        Assert.Null(a.ProximoIntentoEn);
        Assert.Equal(0, a.IntentosEnvio);
    }

    [Fact]
    public void No_se_puede_omitir_una_alerta_ya_enviada()
    {
        var a = Nueva();
        a.RegistrarEnvioExitoso(DateTimeOffset.UtcNow);

        Assert.Throws<ExcepcionDominio>(a.OmitirEnvio);
    }
}
