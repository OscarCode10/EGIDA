using System.Net;
using System.Text.RegularExpressions;
using System.Web;
using Egida.Application.Abstracciones;
using Egida.Application.Escaneos;
using Egida.Domain.Escaneos;
using Egida.Infrastructure.Zap;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Egida.Api.Tests.Infraestructura;

/// <summary>T053: ClienteZap contra un ZAP simulado (perfil demo, alcance limitado al origen autorizado).</summary>
public class ClienteZapTests
{
    private const string ClaveApi = "clave-zap-ficticia";
    private const string Origen = "http://juice-shop:3000";

    private static readonly ObjetivoPermitido Objetivo = new()
    {
        Url = Origen, Nombre = "Juice Shop", UrlsSemilla = ["/#/search", "/rest/products/search?q=a"],
    };

    private const string Alertas = """
        {"alerts":[
          {"pluginId":"40018","alert":"SQL Injection","risk":"High","confidence":"Medium","url":"http://juice-shop:3000/rest/products/search?q=a",
           "param":"q","method":"GET","cweid":"89","tags":{"OWASP_2025_A05":""},"solution":"Use consultas parametrizadas.","evidence":"SQLITE_ERROR"},
          {"pluginId":"10038","alert":"CSP Header Not Set","risk":"Medium","confidence":"High","url":"http://otro-sitio:80/",
           "param":"","method":"GET","cweid":"693","tags":{},"solution":"Configure CSP."}
        ]}
        """;

    private const string Token = "eyJ-token-ficticio.123";
    private const string Contrasena = "clave\"secreta";

    private const string LoginOk = """
        {"sendRequest":[{"requestBody":"no-se-registra","responseHeader":"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n\r\n",
          "responseBody":"{\"authentication\":{\"token\":\"eyJ-token-ficticio.123\",\"bid\":2}}"}]}
        """;

    private static ObjetivoPermitido ObjetivoAutenticado(string urlLogin = "/rest/user/login", bool ajax = false) => new()
    {
        Url = Origen, Nombre = "Juice Shop", UrlsSemilla = ["/rest/basket/1"], UsarSpiderAjax = ajax,
        Autenticacion = new AutenticacionObjetivo
        {
            Tipo = TipoAutenticacion.TokenBearer, UrlLogin = urlLogin, RutaToken = "authentication.token",
            Usuario = "jim@juice-sh.op", Contrasena = Contrasena, RutasExcluidas = ["/rest/user/change-password.*"],
        },
    };

    private static (ClienteZap Cliente, ManejadorHttpFalso Manejador) Crear(Func<string, HttpResponseMessage?>? sobrescribir = null,
        ListaLogs? logs = null, PerfilEscaneo perfil = PerfilEscaneo.Rapido)
    {
        var manejador = new ManejadorHttpFalso((sol, _) =>
        {
            var ruta = sol.RequestUri!.AbsolutePath;
            if (sobrescribir?.Invoke(ruta) is { } r) return r;
            return ManejadorHttpFalso.Json(ruta switch
            {
                _ when ruta.EndsWith("context/action/newContext/") => """{"contextId":"7"}""",
                _ when ruta.EndsWith("spider/action/scan/") => """{"scan":"1"}""",
                _ when ruta.EndsWith("ascan/action/scan/") => """{"scan":"2"}""",
                _ when ruta.EndsWith("/view/status/") => """{"status":"100"}""",
                _ when ruta.EndsWith("pscan/view/recordsToScan/") => """{"recordsToScan":"0"}""",
                _ when ruta.EndsWith("ascan/view/scanPolicyNames/") => """{"scanPolicyNames":[]}""",
                _ when ruta.EndsWith("core/view/alerts/") => Alertas,
                _ when ruta.EndsWith("core/action/sendRequest/") => LoginOk,
                _ when ruta.EndsWith("ajaxSpider/view/status/") => """{"status":"stopped"}""",
                _ => """{"Result":"OK"}""",
            });
        });
        var http = new HttpClient(manejador) { BaseAddress = new Uri("http://zap:8080") };
        var opciones = new OpcionesEscaneo();
        foreach (var p in new[] { opciones.Perfiles.Rapido, opciones.Perfiles.Completo })
            (p.SegundosSpider, p.SegundosEscaneoActivo, p.SegundosPasivo) = (5, 5, 5);
        var cliente = new ClienteZap(http, Options.Create(new OpcionesZap { ClaveApi = ClaveApi }),
            Options.Create(opciones), logs is null ? NullLogger<ClienteZap>.Instance : logs, perfil);
        return (cliente, manejador);
    }

    /// <summary>Parámetros de cada llamada: de la query (GET) o del cuerpo form-urlencoded (POST).</summary>
    private static IEnumerable<(string Ruta, System.Collections.Specialized.NameValueCollection Parametros)> Llamadas(ManejadorHttpFalso m) =>
        m.Solicitudes.Select(s => (s.Solicitud.RequestUri!.AbsolutePath,
            HttpUtility.ParseQueryString(s.Solicitud.Method == HttpMethod.Post ? s.Cuerpo ?? "" : s.Solicitud.RequestUri.Query)));

    [Fact]
    public async Task Limita_el_contexto_al_origen_autorizado_y_envia_la_clave_api()
    {
        var (cliente, m) = Crear();

        var hallazgos = await cliente.EscanearAsync(Objetivo, Origen, SinProgreso.Instancia, CancellationToken.None);

        var llamadas = Llamadas(m).ToList();
        Assert.All(llamadas, l => Assert.Equal(ClaveApi, l.Parametros["apikey"]));
        var inclusion = Assert.Single(llamadas, l => l.Ruta.EndsWith("context/action/includeInContext/"));
        Assert.Equal(Regex.Escape(Origen) + "(/.*)?", inclusion.Parametros["regex"]);
        var regex = new Regex("^" + inclusion.Parametros["regex"] + "$");
        Assert.Matches(regex, Origen + "/rest/products");
        Assert.DoesNotMatch(regex, "http://juice-shop:3000.evil.com/");
        Assert.DoesNotMatch(regex, "http://otro-sitio/");

        // Visita de semillas sin seguir redirecciones (no sale del contexto).
        var accesos = llamadas.Where(l => l.Ruta.EndsWith("core/action/accessUrl/")).ToList();
        Assert.Equal(3, accesos.Count);
        Assert.All(accesos, a =>
        {
            Assert.Equal("false", a.Parametros["followRedirects"]);
            Assert.StartsWith(Origen + "/", a.Parametros["url"]);
        });

        // Spider y escaneo activo sobre el origen con la política reducida.
        Assert.Equal(Origen, llamadas.Single(l => l.Ruta.EndsWith("spider/action/scan/")).Parametros["url"]);
        var ascan = llamadas.Single(l => l.Ruta.EndsWith("ascan/action/scan/"));
        Assert.Equal(ClienteZap.NombrePolitica, ascan.Parametros["scanPolicyName"]);
        Assert.Equal("7", ascan.Parametros["contextId"]);
        Assert.Equal(string.Join(',', ClienteZap.ReglasActivas),
            llamadas.Single(l => l.Ruta.EndsWith("ascan/action/enableScanners/")).Parametros["ids"]);

        // Solo hallazgos del origen autorizado; el contexto se elimina al final.
        var h = Assert.Single(hallazgos);
        Assert.Equal(Severidad.Alta, h.Severidad);
        Assert.Equal("A05:2025 - Injection", h.Categoria!.Texto);
        Assert.EndsWith("context/action/removeContext/", llamadas.Last().Ruta);
        Assert.Equal(llamadas.Single(l => l.Ruta.EndsWith("newContext/")).Parametros["contextName"],
            llamadas.Last().Parametros["contextName"]);
    }

    [Fact]
    public async Task Elimina_el_contexto_aunque_falle_el_escaneo()
    {
        var (cliente, m) = Crear(ruta => ruta.EndsWith("spider/action/scan/")
            ? ManejadorHttpFalso.Json("""{"message":"error interno"}""", HttpStatusCode.InternalServerError)
            : null);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => cliente.EscanearAsync(Objetivo, Origen, SinProgreso.Instancia, CancellationToken.None));

        Assert.Contains("500", ex.Message);
        Assert.DoesNotContain(ClaveApi, ex.Message);
        Assert.Single(Llamadas(m), l => l.Ruta.EndsWith("context/action/removeContext/"));
        Assert.DoesNotContain(Llamadas(m), l => l.Ruta.EndsWith("ascan/action/scan/"));
    }

    [Fact]
    public async Task Politica_existente_no_se_vuelve_a_crear()
    {
        var (cliente, m) = Crear(ruta => ruta.EndsWith("ascan/view/scanPolicyNames/")
            ? ManejadorHttpFalso.Json($$"""{"scanPolicyNames":["Default Policy","{{ClienteZap.NombrePolitica}}"]}""")
            : null);

        await cliente.EscanearAsync(Objetivo, Origen, SinProgreso.Instancia, CancellationToken.None);

        Assert.DoesNotContain(Llamadas(m), l => l.Ruta.EndsWith("ascan/action/addScanPolicy/"));
        Assert.Single(Llamadas(m), l => l.Ruta.EndsWith("ascan/action/disableAllScanners/"));
    }

    [Fact]
    public async Task Login_ok_crea_regla_de_sesion_limitada_al_origen_y_la_elimina_al_final()
    {
        var logs = new ListaLogs();
        var (cliente, m) = Crear(logs: logs);

        var hallazgos = await cliente.EscanearAsync(ObjetivoAutenticado(), Origen, SinProgreso.Instancia, CancellationToken.None);

        Assert.Single(hallazgos);
        var llamadas = Llamadas(m).ToList();
        var rutas = llamadas.Select(l => l.Ruta).ToList();

        // Login vía ZAP por POST (la contraseña no va en la URL), con el cuerpo JSON escapado.
        var login = Assert.Single(m.Solicitudes, s => s.Solicitud.RequestUri!.AbsolutePath.EndsWith("core/action/sendRequest/"));
        Assert.Equal(HttpMethod.Post, login.Solicitud.Method);
        Assert.DoesNotContain("clave", login.Solicitud.RequestUri!.Query);
        var solicitud = HttpUtility.ParseQueryString(login.Cuerpo!)["request"]!;
        Assert.StartsWith("POST http://juice-shop:3000/rest/user/login HTTP/1.1\r\nHost: juice-shop:3000\r\n", solicitud);
        Assert.EndsWith("""{"email":"jim@juice-sh.op","password":"clave\u0022secreta"}""", solicitud);

        // Exclusión de rutas peligrosas y regla del replacer antes de semillas/spider.
        Assert.Equal(Regex.Escape(Origen) + "/rest/user/change-password.*",
            llamadas.Single(l => l.Ruta.EndsWith("context/action/excludeFromContext/")).Parametros["regex"]);
        var regla = llamadas.Single(l => l.Ruta.EndsWith("replacer/action/addRule/"));
        Assert.Equal("REQ_HEADER", regla.Parametros["matchType"]);
        Assert.Equal("Authorization", regla.Parametros["matchString"]);
        Assert.Equal("Bearer " + Token, regla.Parametros["replacement"]);
        Assert.Equal(Regex.Escape(Origen) + "(/.*)?", regla.Parametros["url"]);
        Assert.StartsWith(ClienteZap.PrefijoReglaSesion, regla.Parametros["description"]);
        Assert.True(rutas.FindIndex(r => r.EndsWith("replacer/action/addRule/")) < rutas.FindIndex(r => r.EndsWith("spider/action/scan/")));

        // La regla se elimina al final, antes del contexto.
        var quitar = llamadas.Single(l => l.Ruta.EndsWith("replacer/action/removeRule/"));
        Assert.Equal(regla.Parametros["description"], quitar.Parametros["description"]);
        Assert.EndsWith("context/action/removeContext/", rutas[^1]);
        Assert.EndsWith("replacer/action/removeRule/", rutas[^2]);

        // Nunca se registran credenciales ni tokens.
        Assert.Contains(logs.Mensajes, l => l.Contains("Sesión iniciada"));
        Assert.DoesNotContain(logs.Mensajes, l => l.Contains(Token) || l.Contains("secreta"));
    }

    [Fact]
    public async Task Elimina_la_regla_de_sesion_aunque_falle_el_escaneo()
    {
        var (cliente, m) = Crear(ruta => ruta.EndsWith("ascan/action/scan/")
            ? ManejadorHttpFalso.Json("""{"message":"error"}""", HttpStatusCode.InternalServerError)
            : null);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            cliente.EscanearAsync(ObjetivoAutenticado(ajax: true), Origen, SinProgreso.Instancia, CancellationToken.None));

        Assert.Single(Llamadas(m), l => l.Ruta.EndsWith("replacer/action/removeRule/"));
        Assert.Single(Llamadas(m), l => l.Ruta.EndsWith("context/action/removeContext/"));
    }

    [Theory]
    [InlineData("""{"sendRequest":[{"responseHeader":"HTTP/1.1 401 Unauthorized\r\n\r\n","responseBody":"Invalid email or password."}]}""", HttpStatusCode.OK)]
    [InlineData("""{"sendRequest":[{"responseHeader":"HTTP/1.1 200 OK\r\n\r\n","responseBody":"{\"otro\":1}"}]}""", HttpStatusCode.OK)]
    [InlineData("""{"code":"bad_external_access","message":"error"}""", HttpStatusCode.InternalServerError)]
    public async Task Login_fallido_el_escaneo_sigue_sin_autenticacion(string respuestaLogin, HttpStatusCode estado)
    {
        var logs = new ListaLogs();
        var (cliente, m) = Crear(ruta => ruta.EndsWith("core/action/sendRequest/") ? ManejadorHttpFalso.Json(respuestaLogin, estado) : null, logs);

        var hallazgos = await cliente.EscanearAsync(ObjetivoAutenticado(), Origen, SinProgreso.Instancia, CancellationToken.None);

        Assert.Single(hallazgos);
        Assert.Single(Llamadas(m), l => l.Ruta.EndsWith("core/action/sendRequest/"));
        Assert.DoesNotContain(Llamadas(m), l => l.Ruta.EndsWith("replacer/action/addRule/") || l.Ruta.EndsWith("replacer/action/removeRule/"));
        Assert.Single(Llamadas(m), l => l.Ruta.EndsWith("ascan/action/scan/"));
        Assert.Contains(logs.Mensajes, l => l.Contains("SIN autenticación"));
        Assert.DoesNotContain(logs.Mensajes, l => l.Contains("secreta"));
    }

    [Fact]
    public async Task Login_por_cookie_inyecta_la_cabecera_cookie()
    {
        var objetivo = ObjetivoAutenticado();
        objetivo.Autenticacion!.Tipo = TipoAutenticacion.Cookie;
        objetivo.Autenticacion.NombreCookie = "sesion";
        var (cliente, m) = Crear(ruta => ruta.EndsWith("core/action/sendRequest/")
            ? ManejadorHttpFalso.Json("""{"sendRequest":[{"responseHeader":"HTTP/1.1 302 Found\r\nSet-Cookie: otra=1; Path=/\r\nSet-Cookie: sesion=abc123; HttpOnly\r\n\r\n","responseBody":""}]}""")
            : null);

        await cliente.EscanearAsync(objetivo, Origen, SinProgreso.Instancia, CancellationToken.None);

        var regla = Llamadas(m).Single(l => l.Ruta.EndsWith("replacer/action/addRule/"));
        Assert.Equal("Cookie", regla.Parametros["matchString"]);
        Assert.Equal("sesion=abc123", regla.Parametros["replacement"]);
    }

    [Fact]
    public async Task Sin_autenticacion_no_hay_login_ni_replacer()
    {
        var (cliente, m) = Crear();

        await cliente.EscanearAsync(Objetivo, Origen, SinProgreso.Instancia, CancellationToken.None);

        Assert.DoesNotContain(Llamadas(m), l => l.Ruta.Contains("/replacer/") || l.Ruta.EndsWith("core/action/sendRequest/")
            || l.Ruta.EndsWith("context/action/excludeFromContext/"));
    }

    [Theory]
    [InlineData("http://otro-sitio/rest/user/login")]
    [InlineData("//otro-sitio/rest/user/login")]
    [InlineData("/\\otro-sitio/login")]
    [InlineData("rest/user/login")]
    public async Task UrlLogin_fuera_del_origen_se_ignora(string urlLogin)
    {
        var (cliente, m) = Crear();

        var hallazgos = await cliente.EscanearAsync(ObjetivoAutenticado(urlLogin), Origen, SinProgreso.Instancia, CancellationToken.None);

        Assert.Single(hallazgos);
        Assert.DoesNotContain(Llamadas(m), l => l.Ruta.Contains("/replacer/") || l.Ruta.EndsWith("core/action/sendRequest/"));
    }

    [Fact]
    public async Task Spider_ajax_activado_corre_entre_el_spider_y_el_escaneo_activo_y_se_detiene()
    {
        var (cliente, m) = Crear();
        var objetivo = new ObjetivoPermitido { Url = Origen, Nombre = "Juice Shop", UsarSpiderAjax = true };

        await cliente.EscanearAsync(objetivo, Origen, SinProgreso.Instancia, CancellationToken.None);

        var llamadas = Llamadas(m).ToList();
        var rutas = llamadas.Select(l => l.Ruta).ToList();
        Assert.Equal(ClienteZap.NavegadorAjax,
            llamadas.Single(l => l.Ruta.EndsWith("ajaxSpider/action/setOptionBrowserId/")).Parametros["String"]);
        var ajax = llamadas.Single(l => l.Ruta.EndsWith("ajaxSpider/action/scan/"));
        Assert.Equal(Origen, ajax.Parametros["url"]);
        Assert.Equal(llamadas.Single(l => l.Ruta.EndsWith("newContext/")).Parametros["contextName"], ajax.Parametros["contextName"]);
        Assert.Single(llamadas, l => l.Ruta.EndsWith("ajaxSpider/action/stop/"));
        var iAjax = rutas.FindIndex(r => r.EndsWith("ajaxSpider/action/scan/"));
        Assert.True(rutas.FindIndex(r => r.EndsWith("spider/action/stop/") && !r.Contains("ajax")) < iAjax);
        Assert.True(rutas.FindIndex(r => r.EndsWith("ajaxSpider/action/stop/")) < rutas.FindIndex(r => r.EndsWith("ascan/action/scan/")));
    }

    [Fact]
    public async Task Spider_ajax_desactivado_no_se_llama()
    {
        var (cliente, m) = Crear();

        await cliente.EscanearAsync(Objetivo, Origen, SinProgreso.Instancia, CancellationToken.None);

        Assert.DoesNotContain(Llamadas(m), l => l.Ruta.Contains("/ajaxSpider/"));
    }

    [Fact]
    public async Task Spider_ajax_se_detiene_si_vence_el_tiempo_total()
    {
        var (cliente, m) = Crear(ruta => ruta.EndsWith("ajaxSpider/view/status/") ? ManejadorHttpFalso.Json("""{"status":"running"}""") : null);
        var objetivo = new ObjetivoPermitido { Url = Origen, Nombre = "Juice Shop", UsarSpiderAjax = true };
        using var limite = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cliente.EscanearAsync(objetivo, Origen, SinProgreso.Instancia, limite.Token));

        Assert.Single(Llamadas(m), l => l.Ruta.EndsWith("ajaxSpider/action/stop/"));
        Assert.Single(Llamadas(m), l => l.Ruta.EndsWith("context/action/removeContext/"));
    }

    [Fact]
    public async Task Perfil_completo_usa_su_politica_con_todas_las_reglas_y_no_lanza_spider_ajax()
    {
        var (cliente, m) = Crear(perfil: PerfilEscaneo.Completo);
        var objetivo = new ObjetivoPermitido { Url = Origen, Nombre = "Juice Shop", UsarSpiderAjax = true };

        await cliente.EscanearAsync(objetivo, Origen, SinProgreso.Instancia, CancellationToken.None);

        var llamadas = Llamadas(m).ToList();
        Assert.Equal(PerfilEscaneo.Completo, cliente.Perfil);
        Assert.DoesNotContain(llamadas, l => l.Ruta.Contains("/ajaxSpider/"));
        var politica = llamadas.Single(l => l.Ruta.EndsWith("ascan/action/addScanPolicy/"));
        Assert.Equal("egida-completa", politica.Parametros["scanPolicyName"]);
        Assert.Equal("MEDIUM", politica.Parametros["attackStrength"]);
        Assert.Equal("egida-completa",
            llamadas.Single(l => l.Ruta.EndsWith("ascan/action/enableAllScanners/")).Parametros["scanPolicyName"]);
        Assert.DoesNotContain(llamadas, l => l.Ruta.EndsWith("ascan/action/enableScanners/")
            || l.Ruta.EndsWith("ascan/action/disableAllScanners/"));
        // DOM XSS abre un navegador headless: se excluye para respetar la memoria del ZAP Completo.
        Assert.Equal("40026", llamadas.Single(l => l.Ruta.EndsWith("ascan/action/disableScanners/")).Parametros["ids"]);
        Assert.Equal("egida-completa", llamadas.Single(l => l.Ruta.EndsWith("ascan/action/scan/")).Parametros["scanPolicyName"]);
    }

    [Fact]
    public async Task Perfil_rapido_usa_politica_reducida_y_baja_intensidad()
    {
        var (cliente, m) = Crear();

        await cliente.EscanearAsync(Objetivo, Origen, SinProgreso.Instancia, CancellationToken.None);

        var politica = Llamadas(m).Single(l => l.Ruta.EndsWith("ascan/action/addScanPolicy/"));
        Assert.Equal(ClienteZap.NombrePolitica, politica.Parametros["scanPolicyName"]);
        Assert.Equal("LOW", politica.Parametros["attackStrength"]);
        Assert.DoesNotContain(Llamadas(m), l => l.Ruta.EndsWith("ascan/action/enableAllScanners/")
            || l.Ruta.EndsWith("ascan/action/disableScanners/"));
    }

    [Fact]
    public async Task Reporta_las_fases_en_orden_con_urls_descubiertas_y_sin_login_si_no_hay_autenticacion()
    {
        var (cliente, _) = Crear(ruta => ruta.EndsWith("core/view/urls/")
            ? ManejadorHttpFalso.Json($$"""{"urls":["{{Origen}}/","{{Origen}}/a","{{Origen}}/b"]}""")
            : null);
        var espia = new ReportadorEspia();

        await cliente.EscanearAsync(Objetivo, Origen, espia, CancellationToken.None);

        var fases = espia.Reportes.Select(r => r.Fase).ToList();
        Assert.Equal(fases.Order().ToList(), fases);
        Assert.Equal(
            [FaseEscaneo.Preparacion, FaseEscaneo.UrlsSemilla, FaseEscaneo.Spider, FaseEscaneo.AnalisisPasivo,
                FaseEscaneo.EscaneoActivo, FaseEscaneo.Normalizacion],
            fases.Distinct().ToList());
        Assert.All(espia.Reportes, r => Assert.InRange(r.ProgresoFase ?? 0, 0, 100));
        Assert.Contains(espia.Reportes, r => r.Fase == FaseEscaneo.Spider && r.Urls == 3);
    }

    [Fact]
    public async Task Con_login_configurado_reporta_la_fase_de_inicio_de_sesion()
    {
        var (cliente, _) = Crear();
        var espia = new ReportadorEspia();

        await cliente.EscanearAsync(ObjetivoAutenticado(), Origen, espia, CancellationToken.None);

        Assert.Contains(espia.Reportes, r => r.Fase == FaseEscaneo.InicioSesion);
    }

    /// <summary>Guarda cada reporte de avance (sin throttling) para comprobar fases y orden.</summary>
    private sealed class ReportadorEspia : IReportadorProgresoEscaneo
    {
        public List<(FaseEscaneo Fase, int? ProgresoFase, int? Urls)> Reportes { get; } = [];

        public Task ReportarAsync(FaseEscaneo fase, int? progresoFase = null, int? urlsDescubiertas = null,
            CancellationToken ct = default)
        {
            Reportes.Add((fase, progresoFase, urlsDescubiertas));
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void Cada_perfil_apunta_a_su_instancia_de_zap()
    {
        var o = new OpcionesZap();
        Assert.Equal("http://zap:8080", o.UrlDe(PerfilEscaneo.Rapido));
        Assert.Equal("http://zap-completo:8080", o.UrlDe(PerfilEscaneo.Completo));
    }

    /// <summary>Logger que guarda los mensajes formateados para comprobar que no se filtran secretos.</summary>
    public sealed class ListaLogs : ILogger<ClienteZap>
    {
        public List<string> Mensajes { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Mensajes.Add(formatter(state, exception));
    }
}
