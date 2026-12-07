using Egida.Domain.Comun;
using Egida.Domain.Usuarios;

namespace Egida.Domain.Tests;

/// <summary>T158: estado de la cuenta, preferencias y política de contraseñas.</summary>
public class UsuariosGestionTests
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Usuario_nuevo_activo_y_con_alertas_por_correo()
    {
        var u = new Usuario("Ana", "ana@egida.test", Rol.Cliente, Ahora);

        Assert.True(u.EstaActivo);
        Assert.True(u.RecibirAlertasCorreo);
    }

    [Fact]
    public void Activar_desactivar_rol_nombre_y_preferencia()
    {
        var u = new Usuario("Ana", "ana@egida.test", Rol.Cliente, Ahora);

        u.Desactivar();
        Assert.False(u.EstaActivo);
        u.Activar();
        u.CambiarRol(Rol.Administrador);
        u.CambiarNombre("  Ana María ");
        u.CambiarPreferenciaAlertas(false);

        Assert.True(u.EstaActivo);
        Assert.Equal(Rol.Administrador, u.Rol);
        Assert.Equal("Ana María", u.Nombre);
        Assert.False(u.RecibirAlertasCorreo);
        Assert.Throws<ExcepcionDominio>(() => u.CambiarNombre(" "));
        Assert.Throws<ExcepcionDominio>(() => u.CambiarRol((Rol)99));
    }

    [Fact]
    public void Desbloquear_reinicia_intentos_y_bloqueo()
    {
        var u = new Usuario("Ana", "ana@egida.test", Rol.Cliente, Ahora);
        for (var i = 0; i < Usuario.MaxFallos; i++) u.RegistrarLoginFallido(Ahora);
        Assert.True(u.EstaBloqueado(Ahora));

        u.Desbloquear();

        Assert.False(u.EstaBloqueado(Ahora));
        Assert.Equal(0, u.IntentosFallidos);
    }

    [Theory]
    [InlineData("Clave-Segura-2026", true)]
    [InlineData("Corta1A", false)]
    [InlineData("sinmayusculas123", false)]
    [InlineData("SINMINUSCULAS123", false)]
    [InlineData("SinDigitosNinguno", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Politica_de_contrasenas(string? contrasena, bool cumple)
    {
        Assert.Equal(cumple, PoliticaContrasenas.Cumple(contrasena));
        Assert.Equal(cumple, PoliticaContrasenas.Incumplimientos(contrasena).Count == 0);
    }

    [Fact]
    public void Contrasena_demasiado_larga_no_cumple() =>
        Assert.False(PoliticaContrasenas.Cumple("Aa1" + new string('x', PoliticaContrasenas.Maximo)));
}
