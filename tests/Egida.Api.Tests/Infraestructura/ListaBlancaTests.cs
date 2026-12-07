using Egida.Application.Escaneos;
using Egida.Domain.Activos;
using Egida.Infrastructure.Comun;
using Microsoft.Extensions.Options;

namespace Egida.Api.Tests.Infraestructura;

/// <summary>
/// T047: ListaBlancaObjetivosConfig (FR-009). Vive en Infrastructure, por eso se prueba aquí y no en
/// Egida.Application.Tests (que no referencia Infrastructure).
/// </summary>
public class ListaBlancaTests
{
    private static readonly ListaBlancaObjetivosConfig Lista = new(Options.Create(new OpcionesEscaneo
    {
        Objetivos = [new() { Url = "http://juice-shop:3000", Nombre = "Juice Shop" }, new() { Url = "no es url", Nombre = "Inválido" }],
    }));

    [Theory]
    [InlineData("http://juice-shop:3000")]
    [InlineData("http://juice-shop:3000/ruta")]
    [InlineData("HTTP://JUICE-SHOP:3000/rest?q=1")]
    public void Mismo_origen_esta_permitido(string url) =>
        Assert.Equal("Juice Shop", Lista.Buscar(UrlNormalizada.Crear(url))?.Nombre);

    [Theory]
    [InlineData("https://juice-shop:3000")]
    [InlineData("http://juice-shop:3001")]
    [InlineData("http://juice-shop.evil.com:3000")]
    [InlineData("http://juice-shop")]
    [InlineData("http://evil.com/http://juice-shop:3000")]
    public void Otro_origen_se_rechaza(string url) => Assert.Null(Lista.Buscar(UrlNormalizada.Crear(url)));

    [Fact]
    public void Ignora_entradas_invalidas_de_la_configuracion() =>
        Assert.Equal("Juice Shop", Assert.Single(Lista.Objetivos).Nombre);

    [Theory]
    [InlineData("/rest/user/login", "http://juice-shop:3000/rest/user/login")]
    [InlineData(" /login?x=1 ", "http://juice-shop:3000/login?x=1")]
    [InlineData("/@otro-sitio/login", "http://juice-shop:3000/@otro-sitio/login")]
    public void UrlLogin_relativa_al_origen_se_acepta(string urlLogin, string esperado) =>
        Assert.Equal(esperado, new AutenticacionObjetivo { UrlLogin = urlLogin }.ResolverUrlLogin("http://juice-shop:3000"));

    [Theory]
    [InlineData("http://otro-sitio/rest/user/login")]
    [InlineData("http://juice-shop:3000/rest/user/login")]
    [InlineData("//otro-sitio/login")]
    [InlineData("/\\otro-sitio/login")]
    [InlineData("login")]
    [InlineData("")]
    public void UrlLogin_fuera_del_origen_o_absoluta_se_rechaza(string urlLogin) =>
        Assert.Null(new AutenticacionObjetivo { UrlLogin = urlLogin }.ResolverUrlLogin("http://juice-shop:3000"));
}
