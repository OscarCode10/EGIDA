using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Egida.Application.Abstracciones;
using Egida.Application.Escaneos;
using Egida.Domain.Activos;
using Egida.Domain.Escaneos;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Egida.Infrastructure.Zap;

public sealed class OpcionesZap
{
    public const string Seccion = "Zap";
    public string Url { get; set; } = "http://zap:8080";
    public string ClaveApi { get; set; } = string.Empty;

    /// <summary>ZAP propio del carril Completo (servicio zap-completo, profile "completo").</summary>
    public string UrlCompleto { get; set; } = "http://zap-completo:8080";

    public string UrlDe(PerfilEscaneo perfil) => perfil == PerfilEscaneo.Completo ? UrlCompleto : Url;
}

/// <summary>
/// Escaneo con el perfil de esta instancia (Rápido o Completo, research R1/R2) sobre la API REST de SU ZAP
/// (cada carril tiene su instancia; Egida:Escaneo:Perfiles:{perfil} fija tiempos, política y spider AJAX):
/// 1) sesión nueva y contexto limitado al origen autorizado; 1b) login opcional (regla del replacer);
/// 2) visita de URLs semilla; 3) spider acotado; 3b) spider AJAX opcional; 4) espera del análisis pasivo;
/// 5) escaneo activo con la política del perfil y tiempo limitado; 6) lectura de alertas del origen;
/// 7) eliminación de la regla de sesión y del contexto (también ante error o tiempo excedido).
/// Las pruebas activas solo se permiten porque el objetivo está en la lista blanca (principio XII).
/// </summary>
public sealed class ClienteZap(HttpClient http, IOptions<OpcionesZap> opcionesZap,
    IOptions<OpcionesEscaneo> opcionesEscaneo, ILogger<ClienteZap> log, PerfilEscaneo perfil = PerfilEscaneo.Rapido)
    : IEscaner
{
    /// <summary>Política por defecto del perfil Rápido.</summary>
    public const string NombrePolitica = "egida-demo";

    /// <summary>Prefijo de las reglas del replacer que inyectan la sesión del objetivo.</summary>
    public const string PrefijoReglaSesion = "egida-sesion-";

    /// <summary>Navegador headless incluido en zaproxy/zap-stable 2.17 (Firefox ESR).</summary>
    public const string NavegadorAjax = "firefox-headless";

    /// <summary>Reglas por defecto del perfil Rápido (ver <see cref="OpcionesPerfilEscaneo.ReglasReducidas"/>).</summary>
    public static readonly IReadOnlyList<int> ReglasActivas = OpcionesPerfilEscaneo.RapidoPorDefecto().Reglas()!;

    public PerfilEscaneo Perfil => perfil;

    public async Task<IReadOnlyList<DatosHallazgo>> EscanearAsync(ObjetivoPermitido objetivo, string urlActivo,
        IReportadorProgresoEscaneo progreso, CancellationToken ct)
    {
        var origen = UrlNormalizada.Crear(objetivo.Url).Origen;
        var o = opcionesEscaneo.Value.Perfil(perfil);
        var contexto = $"egida-{Guid.NewGuid():N}";
        var avance = new Avance(this, progreso, origen);

        await avance.FaseAsync(FaseEscaneo.Preparacion, 0, ct);
        await LlamarAsync("core/action/newSession/", ct, ("overwrite", "true"));
        var contextoId = Cadena(await LlamarAsync("context/action/newContext/", ct, ("contextName", contexto)), "contextId");
        string? reglaSesion = null;
        var ajaxIniciado = false;
        try
        {
            // Alcance: solo el origen autorizado (segunda barrera además de la lista blanca, FR-013).
            await LlamarAsync("context/action/includeInContext/", ct,
                ("contextName", contexto), ("regex", RegexOrigen(origen)));
            await avance.FaseAsync(FaseEscaneo.Preparacion, 100, ct);

            if (objetivo.Autenticacion is { } autenticacion)
            {
                // Misma regla que PlanFases: sin configuración válida la fase InicioSesion está omitida.
                if (PlanFases.UsaInicioSesion(objetivo)) await avance.FaseAsync(FaseEscaneo.InicioSesion, 0, ct);
                reglaSesion = await AutenticarAsync(autenticacion, origen, contexto, ct);
            }

            var semillas = new[] { "/" }.Concat(objetivo.UrlsSemilla).ToList();
            for (var i = 0; i < semillas.Count; i++)
            {
                var ruta = semillas[i];
                await avance.FaseAsync(FaseEscaneo.UrlsSemilla, i * 100 / semillas.Count, ct);
                try
                {
                    await LlamarAsync("core/action/accessUrl/", ct, ("url", origen + ruta), ("followRedirects", "false"));
                }
                catch (HttpRequestException ex) when (ruta != "/")
                {
                    log.LogWarning("URL semilla no accesible {Ruta}: {Error}", ruta, ex.Message);
                }
            }

            await avance.FaseAsync(FaseEscaneo.Spider, 0, ct);
            var spider = Cadena(await LlamarAsync("spider/action/scan/", ct, ("url", origen), ("contextName", contexto),
                ("recurse", "true"), ("subtreeOnly", "true")), "scan");
            await EsperarAsync("spider/view/status/", spider, o.SegundosSpider, FaseEscaneo.Spider, avance, ct);
            await LlamarAsync("spider/action/stop/", ct, ("scanId", spider));
            await avance.UrlsAsync(FaseEscaneo.Spider, 100, true, ct);

            // El perfil puede desactivar el spider AJAX (Completo: el navegador headless no cabe en su memoria).
            if (PlanFases.UsaSpiderAjax(objetivo, o))
            {
                ajaxIniciado = true;
                await SpiderAjaxAsync(origen, contexto, o.SegundosSpiderAjax, avance, ct);
                ajaxIniciado = false;
                await avance.UrlsAsync(FaseEscaneo.SpiderAjax, 100, true, ct);
            }

            await EsperarPasivoAsync(o.SegundosPasivo, FaseEscaneo.AnalisisPasivo, avance, ct);

            if (o.EscaneoActivo)
            {
                await avance.FaseAsync(FaseEscaneo.EscaneoActivo, 0, ct);
                await PrepararPoliticaAsync(o, ct);
                var activo = Cadena(await LlamarAsync("ascan/action/scan/", ct, ("url", origen), ("recurse", "true"),
                    ("inScopeOnly", "false"), ("scanPolicyName", o.Politica), ("contextId", contextoId)), "scan");
                await EsperarAsync("ascan/view/status/", activo, o.SegundosEscaneoActivo, FaseEscaneo.EscaneoActivo,
                    avance, ct, PorcentajeSinEsperaPasiva);
                await LlamarAsync("ascan/action/stop/", ct, ("scanId", activo));
                await EsperarPasivoAsync(PlanFases.SegundosPasivoTrasActivo, FaseEscaneo.EscaneoActivo, avance, ct,
                    PorcentajeSinEsperaPasiva);
                await avance.UrlsAsync(FaseEscaneo.EscaneoActivo, 100, true, ct);
            }

            await avance.FaseAsync(FaseEscaneo.Normalizacion, 0, ct);
            var alertas = await LlamarAsync("core/view/alerts/", ct, ("baseurl", origen), ("start", "0"), ("count", "10000"));
            var hallazgos = NormalizadorAlertasZap.Normalizar(alertas.GetProperty("alerts"))
                .Where(h => h.UrlAfectada.StartsWith(origen, StringComparison.OrdinalIgnoreCase))
                .ToList();
            log.LogInformation("ZAP devolvió {Total} hallazgos para {Origen}", hallazgos.Count, origen);
            await avance.FaseAsync(FaseEscaneo.Normalizacion, 50, ct);
            return hallazgos;
        }
        finally
        {
            // Limpieza también ante error o tiempo excedido (FR-016): AJAX spider, regla de sesión y contexto.
            if (ajaxIniciado)
                await LimpiarAsync("ajaxSpider/action/stop/", "detener el spider AJAX");
            if (reglaSesion is not null)
                await LimpiarAsync("replacer/action/removeRule/", "eliminar la regla de sesión", ("description", reglaSesion));
            try
            {
                await LlamarAsync("context/action/removeContext/", CancellationToken.None, ("contextName", contexto));
            }
            catch (Exception ex)
            {
                log.LogWarning("No se pudo eliminar el contexto {Contexto}: {Error}", contexto, ex.Message);
            }
        }
    }

    /// <summary>
    /// Inicia sesión en el objetivo A TRAVÉS de ZAP (el Worker no tiene ruta de red al objetivo, R12) e inyecta
    /// el token o la cookie con una regla del replacer limitada al origen; así la usan spider, spider AJAX y
    /// escaneo activo. Devuelve la descripción de la regla, o null si no hubo sesión (el escaneo sigue sin
    /// autenticación). Nunca registra credenciales ni tokens.
    /// </summary>
    private async Task<string?> AutenticarAsync(AutenticacionObjetivo auth, string origen, string contexto, CancellationToken ct)
    {
        if (!auth.EstaCompleta || auth.ResolverUrlLogin(origen) is not { } urlLogin)
        {
            log.LogWarning("Autenticación de {Origen} incompleta o con UrlLogin fuera del origen; se escanea sin sesión", origen);
            return null;
        }

        string? descripcion = null;
        try
        {
            // Primero las exclusiones (logout, cambio de contraseña): si no se pueden aplicar, no se usa sesión.
            foreach (var ruta in auth.RutasExcluidas.Where(r => !string.IsNullOrWhiteSpace(r)))
            {
                var regex = Regex.Escape(origen) + ruta.Trim();
                _ = new Regex(regex); // lanza ArgumentException si la regex configurada no es válida
                await LlamarAsync("context/action/excludeFromContext/", ct, ("contextName", contexto), ("regex", regex));
            }

            await EliminarReglasHuerfanasAsync(ct);
            var (cabecera, valor) = await IniciarSesionAsync(auth, urlLogin, ct);

            descripcion = PrefijoReglaSesion + contexto;
            await EnviarAsync("replacer/action/addRule/", true, ct, ("description", descripcion), ("enabled", "true"),
                ("matchType", "REQ_HEADER"), ("matchRegex", "false"), ("matchString", cabecera), ("replacement", valor),
                ("initiators", ""), ("url", RegexOrigen(origen)));
            log.LogInformation("Sesión iniciada en {Origen} ({Tipo}); el escaneo será autenticado", origen, auth.Tipo);
            return descripcion;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Solo se registra el motivo controlado o el tipo de error: los mensajes de ZAP podrían reflejar la solicitud.
            log.LogWarning("No se pudo iniciar sesión en {Origen} ({Motivo}); el escaneo continúa SIN autenticación",
                origen, ex is FalloLogin ? ex.Message : ex.GetType().Name);
            if (descripcion is not null)
                await LimpiarAsync("replacer/action/removeRule/", "eliminar la regla de sesión", ("description", descripcion));
            return null;
        }
    }

    /// <summary>Envía el POST de login con core/action/sendRequest y extrae la cabecera de sesión.</summary>
    private async Task<(string Cabecera, string Valor)> IniciarSesionAsync(AutenticacionObjetivo auth, string urlLogin,
        CancellationToken ct)
    {
        var tipo = auth.TipoContenido.Trim();
        if (tipo.Length == 0 || !EsValorCabeceraSeguro(tipo)) throw new FalloLogin("TipoContenido no válido");
        var json = tipo.Contains("json", StringComparison.OrdinalIgnoreCase);
        var cuerpo = Regex.Replace(auth.CuerpoLogin, @"\{(usuario|contrasena)\}", m =>
        {
            var v = m.Groups[1].Value == "usuario" ? auth.Usuario : auth.Contrasena;
            return json ? JsonEncodedText.Encode(v).ToString() : Uri.EscapeDataString(v);
        });
        var solicitud = $"POST {urlLogin} HTTP/1.1\r\nHost: {new Uri(urlLogin).Authority}\r\nContent-Type: {tipo}\r\n" +
                        $"Accept: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(cuerpo)}\r\n\r\n{cuerpo}";

        // POST: la solicitud (con la contraseña) no viaja en la URL de la API de ZAP.
        var r = await EnviarAsync("core/action/sendRequest/", true, ct, ("request", solicitud), ("followRedirects", "false"));
        if (!r.TryGetProperty("sendRequest", out var mensajes) || mensajes.ValueKind != JsonValueKind.Array
            || mensajes.GetArrayLength() == 0)
            throw new FalloLogin("respuesta de ZAP sin mensaje");
        var mensaje = mensajes[mensajes.GetArrayLength() - 1];
        var cabeceras = mensaje.TryGetProperty("responseHeader", out var h) ? h.GetString() ?? "" : "";
        var estado = CodigoEstado(cabeceras);
        if (estado is < 200 or >= 400) throw new FalloLogin($"el login respondió HTTP {estado}");

        if (auth.Tipo == TipoAutenticacion.Cookie)
        {
            var cookies = cabeceras.Split("\r\n")
                .Where(l => l.StartsWith("Set-Cookie:", StringComparison.OrdinalIgnoreCase))
                .Select(l => l["Set-Cookie:".Length..].Split(';')[0].Trim())
                .Where(c => c.Contains('=') && (auth.NombreCookie.Length == 0
                    || c[..c.IndexOf('=')].Equals(auth.NombreCookie, StringComparison.Ordinal)))
                .ToList();
            var valor = string.Join("; ", cookies);
            if (valor.Length == 0 || !EsValorCabeceraSeguro(valor)) throw new FalloLogin("el login no devolvió cookie de sesión");
            return ("Cookie", valor);
        }

        var token = ExtraerToken(mensaje.TryGetProperty("responseBody", out var b) ? b.GetString() : null, auth.RutaToken);
        if (string.IsNullOrEmpty(token) || !EsValorCabeceraSeguro(token)) throw new FalloLogin("el login no devolvió token");
        return ("Authorization", "Bearer " + token);
    }

    private static string? ExtraerToken(string? cuerpo, string ruta)
    {
        if (string.IsNullOrWhiteSpace(cuerpo)) return null;
        try
        {
            using var doc = JsonDocument.Parse(cuerpo);
            var actual = doc.RootElement;
            foreach (var parte in ruta.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (actual.ValueKind != JsonValueKind.Object || !actual.TryGetProperty(parte, out actual)) return null;
            return actual.ValueKind == JsonValueKind.String ? actual.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int CodigoEstado(string cabeceras)
    {
        var partes = cabeceras.Split("\r\n")[0].Split(' ');
        return partes.Length > 1 && int.TryParse(partes[1], out var c) ? c : 0;
    }

    private static bool EsValorCabeceraSeguro(string v) => v.Length <= 8192 && !v.Any(char.IsControl);

    /// <summary>Quita reglas de sesión de escaneos anteriores que no se pudieron limpiar (p. ej. caída del Worker).</summary>
    private async Task EliminarReglasHuerfanasAsync(CancellationToken ct)
    {
        var reglas = await LlamarAsync("replacer/view/rules/", ct);
        if (!reglas.TryGetProperty("rules", out var lista) || lista.ValueKind != JsonValueKind.Array) return;
        foreach (var regla in lista.EnumerateArray())
            if (regla.TryGetProperty("description", out var d) && d.GetString() is { } desc
                && desc.StartsWith(PrefijoReglaSesion, StringComparison.Ordinal))
                await LlamarAsync("replacer/action/removeRule/", ct, ("description", desc));
    }

    /// <summary>
    /// Spider AJAX con el navegador headless de zap-stable (firefox-headless), una sola ventana y limitado al
    /// contexto. Se detiene al vencer el tiempo. La sesión llega por la regla del replacer (cabecera); la SPA no
    /// ve el token en localStorage, así que su interfaz navega como usuario anónimo.
    /// </summary>
    private async Task SpiderAjaxAsync(string origen, string contexto, int segundosMax, Avance avance, CancellationToken ct)
    {
        await avance.FaseAsync(FaseEscaneo.SpiderAjax, 0, ct);
        await LlamarAsync("ajaxSpider/action/setOptionBrowserId/", ct, ("String", NavegadorAjax));
        await LlamarAsync("ajaxSpider/action/setOptionNumberOfBrowsers/", ct, ("Integer", "1"));
        await LlamarAsync("ajaxSpider/action/setOptionMaxDuration/", ct,
            ("Integer", Math.Max(1, (segundosMax + 59) / 60).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        await LlamarAsync("ajaxSpider/action/scan/", ct, ("url", origen), ("contextName", contexto), ("subtreeOnly", "true"));

        var inicio = DateTimeOffset.UtcNow;
        var limite = inicio.AddSeconds(segundosMax);
        var termino = false;
        while (DateTimeOffset.UtcNow < limite)
        {
            if (Cadena(await LlamarAsync("ajaxSpider/view/status/", ct), "status") != "running")
            {
                termino = true;
                break;
            }
            // Progreso por tiempo (el spider AJAX no expone porcentaje) y resultados del navegador como URLs.
            var resultados = Entero(await IntentarAsync("ajaxSpider/view/numberOfResults/", ct), "numberOfResults");
            await avance.ReportarAsync(FaseEscaneo.SpiderAjax, PorcentajeTiempo(inicio, segundosMax), resultados, ct);
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
        if (!termino)
            log.LogInformation("Se alcanzó el tiempo máximo del spider AJAX ({Segundos} s); se detiene", segundosMax);
        await LlamarAsync("ajaxSpider/action/stop/", ct);
    }

    private async Task LimpiarAsync(string ruta, string accion, params (string Clave, string Valor)[] parametros)
    {
        try
        {
            await LlamarAsync(ruta, CancellationToken.None, parametros);
        }
        catch (Exception ex)
        {
            log.LogWarning("No se pudo {Accion}: {Error}", accion, ex.Message);
        }
    }

    private static string RegexOrigen(string origen) => Regex.Escape(origen) + "(/.*)?";

    /// <summary>Fallo de login con un motivo seguro para el log (sin credenciales ni tokens).</summary>
    private sealed class FalloLogin(string motivo) : Exception(motivo);

    /// <summary>Crea (si falta) la política del perfil y activa sus reglas: la lista configurada o todas.</summary>
    private async Task PrepararPoliticaAsync(OpcionesPerfilEscaneo o, CancellationToken ct)
    {
        var nombres = await LlamarAsync("ascan/view/scanPolicyNames/", ct);
        var existe = nombres.GetProperty("scanPolicyNames").EnumerateArray().Any(n => n.GetString() == o.Politica);
        if (!existe)
            await LlamarAsync("ascan/action/addScanPolicy/", ct, ("scanPolicyName", o.Politica),
                ("alertThreshold", "MEDIUM"), ("attackStrength", o.IntensidadAtaque));
        if (o.Reglas() is { } reglas)
        {
            await LlamarAsync("ascan/action/disableAllScanners/", ct, ("scanPolicyName", o.Politica));
            await LlamarAsync("ascan/action/enableScanners/", ct, ("ids", string.Join(',', reglas)),
                ("scanPolicyName", o.Politica));
        }
        else
        {
            await LlamarAsync("ascan/action/enableAllScanners/", ct, ("scanPolicyName", o.Politica));
        }
        if (o.Excluidas() is { Count: > 0 } excluidas)
            await LlamarAsync("ascan/action/disableScanners/", ct, ("ids", string.Join(',', excluidas)),
                ("scanPolicyName", o.Politica));
    }

    /// <summary>
    /// Espera un escaneo de ZAP (spider o activo) hasta el 100 % o el tiempo máximo. El avance de la fase es el
    /// mayor entre el % que informa ZAP y el % de tiempo consumido (la fase acaba con lo que ocurra primero).
    /// </summary>
    private async Task EsperarAsync(string vista, string scanId, int segundosMax, FaseEscaneo fase, Avance avance,
        CancellationToken ct, Func<int, int>? escala = null)
    {
        var inicio = DateTimeOffset.UtcNow;
        var limite = inicio.AddSeconds(segundosMax);
        while (DateTimeOffset.UtcNow < limite)
        {
            var estado = Cadena(await LlamarAsync(vista, ct, ("scanId", scanId)), "status");
            var porcentaje = int.TryParse(estado, out var p) ? Math.Clamp(p, 0, 100) : 0;
            var avanceFase = Math.Max(porcentaje, PorcentajeTiempo(inicio, segundosMax));
            await avance.UrlsAsync(fase, escala?.Invoke(avanceFase) ?? avanceFase, false, ct);
            if (estado == "100") return;
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
        }
        log.LogInformation("Se alcanzó el tiempo máximo de {Vista} ({Segundos} s); se detiene", vista, segundosMax);
    }

    /// <summary>
    /// Espera a que el análisis pasivo vacíe su cola (pscan/view/recordsToScan). Avance: registros ya analizados
    /// respecto a los que había al empezar, o el tiempo consumido si es mayor.
    /// </summary>
    private async Task EsperarPasivoAsync(int segundosMax, FaseEscaneo fase, Avance avance, CancellationToken ct,
        Func<int, int>? escala = null)
    {
        var inicio = DateTimeOffset.UtcNow;
        var limite = inicio.AddSeconds(segundosMax);
        int? inicial = null;
        while (DateTimeOffset.UtcNow < limite)
        {
            var texto = Cadena(await LlamarAsync("pscan/view/recordsToScan/", ct), "recordsToScan");
            var pendientes = int.TryParse(texto, out var n) ? Math.Max(0, n) : 0;
            inicial ??= Math.Max(1, pendientes);
            var porRegistros = pendientes == 0 ? 100 : (inicial.Value - Math.Min(pendientes, inicial.Value)) * 100 / inicial.Value;
            var avanceFase = Math.Max(porRegistros, PorcentajeTiempo(inicio, segundosMax));
            await avance.ReportarAsync(fase, escala?.Invoke(avanceFase) ?? avanceFase, null, ct);
            if (pendientes == 0) return;
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
        }
    }

    /// <summary>
    /// En la fase EscaneoActivo el escaneo de ZAP es el 0–90 % y la espera pasiva posterior el 90–100 %.
    /// </summary>
    private static int PorcentajeSinEsperaPasiva(int p) => p * 90 / 100;

    private static int PorcentajeTiempo(DateTimeOffset inicio, int segundosMax) =>
        segundosMax <= 0 ? 100 : Math.Clamp((int)((DateTimeOffset.UtcNow - inicio).TotalSeconds * 100 / segundosMax), 0, 100);

    /// <summary>Consulta informativa: devuelve null ante cualquier error (no debe interrumpir el escaneo).</summary>
    private async Task<JsonElement?> IntentarAsync(string ruta, CancellationToken ct, params (string Clave, string Valor)[] parametros)
    {
        try
        {
            return await LlamarAsync(ruta, ct, parametros);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            return null;
        }
    }

    private static int? Entero(JsonElement? e, string propiedad) =>
        e is { ValueKind: JsonValueKind.Object } v && v.TryGetProperty(propiedad, out var p)
        && int.TryParse(p.ToString(), out var n) ? n : null;

    /// <summary>
    /// Avance de un escaneo: reenvía las fases al reportador y cuenta las URLs conocidas del origen
    /// (core/view/urls con baseurl; ZAP 2.17 no tiene numberOfUrls) como máximo cada <see cref="IntervaloUrls"/>.
    /// </summary>
    private sealed class Avance(ClienteZap zap, IReportadorProgresoEscaneo progreso, string origen)
    {
        public static readonly TimeSpan IntervaloUrls = TimeSpan.FromSeconds(6);
        private DateTimeOffset _ultimoConteo = DateTimeOffset.MinValue;

        public Task FaseAsync(FaseEscaneo fase, int progresoFase, CancellationToken ct) =>
            progreso.ReportarAsync(fase, progresoFase, null, ct);

        public Task ReportarAsync(FaseEscaneo fase, int progresoFase, int? urls, CancellationToken ct) =>
            progreso.ReportarAsync(fase, progresoFase, urls, ct);

        /// <summary>Reporta el avance con el número de URLs del árbol de sitios (si toca contarlas).</summary>
        public async Task UrlsAsync(FaseEscaneo fase, int progresoFase, bool forzarConteo, CancellationToken ct)
        {
            int? urls = null;
            if (forzarConteo || DateTimeOffset.UtcNow - _ultimoConteo >= IntervaloUrls)
            {
                _ultimoConteo = DateTimeOffset.UtcNow;
                var r = await zap.IntentarAsync("core/view/urls/", ct, ("baseurl", origen));
                if (r is { ValueKind: JsonValueKind.Object } v && v.TryGetProperty("urls", out var lista)
                    && lista.ValueKind == JsonValueKind.Array)
                    urls = lista.GetArrayLength();
            }
            await progreso.ReportarAsync(fase, progresoFase, urls, ct);
        }
    }

    private Task<JsonElement> LlamarAsync(string ruta, CancellationToken ct, params (string Clave, string Valor)[] parametros) =>
        EnviarAsync(ruta, false, ct, parametros);

    /// <summary>Llama a la API de ZAP; con post=true los parámetros van en el cuerpo (secretos fuera de la URL).</summary>
    private async Task<JsonElement> EnviarAsync(string ruta, bool post, CancellationToken ct,
        params (string Clave, string Valor)[] parametros)
    {
        var todos = parametros.Append(("apikey", opcionesZap.Value.ClaveApi)).ToList();
        using var respuesta = post
            ? await http.PostAsync($"JSON/{ruta}",
                new FormUrlEncodedContent(todos.Select(p => new KeyValuePair<string, string>(p.Item1, p.Item2))), ct)
            : await http.GetAsync($"JSON/{ruta}?" + string.Join('&',
                todos.Select(p => $"{Uri.EscapeDataString(p.Item1)}={Uri.EscapeDataString(p.Item2)}")), ct);
        var cuerpo = await respuesta.Content.ReadAsStringAsync(ct);
        if (!respuesta.IsSuccessStatusCode)
            throw new HttpRequestException($"ZAP respondió {(int)respuesta.StatusCode} en {ruta}: {Recortar(cuerpo)}");
        using var doc = JsonDocument.Parse(cuerpo);
        return doc.RootElement.Clone();
    }

    private static string Cadena(JsonElement e, string propiedad) =>
        e.TryGetProperty(propiedad, out var v) ? v.ToString() : throw new HttpRequestException($"Respuesta de ZAP sin '{propiedad}'.");

    private static string Recortar(string s) => s.Length <= 200 ? s : s[..200];
}
