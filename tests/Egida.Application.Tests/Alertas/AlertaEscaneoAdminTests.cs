using Egida.Application.Alertas;
using Egida.Application.AnalisisIA;
using Egida.Application.Escaneos;
using Egida.Domain.Escaneos;
using Egida.Domain.Usuarios;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Egida.Application.Tests.Alertas;

/// <summary>T136: el escaneo lanzado por el Administrador alerta al cliente dueño del activo.</summary>
public class AlertaEscaneoAdminTests
{
    [Fact]
    public async Task Escaneo_lanzado_por_admin_con_altas_alerta_al_cliente_dueno()
    {
        var db = DbPrueba.Nueva();
        var reloj = new RelojFijo();
        var eventos = new EventosEnMemoria();
        var cliente = Semilla.CrearUsuario(db);
        var admin = Semilla.CrearUsuario(db, Rol.Administrador);
        var activo = Semilla.CrearActivo(db, cliente.Id);
        var escaneo = Semilla.CrearEscaneo(db, activo.Id, admin.Id, EstadoEscaneo.EnCurso);
        var escaner = new EscanerFalso
        {
            Comportamiento = _ => Task.FromResult<IReadOnlyList<DatosHallazgo>>([Semilla.Datos(Severidad.Alta)]),
        };
        var ejecutor = new EjecutorEscaneos(db, new ListaBlancaFija(), [escaner],
            new ServicioAnalisisIA(db, new IAFalsa(), eventos, reloj, NullLogger<ServicioAnalisisIA>.Instance),
            new GeneradorAlertas(db, reloj), eventos, reloj, Options.Create(new OpcionesEscaneo()),
            NullLogger<EjecutorEscaneos>.Instance);

        await ejecutor.EjecutarAsync(escaneo.Id, CancellationToken.None);

        var alerta = await db.Alertas.SingleAsync();
        Assert.Equal(cliente.Id, alerta.DestinatarioId);
        Assert.Equal(cliente.Correo, alerta.CorreoDestino);
        Assert.NotEqual(admin.Id, alerta.DestinatarioId);
        Assert.All(eventos.Publicados, e => Assert.Equal(cliente.Id, e.Propietario));
    }
}
