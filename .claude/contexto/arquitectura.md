Actualizado: 2026-12-07 (rama dev; incremental sobre b43f813: progreso por fases del escaneo, despliegue demo con Cloudflare Tunnel y proxies confiables; antes 2971f54: módulos de gestión)

# ÉGIDA - contexto de arquitectura (para escribir pruebas y CI)

Prototipo de escaneo DAST: el Cliente registra activos (URL de la lista blanca), solicita escaneos; el Worker los ejecuta con OWASP ZAP, clasifica OWASP 2025, analiza con IA (FastAPI/scikit-learn), genera alertas (>=1 hallazgo Alto) y las envía por SMTP; la web (React) muestra todo con SignalR en tiempo real. BD: PostgreSQL 17.

NOTA: el código está CONSOLIDADO (un `Endpoints.cs`, un `ServicioX.cs` por módulo, `Infrastructure/Comun/Servicios.cs`); NO sigue las rutas de `specs/001-prototipo-demostrable/tasks.md`. Idioma del código: español.

## 1. Proyectos .NET 10 (`Egida.slnx`, `Directory.Build.props`: net10.0, Nullable, ImplicitUsings, TreatWarningsAsErrors=true, NoWarn CS1591)
| Proyecto | Referencia a | Paquetes clave |
|---|---|---|
| src/Egida.Domain | - | ninguno |
| src/Egida.Application | Domain | EF Core 10.0.14 (abstracciones), Logging/Options/DI Abstractions |
| src/Egida.Infrastructure | Application | Npgsql.EFCore.PostgreSQL 10.0.3, EFCore.NamingConventions (snake_case), MailKit 4.18.2, Http.Resilience, Identity.Core (hasher), System.IdentityModel.Tokens.Jwt, **QuestPDF 2026.9.2** (licencia Community) |
| src/Egida.Api (Web SDK) | Application, Infrastructure | JwtBearer, OpenApi, EFCore.Design |
| src/Egida.Worker (Worker SDK) | Application, Infrastructure | Microsoft.Extensions.Hosting |
| tests/Egida.Domain.Tests | Domain | xunit 2.9.3, coverlet |
| tests/Egida.Application.Tests | Application | xunit, EFCore.InMemory 10.0.14 |
| tests/Egida.Api.Tests | Api | xunit, Mvc.Testing, SignalR.Client, Testcontainers.PostgreSql 4.16.0 |

Compilar/probar: `dotnet build Egida.slnx`; `dotnet test Egida.slnx`. No existe `.github/` ni pipeline CI. Application.Tests NO referencia Infrastructure (solo dobles en memoria). Api.Tests tiene solo el .csproj (sin .cs).

## 2. Dominio (src/Egida.Domain) - entidades con setters privados, ctor público + ctor privado para EF
Errores: `ExcepcionDominio(string codigo, string mensaje)` -> API 400 con `codigo`.
- `UrlNormalizada` (record): `static bool TryCrear(string?, out UrlNormalizada?)`, `static Crear(string?)` (lanza `validacion`), `Valor`, `Origen` (esquema://host[:puerto]). Solo http/https, <=2048, host minúsculas, sin puerto por defecto, sin fragmento, sin barra final.
- `Activo(string nombre, UrlNormalizada url, Guid propietarioId, DateTimeOffset ahora)`: nombre 1..100 (trim) si no `validacion`; Id = Guid.CreateVersion7().
- `Escaneo(Guid activoId, Guid solicitadoPorId, DateTimeOffset ahora, PerfilEscaneo perfil = Rapido)` estado Pendiente (valida `Enum.IsDefined(perfil)`, propiedad `Perfil`); enum `PerfilEscaneo` {Rapido, Completo}; `Iniciar(ahora)` (solo desde Pendiente), `Terminar(int total, ahora)` (solo EnCurso), `Fallar(string motivo, ahora)` (no final, motivo obligatorio, recorta a 500), `EsFinal`. Progreso por fases: `FaseActual`, `ProgresoFase` (0-100), `ProgresoGlobal` (int, monótono, 100 solo al terminar), `UrlsDescubiertas`, `FaseIniciadaEn`, `FaseFallo`, `FasesOmitidas` (CSV); `PlanificarFases(omitidas)` (solo EnCurso; solo opcionales) y `RegistrarProgreso(fase, progresoFase, progresoGlobal, urls, ahora)->bool` (solo EnCurso; fase no retrocede ni entra en omitida; global tope 99). `Terminar` pone global 100 y limpia fase; `Fallar` guarda `FaseFallo`. Violación -> `transicion_invalida`.
- `FaseEscaneo` (Domain/Escaneos/FaseEscaneo.cs) enum en orden real: Preparacion, InicioSesion, UrlsSemilla, Spider, SpiderAjax, AnalisisPasivo, EscaneoActivo, Normalizacion, AnalisisIA; `EstadoFase` {Pendiente, EnCurso, Completada, Omitida, Fallida}; `FasesEscaneo` (`Orden`, `EsOpcional` = InicioSesion/SpiderAjax/EscaneoActivo, `Etiqueta`, `Serializar/Leer`, `Estados(Escaneo)`). Enum `EstadoEscaneo` {Pendiente, EnCurso, Terminado, Fallido}; `MotivosFallo` (PerfilNoDisponible, TiempoExcedido, Interrumpido, ObjetivoNoDisponible, ObjetivoNoAutorizado).
- `Hallazgo(Guid escaneoId, DatosHallazgo datos)`: exige Severidad, Categoria (CategoriaOwasp), Nombre, UrlAfectada, Recomendacion, ConfianzaEscaner 1..3 (`hallazgo_incompleto`); recorta Nombre 300, Url 2048, Evidencia 2000, Parametro 300; `EstadoIA`=Pendiente. `RegistrarAnalisisIA(PrioridadIA, decimal prob, string justificacion, string? version, ahora)` (prob 0..1, justificación obligatoria, redondea a 4 dec., `ia_invalida`), `RegistrarFalloIA()`, `EsPosibleFalsoPositivo` (prob >= `UmbralFalsoPositivo` 0.5). Enums: `Severidad` {Informativa=0,Baja,Media,Alta=3}, `PrioridadIA` {Baja=1,Media,Alta}, `EstadoAnalisisIA` {Pendiente, Analizado}.
- `Alerta(Guid escaneoId, Guid destinatarioId, string correoDestino, int totalAltas, int totalPosiblesFp, string resumen, ahora)`: totalAltas>=1 (`alerta_invalida`); `RegistrarEnvioExitoso(ahora)`, `RegistrarFalloEnvio(string error, ahora)`, `OmitirEnvio()` (solo desde Pendiente, si no `transicion_invalida`); `MaxIntentos`=3, `Esperas` 10s/30s/90s; `EstadoEnvio` {Pendiente, Enviado, Fallido, Omitido}.
- `Usuario(string nombre, string correo, Rol rol, ahora)`: `Rol` {Cliente, Administrador}; correo normalizado a minúsculas; `EstaActivo` (columna `activo`) y `RecibirAlertasCorreo` (ambos true por defecto); `CambiarCorreo`, `CambiarNombre`, `CambiarRol`, `Activar/Desactivar`, `CambiarPreferenciaAlertas(bool)`, `Desbloquear()`, `EstablecerHash`, `EstaBloqueado(ahora)`, `RegistrarLoginFallido(ahora)` (true si bloquea; `MaxFallos`=5, `DuracionBloqueo`=15 min), `RegistrarLoginExitoso()`.
- `PoliticaContrasenas` (Domain/Usuarios): 12–128 caracteres, mayúscula, minúscula y dígito; `Incumplimientos(string?)`, `Cumple`.
- `RegistroAuditoria(fecha, usuarioId, accion, resultado, ...)`; constantes `AccionesAuditoria` (LoginExitoso/Fallido, CuentaBloqueada, ActivoRegistrado, EscaneoSolicitado[PorAdmin], ResultadoEscaneoConsultado, AccesoDenegado, ReporteExportado, UsuarioCreado/Editado/Activado/Desactivado, ContrasenaRestablecida, ContrasenaCambiada, PerfilActualizado, PreferenciasActualizadas; lista `Todas`), `ResultadosAuditoria` (Exito/Fallo/Denegado; `Todos`).
- Clasificación: `MapeadorOwasp.Mapear(IEnumerable<string>? etiquetas, int? cweId) -> CategoriaOwasp(Codigo, Nombre, Origen)` (prioridad: etiqueta 2025 > 2021 traducida > tabla CWE > "A02" por defecto), `RecomendacionPara(CategoriaOwasp)`; tablas `CategoriasOwasp2025`, `TablaOwasp2021a2025`, `TablaCweOwasp2025`, `RecomendacionesPorCategoria`. `OrigenCategoriaOwasp` enum.

## 3. Aplicación (src/Egida.Application)
`Comun/ErrorAplicacion(TipoError tipo, string codigo, string mensaje, IDictionary<string,string[]>? errores)`: `TipoError` {Validacion, NoAutorizado, Prohibido, NoEncontrado, Conflicto}; fábricas `NoEncontrado(recurso)`, `Validacion(campo, mensaje)`. No hay clase `Resultado`: los casos de uso lanzan excepciones.
`Comun/Consultas.cs`: `FiltroAlcance` (`ActivosVisibles/EscaneosVisibles/AlertasVisibles(this IEgidaDbContext, IUsuarioActual)`: Cliente solo lo suyo, Admin todo; `VerificarEscaneoVisibleAsync(usuario, reloj, id)` -> NoEncontrado y audita AccesoDenegado si es ajeno) y `Consultas.Proyectar*`/`AHallazgoDto`. `Comun/Contratos.cs`: DTO (records; camelCase).
Abstracciones (`Abstracciones/Abstracciones.cs`): `IReloj{Ahora}`; `IEgidaDbContext` (DbSet Usuarios/Activos/Escaneos/Hallazgos/Alertas/RegistrosAuditoria + SaveChangesAsync); `IUsuarioActual{Id,Rol,EsAdministrador,IpOrigen}`; `IHasherContrasenas{Hash,Verificar}`; `IGeneradorTokens.Generar(Usuario)->(Token,ExpiraEn)`; `IListaBlancaObjetivos{Objetivos, Buscar(UrlNormalizada)}`; `IColaEscaneos{TomarSiguienteAsync(PerfilEscaneo, ct), MarcarInterrumpidosAsync, FallarPendientesAsync(perfil, motivo, ct)}`; `IEscaner{Perfil, EscanearAsync(ObjetivoPermitido, string urlActivo, IReportadorProgresoEscaneo progreso, ct)->IReadOnlyList<DatosHallazgo>`; `IReportadorProgresoEscaneo.ReportarAsync(fase, progresoFase?, urlsDescubiertas?, ct)` (nunca lanza salvo cancelación) y `SinProgreso.Instancia`; `IAnalizadorIA{AnalizarAsync(escaneoId, hallazgos, ct)->RespuestaIA?, DisponibleAsync}` (+ records `ResultadoIA`, `RespuestaIA`); `IEnviadorCorreo.EnviarAsync(MensajeCorreo, ct)`; `IPublicadorEventos.PublicarAsync(tipo, propietarioId, datos, ct)`; `IEstadoSesiones.Invalidar(usuarioId)` (implementado en la API por `VerificadorSesiones`); `TiposEvento` (EscaneoActualizado, HallazgosAnalizados, AlertaCreada, AlertaEnvioActualizado, **ProgresoEscaneo**).
Servicios (todos scoped, ctor con primarios; DI en `Application/DependencyInjection.cs`: `AgregarAplicacion()` y `AgregarCasosUsoWorker()`):
- `ServicioAutenticacion`: `IniciarSesionAsync(correo, contrasena, ip, ct)->RespuestaLogin` (mensaje genérico "Correo o contraseña incorrectos"; audita; bloqueo 5 fallos), `ObtenerAsync(Guid id)->UsuarioDto`, `static ADto`.
- `ServicioActivos`: `ObjetivosPermitidos()`, `ListarAsync`, `ObtenerAsync(id)`, `ObtenerVisibleAsync(id)->Activo` (NoEncontrado si no visible), `RegistrarAsync(nombre,url)` (Admin -> Prohibido `prohibido`; URL fuera de lista blanca -> Validacion `objetivo_no_autorizado`; duplicado por propietario+URL -> Conflicto `activo_duplicado`).
- `ServicioEscaneos`: `SolicitarAsync(activoId, string? perfil, ct)->EscaneoSolicitadoDto` (perfil vacío = Rapido; Completo no habilitado -> Validacion `perfil_no_disponible`; valida lista blanca; Conflicto `escaneo_en_curso` si hay Pendiente/EnCurso, también por índice único parcial -> DbUpdateException; audita; publica evento), `ListarAsync(activoId?, limite?)` (clamp 1..100, def. 20), `ObtenerAsync(id)`, `HallazgosAsync(id, severidad?, orden?)`, `Perfiles()->PerfilEscaneoDto(Perfil, Disponible, TiempoMaximoMinutos)[]`, `static LeerPerfil`, `static Ordenar`. Los DTO de escaneo exponen `Perfil` (string).
- `ServicioAlertas.ListarAsync(IUsuarioActual, limite?)`; `GeneradorAlertas.CrearSiCorrespondeAsync(escaneo, activo, hallazgos, ...)->Alerta?`; `ConstructorCorreoAlerta.Construir(alerta, activo, escaneo, ...)->MensajeCorreo`; `ServicioEnvioAlertas.EnviarPendientesAsync(ct)->int`; `OpcionesAlertas` (sección "Egida", `UrlPublica`).
- `ServicioDashboard.ObtenerAsync()->DashboardDto` (`Recientes`=5).
- `Auditoria/ServicioAuditoria.ListarAsync(FiltroAuditoria)->PaginaDto<RegistroAuditoriaDto>` (Cliente: `usuario_id`=él; LEFT JOIN usuarios; tamaño 1..100 def. 20; acción/resultado validados; fechas a UTC por Npgsql).
- `Metricas/ServicioMetricas.ObtenerAsync(desde, hasta)->MetricasDto` (escaneos visibles solicitados en el rango; hallazgos de Terminados; 10 categorías A01–A10; evolución últimos 50; duración por perfil en memoria; FP = prob >= 0.5 sobre analizados).
- `Reportes/ServicioReportes.GenerarAsync(id, formato)->ArchivoReporte` (solo Terminado -> 409 `escaneo_no_terminado`; audita `ReporteExportado`); `GeneradorCsvReporte` (BOM, `;`, CRLF, `Celda()` neutraliza `= + - @ \t \r`); `IGeneradorPdfReporte`; `Sanear()` para el nombre de archivo.
- `Usuarios/ServicioUsuarios` (solo Admin, además del rol del endpoint): `ListarAsync(rol, activo, busqueda)`, `CrearAsync`, `EditarAsync`, `CambiarEstadoAsync`, `RestablecerContrasenaAsync`; 409 `correo_duplicado`, `operacion_sobre_si_mismo`, `ultimo_administrador` (rechazos auditados Denegado); invalida `IEstadoSesiones` al cambiar estado o rol. Sin transacción serializable: dos admins desactivándose a la vez podrían dejar 0 (riesgo aceptado).
- `Configuracion/ServicioPerfil.cs`: `ServicioPerfil` (Obtener/Actualizar nombre y `RecibirAlertasCorreo`, `CambiarContrasenaAsync` con `contrasena_actual_incorrecta`) y `ServicioConfiguracion.ObtenerEscaneo()` (solo Admin; sin credenciales: `autenticado` = login con tipo + URL configurado).
- `ServicioAutenticacion`: cuenta inactiva -> mismo `credenciales_invalidas`, auditado LoginFallido/Denegado (recurso `auth/login (cuenta desactivada)`).
- Alertas: `GeneradorAlertas` marca `Omitido` si el propietario no recibe correo; `ServicioEnvioAlertas` re-verifica la preferencia antes de enviar.
- Worker: `EjecutorEscaneos.EjecutarAsync(escaneoId, ct)` (Iniciar -> relee lista blanca -> `PlanFases.Crear` + `PlanificarFases` + `ReportadorProgresoEscaneo` (Preparacion forzada) -> escáner con timeout `TiempoMaximoMinutos` y reportador -> Normalizacion 100 -> crea Hallazgos -> Terminar -> fase AnalisisIA forzada -> IA -> alerta; fallo de IA/correo nunca falla el escaneo; el motivo de fallo lleva sufijo `(fase: <etiqueta>)` vía `MotivoConFase`, máx. 500; el evento EscaneoActualizado ahora incluye `activo`, `totalAltas`, `faseFallo`), `ServicioAnalisisIA.AnalizarAsync(escaneoId, hallazgos, ct)->(Analizados, Pendientes)` (lotes `TamanoLote`=200) y `ReintentarPendientesAsync(ct)->int`.
- `Escaneos/ProgresoEscaneo.cs`: `PlanFases.Crear(objetivo, perfil)` (omite InicioSesion si no hay login completo y dentro del origen, SpiderAjax si objetivo+perfil no lo usan, EscaneoActivo si el perfil no lo hace; pesos en segundos típicos: Preparacion 3, InicioSesion 3, 2 por semilla, tiempos del perfil, Normalizacion 3, IA 5, +15 s pasivo tras activo; `Global(fase, progresoFase)` 0-99; `UsaInicioSesion`/`UsaSpiderAjax` compartidos con ClienteZap). `ReportadorProgresoEscaneo(db, escaneo, propietarioId, plan, eventos, reloj, log)`: persiste en la fila del escaneo y publica `ProgresoEscaneo` con **throttling de 2 s** (`IntervaloMinimo`) por escaneo y solo si hubo cambio; `ForzarAsync` lo salta (inicio y paso a IA); errores solo se loguean. `Consultas.AProgresoDto` -> `ProgresoEscaneoDto(Fase, FaseEtiqueta, ProgresoFase, ProgresoGlobal, UrlsDescubiertas, FaseIniciadaEn, FaseFallo, FaseFalloEtiqueta, Fases[FaseProgresoDto{Clave, Etiqueta, Estado: pendiente|en_curso|completada|omitida|fallida}])`; `EscaneoDto` expone `Progreso`.
- `OpcionesEscaneo` (`Escaneos/OpcionesEscaneo.cs`, sección "Egida:Escaneo"): `Objetivos` (List<ObjetivoPermitido{Url,Nombre,UrlsSemilla,UsarSpiderAjax,Autenticacion?}>), `Perfiles` (`OpcionesPerfiles{Rapido,Completo}`), `Perfil(p)`, `Disponible(p)` (Rapido siempre; Completo solo si `Perfiles:Completo:Habilitado`). Los tiempos ya no están en la raíz sino por perfil.
- `OpcionesPerfilEscaneo`: `Habilitado`, `Politica`="egida-demo", `ReglasActivas` (IDs o "todas"; Rapido = `ReglasReducidas`, 10 reglas), `ReglasExcluidas` (Completo excluye 40026 DOM XSS), `IntensidadAtaque`=LOW, `SpiderAjax`, `TiempoMaximoMinutos`=15, `SegundosSpider|SegundosSpiderAjax|SegundosEscaneoActivo|SegundosPasivo`, `EscaneoActivo`.
- `AutenticacionObjetivo` (por objetivo): `Tipo` {TokenBearer, Cookie}, `UrlLogin` (ruta relativa; `ResolverUrlLogin(origen)` rechaza `//`, backslash, absolutas y otro origen), `CuerpoLogin` (plantilla `{usuario}`/`{contrasena}`), `TipoContenido`, `RutaToken`, `NombreCookie`, `Usuario`, `Contrasena` (por env, no se loguean), `RutasExcluidas` (regex), `EstaCompleta`. Sin config completa se escanea sin sesión.

## 4. Infraestructura (src/Egida.Infrastructure)
- `Persistencia/EgidaDbContext` (snake_case; índices: Usuario.Correo único; Activo(PropietarioId,Url) único; Escaneo.ActivoId único parcial `estado IN ('Pendiente','EnCurso')` (requiere PostgreSQL real, InMemory no lo aplica); Alerta.EscaneoId único). Migraciones: `20261109022035_Inicial`, `20261207025817_PerfilEscaneo` (columna `perfil` en escaneos) `20261207040220_UsuariosActivoPreferencias` y **`20261208004451_ProgresoFasesEscaneo`** (columnas de `escaneos`: `fase_actual`, `fase_fallo` (varchar 30), `fase_iniciada_en`, `fases_omitidas` (varchar 200), `progreso_fase`, `progreso_global` NOT NULL DEFAULT 0, `urls_descubiertas`; las dos primeras migraciones tienen (`usuarios.activo`, `usuarios.recibir_alertas_correo`, DEFAULT true solo en la migración; el modelo no usa HasDefaultValue para que EF siempre envíe el bool). `SembradorUsuarios.SembrarAsync()`: crea admin/cliente demo (correos por defecto `admin@egida.test`, `cliente@egida.test`), lanza InvalidOperationException si falta contraseña semilla.
- `Comun/Servicios.cs`: `RelojSistema`, `HasherContrasenas` (Identity PasswordHasher), `OpcionesJwt` (sección "Jwt": Clave, Emisor="egida", Audiencia="egida-web", MinutosVigencia=30), `GeneradorJwt` (HS256, claims `sub`, `role`), `ListaBlancaObjetivosConfig`, `PublicadorEventosPostgres` (NOTIFY canal `egida_eventos`), `ColaEscaneosPostgres` (toma Pendiente más antiguo -> EnCurso; marca Interrumpido), `OpcionesCorreo` (sección "Correo": Host, Puerto, Seguridad, Usuario, Contrasena, Remitente, NombreRemitente), `EnviadorCorreoMailKit`.
- `Reportes/GeneradorPdfQuestPdf` (singleton; `Settings.License = Community` en el ctor estático; A4 horizontal, fuente Lato embebida por QuestPDF, sin dependencias de fuentes del sistema).
- `Zap/ClienteZap` (`OpcionesZap` sección "Zap": Url, UrlCompleto (def. `http://zap-completo:8080`), ClaveApi, `UrlDe(perfil)`; un ClienteZap por perfil; secuencia: sesión nueva + contexto limitado al origen, login opcional (token/cookie inyectado con una regla del `replacer` de ZAP limitada al origen, eliminada al final), semillas, spider, spider AJAX opcional (1 navegador; si objetivo y perfil lo permiten), escaneo activo con política/reglas del perfil, pasivo; reporta cada fase por la clase interna `Avance`: % de ZAP o % de tiempo, el mayor; spider AJAX por tiempo + `numberOfResults`; pasivo por `pscan/recordsToScan`; en EscaneoActivo el activo es 0-90 % y la espera pasiva 90-100 %; URLs conocidas vía `core/view/urls` cada 6 s; consultas informativas con `IntentarAsync` que no interrumpen) y `NormalizadorAlertasZap.Normalizar(JsonElement)` (estático, testeable con JSON). `IA/ClienteIA` (`OpcionesIA` sección "IA": Url; `static Validar(RespuestaAnalizar?, hallazgos)`; HttpClient con resiliencia: 10 s/intento, 2 reintentos, circuit breaker).
- `DependencyInjection`: `AgregarInfraestructura(config)` (exige `ConnectionStrings:Egida`; DbContext Npgsql, opciones Egida:Escaneo/Jwt/Egida, singletons reloj/hasher/tokens/lista blanca/publicador/cola, `SembradorUsuarios`) y `AgregarClientesExternos(config)` (solo Worker: ZAP, IA, SMTP). ZAP: `AgregarEscanerZap(perfil)` registra un HttpClient `zap-{Perfil}` y un `IEscaner` por carril: Rapido siempre; Completo solo si `CompletoHabilitado(config)`. `ColaEscaneosPostgres` filtra por perfil.

## 5. API (src/Egida.Api) - Minimal APIs en `Endpoints/Endpoints.cs`
Denegar por defecto (FallbackPolicy autenticado). Roles: C=Cliente, A=Administrador.
| Verbo | Ruta | Roles | Respuestas |
|---|---|---|---|
| GET | /salud | anónimo | 200 `{estado:"ok"}` |
| POST | /api/auth/login | anónimo, rate limit "login" 10/min por IP | 200 RespuestaLogin; 400 validacion; 401 credenciales (mensaje genérico/bloqueo); 429 |
| GET | /api/auth/yo | C,A | 200 UsuarioDto; 401 |
| GET | /api/objetivos-permitidos | C,A | 200 |
| GET | /api/activos | C,A | 200 (alcance por rol) |
| POST | /api/activos | solo C | 201 + Location; 400 validacion/objetivo_no_autorizado; 403 (A); 409 activo_duplicado |
| GET | /api/activos/{id:guid} | C,A | 200; 404 (incluye ajeno) |
| POST | /api/activos/{id}/escaneos | C,A | cuerpo opcional `{perfil}` (`SolicitudEscaneo`; vacío = Rapido); 202 + Location; 400 objetivo_no_autorizado / perfil_no_disponible; 404; 409 escaneo_en_curso |
| GET | /api/escaneos/perfiles | C,A | 200 `[{perfil, disponible, tiempoMaximoMinutos}]` |
| GET | /api/escaneos?activoId&limite | C,A | 200 |
| GET | /api/escaneos/{id} | C,A | 200; 404 |
| GET | /api/escaneos/{id}/hallazgos?severidad&orden | C,A | 200; 404 |
| GET | /api/alertas?limite | C,A | 200 |
| GET | /api/dashboard | C,A | 200 DashboardDto |
| GET | /api/escaneos?estado= | C,A | filtro opcional por estado (400 si desconocido) |
| GET | /api/escaneos/{id}/reporte?formato=csv\|pdf | C (propio),A | 200 archivo (attachment, no-store, nosniff); 400; 404; 409 escaneo_no_terminado |
| GET | /api/auditoria?desde&hasta&accion&resultado&correo&pagina&tamano | C (propios),A | 200 PaginaDto; 400 |
| GET | /api/metricas?desde&hasta | C,A | 200 MetricasDto; 400 |
| GET/POST | /api/usuarios | solo A | lista con filtros / 201; 400; 409 correo_duplicado |
| PUT | /api/usuarios/{id}, /{id}/estado, /{id}/contrasena | solo A | 200/204; 400; 404; 409 operacion_sobre_si_mismo / ultimo_administrador |
| GET/PUT | /api/perfil; PUT /api/perfil/contrasena | C,A | contraseña con rate limit "login"; 400 contrasena_actual_incorrecta |
| GET | /api/configuracion/escaneo | solo A | 200 sin credenciales |
| GET | /openapi/v1.json (MapOpenApi) | anónimo, solo Development | 200 |
| WS | /hubs/notificaciones (SignalR) | autenticado (token en `?access_token=` solo bajo /hubs) | eventos EscaneoActualizado, HallazgosAnalizados, AlertaCreada, AlertaEnvioActualizado, **ProgresoEscaneo** (carga `{escaneoId, activoId, estado, progreso: ProgresoEscaneoDto}`; throttling 2 s por escaneo) a grupo `usuario-{id}` y `administradores` |
Errores: `Servicios/ManejadorErrores` (IExceptionHandler) -> ProblemDetails RFC 9457 con `status`, `title` en español y extensión `codigo`; con errores de campo usa `ValidationProblemDetails` (`errors`). Mapeo: Validacion/ExcepcionDominio/BadHttpRequest->400, NoAutorizado->401, Prohibido->403, NoEncontrado->404, Conflicto->409, otro->500 `error_interno`. 401/403 de la autenticación salen por StatusCodePages (sin cuerpo propio).
Auth: JwtBearer HS256, `MapInboundClaims=false`, RoleClaimType=`role`, NameClaimType=`sub`, ClockSkew 30 s, Issuer/Audience de `Jwt:Emisor/Audiencia`, clave `Jwt:Clave` (mínimo 32 caracteres; `ClaveFirma()`). `UsuarioActualHttp` lee `sub`/`role`. `JwtBearerEvents.OnTokenValidated` -> `VerificadorSesiones.EsVigenteAsync(id, rol)` (singleton, `IMemoryCache` 30 s por usuario; cuenta inactiva o rol distinto -> `ctx.Fail` -> 401; aplica también al conectar a SignalR).
`ReenviadorEventos` (HostedService en la API): LISTEN `egida_eventos` en Postgres -> SignalR (reintento con backoff hasta 30 s).

## 6. Program.cs
API (`src/Egida.Api/Program.cs`): registra Infraestructura+Aplicación, HttpContextAccessor, `IUsuarioActual`, ProblemDetails, ManejadorErrores, OpenApi, SignalR, `ReenviadorEventos`, JWT, autorización, rate limiter, ForwardedHeaders: `ForwardLimit=1`; ya NO limpia las redes conocidas: solo loopback por defecto más `Egida:ProxiesConfiables` (lista de IP o CIDR; `IPNetwork.Parse`), de modo que `X-Forwarded-For` solo se acepta de esos proxies (en compose: nginx `web`, 172.30.10.10); quien llegue directo al 5080 cuenta por su IP (rate limit de login por IP). Al arrancar SIEMPRE ejecuta `db.Database.MigrateAsync()` (hasta 10 reintentos cada 3 s) y `SembradorUsuarios.SembrarAsync()`. Termina con `public partial class Program;` -> accesible para `WebApplicationFactory<Program>`. Para pruebas de integración se necesita Postgres real (Testcontainers) o sustituir `EgidaDbContext`/NpgsqlDataSource; `AgregarInfraestructura` crea `NpgsqlDataSource` (Singleton) y lo usan publicador, cola y `ReenviadorEventos` (LISTEN) -> requieren Postgres.
Worker (`src/Egida.Worker/Program.cs`): `Host.CreateApplicationBuilder`; `AgregarInfraestructura`, `AgregarClientesExternos`, `AgregarCasosUsoWorker`, 3 HostedServices. NO migra ni siembra (depende de que la API ya haya migrado; `ProcesadorEscaneos` reintenta hasta que la BD esté lista). Sin `Program` público.

Claves de configuración (formato env con `__`):
- `ConnectionStrings:Egida` (API y Worker; obligatoria).
- `Jwt:Clave` (obligatoria, >=32), `Jwt:Emisor`, `Jwt:Audiencia`, `Jwt:MinutosVigencia`.
- `Semilla:AdminContrasena`, `Semilla:ClienteContrasena` (obligatorias en API), `Semilla:AdminCorreo`, `Semilla:ClienteCorreo` (opcionales).
- `Egida:Escaneo:Objetivos:{i}:Url|Nombre|UrlsSemilla:{j}`, por objetivo `UsarSpiderAjax`, `Autenticacion:Tipo|UrlLogin|CuerpoLogin|TipoContenido|RutaToken|NombreCookie|Usuario|Contrasena|RutasExcluidas:{k}`.
- Por perfil `Egida:Escaneo:Perfiles:{Rapido|Completo}:Habilitado|Politica|ReglasActivas|ReglasExcluidas|IntensidadAtaque|SpiderAjax|TiempoMaximoMinutos|SegundosSpider|SegundosSpiderAjax|EscaneoActivo|SegundosEscaneoActivo|SegundosPasivo` (API y Worker deben coincidir en `Completo:Habilitado`).
- `Egida:UrlPublica` (enlace en el correo).
- `Egida:ProxiesConfiables:{i}` (IP o CIDR de proxies de confianza para X-Forwarded-For; vacío = solo loopback).
- Worker: `Zap:Url`, `Zap:UrlCompleto`, `Zap:ClaveApi`, `IA:Url`, `IA:SegundosReintento` (def. 60), `Correo:Host|Puerto|Seguridad|Usuario|Contrasena|Remitente`.
- Los appsettings.json de Api y Worker solo contienen Logging/AllowedHosts (sin secretos). `.env` (versionado en esta rama; ver `.env.example`) aporta: POSTGRES_DB/USER/PASSWORD, JWT_CLAVE, ZAP_API_KEY, SEMILLA_*, EGIDA_URL_PUBLICA, SMTP_*, JUICE_USUARIO/JUICE_CONTRASENA (escaneo autenticado de Juice Shop; solo el Worker las recibe), EGIDA_COMPLETO_HABILITADO (def. false), y para el modo demo `CLOUDFLARE_TUNNEL_TOKEN` (vacío = quick tunnel) y `EGIDA_DOMINIO` (informativo) -- ver `.env.example`. No copiar sus valores.

## 7. Worker (`src/Egida.Worker/ServiciosSegundoPlano.cs`)
- `ProcesadorEscaneos(scopes, cola, IOptions<OpcionesEscaneo>, log)`: carriles = perfiles con `Disponible`; `PrepararAsync` espera la BD, `MarcarInterrumpidosAsync` (una vez, todos los carriles) y `FallarPendientesAsync(perfil sin carril, MotivosFallo.PerfilNoDisponible)`; luego un `CarrilAsync(perfil)` por perfil en paralelo (`Task.WhenAll`): cada 3 s `TomarSiguienteAsync(perfil)` -> `EjecutorEscaneos.EjecutarAsync` (uno a la vez por carril, cada carril con su ZAP; un Completo largo no bloquea a los Rápidos).
- `ReintentadorAnalisisIA`: cada `IA:SegundosReintento` (60 s) -> `ServicioAnalisisIA.ReintentarPendientesAsync`.
- `EnviadorAlertas`: cada 3 s -> `ServicioEnvioAlertas.EnviarPendientesAsync` (outbox, 3 intentos con backoff).

## 8. egida-ia (FastAPI, Python 3.12, uv)
`pyproject.toml`: fastapi, uvicorn, scikit-learn, pandas, joblib; dev: pytest, httpx, pip-audit; pytest `testpaths=tests`, `pythonpath=.`. Estructura: `app/main.py` (GET `/salud` 200 `{estado, version_modelo}` o 503 `{estado:"sin_modelo"}`; POST `/analizar`, 422 por validación, lote <=500, ids únicos), `app/modelo.py` (`ModeloEgida`, `entrenar`, `guardar`, `cargar_o_entrenar`), `app/caracteristicas.py`, `app/esquemas.py`, `app/justificacion.py`, `scripts/entrenar.py`, `scripts/generar_dataset.py`, `datos/hallazgos_sinteticos.csv`. Dockerfile entrena el modelo en el build, usuario no root, puerto 8000. Ejecutar: `cd egida-ia && uv sync && uv run pytest`.

## 9. egida-web (Vite 8 + React 19 + TS 7)
Scripts: `dev` (vite, puerto 5173, proxy /api y /hubs -> localhost:5080), `build` (`tsc -b && vite build`), `lint` (oxlint --deny-warnings), `preview`. Sin pruebas de frontend. Deps: react-router 7, @tanstack/react-query 5, @microsoft/signalr, **recharts 3.11** (+ react-is 19; la página Métricas se carga diferida). Fuente: `src/api/{cliente,tipos}.ts`, `src/autenticacion/ContextoSesion.tsx`, `src/tiempo-real/ConexionTiempoReal.tsx`, `src/paginas/*` (Login, Dashboard, Activos, Escaneos, DetalleEscaneo, Alertas, Auditoria, Metricas + MetricasDiferida, Reportes, Usuarios, Configuracion; `EnMantenimiento` eliminado), `src/componentes/*` (Insignias, TablaHallazgos, Paginacion, Grafica, BotonesReporte, Modal `<dialog>`, ErroresCampo, politicaContrasena, formato con `ROTULO_ACCION`, **ProgresoEscaneo.tsx** (stepper de las 9 fases con estado, barra de progreso global, URLs descubiertas; se usa en DetalleEscaneo y en la lista de escaneos en curso)). `api/cliente.ts`: `api<T>()` y `descargar(ruta, nombre)` (fetch + Authorization + Blob). `ContextoSesion`: `SoloAdministrador`, `actualizarUsuario`. `ConexionTiempoReal.tsx`: en `ProgresoEscaneo` NO refetch; actualiza la caché de React Query (`setQueriesData` + `conProgreso`) con el evento; el resto de eventos invalidan consultas. Tipo `EventoProgresoEscaneo` en `api/tipos.ts`. Producción: nginx (`nginx.conf`) sirve estáticos y hace proxy de /api y /hubs (mismo origen); `map $http_upgrade` para `Connection` (WebSocket solo si el cliente lo pide), `X-Forwarded-Proto`, y `set_real_ip_from 172.30.10.11/.12` + `real_ip_header CF-Connecting-IP` (solo se cree a cloudflared).

## 10. docker-compose.yml (proyecto `egida`)
Redes: `red-app`; `red-objetivos` (internal, sin Internet: solo juice-shop y zap). Servicios: postgres (17-alpine, healthcheck pg_isready, sin puerto publicado), zap (zaproxy/zap-stable daemon 8080 interno; mem_limit 2560m, shm 256m por el Firefox headless del spider AJAX; healthcheck por API de versión), **zap-completo** (misma imagen, `profiles: [completo]`, -Xmx1g, sin spider AJAX; solo con `docker compose --profile completo up -d` y `EGIDA_COMPLETO_HABILITADO=true`; el worker no depende de él), juice-shop (objetivo autorizado, solo red-objetivos), egida-ia (8000 interno, healthcheck /salud), api (publica **5080->8080**, healthcheck /salud, depende de postgres healthy), worker (depende de api y zap healthy; exige SMTP_USUARIO y SMTP_CONTRASENA o compose falla), web (**5173->80**). Ancla `x-perfiles` (`Egida__Escaneo__Perfiles__Completo__Habilitado`) en api y worker; el ancla `x-objetivos` (api y worker) incluye ahora la parte NO secreta del objetivo (`UsarSpiderAjax`, `Autenticacion__Tipo|UrlLogin|CuerpoLogin|RutaToken|RutasExcluidas`) para que la API la muestre en Configuración; solo el worker recibe `Autenticacion__Usuario|Contrasena` y `Zap__UrlCompleto` (semillas extra /rest/user/whoami, /api/Cards, /rest/basket/2). Un comando: `docker compose up -d --build`. `red-app` ahora tiene subred fija 172.30.10.0/24 (ip_range dinámico .128/25); `web` con IP fija 172.30.10.10 (proxy confiable de la API vía `Egida__ProxiesConfiables__0`). ZAP rápido arranca con `zap.sh -Xmx1g` (el script ignora `JAVA_OPTS`).

### Modo demo con Cloudflare Tunnel (`docker-compose.demo.yml`, `scripts/demo.ps1`, `docs/despliegue-sustentacion.md`)
Se usa encima del base: `docker compose -f docker-compose.yml -f docker-compose.demo.yml --profile tunel|tunel-rapido up -d` (requiere Compose >= 2.24 por `!reset`/`!override`). Publica SOLO la web: `api` deja de publicar puerto (`ports: !reset []`), `web` queda en `127.0.0.1:5173:80`. Servicios: `cloudflared` (perfil `tunel`, named tunnel, IP 172.30.10.11, token por `TUNNEL_TOKEN` desde `CLOUDFLARE_TUNNEL_TOKEN` de `.env`; Public Hostname -> `http://web:80`) y `cloudflared-rapido` (perfil `tunel-rapido`, quick tunnel `*.trycloudflare.com`, IP .12). Cadena de IP real: cloudflared -> nginx (cree `CF-Connecting-IP` solo desde .11/.12) -> API (cree `X-Forwarded-For` solo de nginx). Para el enlace del correo poner `EGIDA_URL_PUBLICA` con el hostname del túnel.

## 11. Estado de pruebas existentes
- `tests/Egida.Domain.Tests/DominioTests.cs` (270 líneas, ~30 tests xunit): Usuario (correo minúsculas, bloqueo al 5.º fallo, reinicio), `UrlNormalizada` (normalización/invalidas), Activo (nombre), Escaneo (flujo, motivo, estados finales, transiciones), Hallazgo (severidad/categoría/confianza, truncado, umbral FP 0.5, prob. fuera de rango, sin setter público), `MapeadorOwasp` (2025, 2021, CWE, por defecto, formato), Alerta (sin altas, reintentos/backoff, fallo al 3.er intento, éxito).
- `tests/Egida.Application.Tests/Dobles.cs`: infraestructura de pruebas (los tests están en subcarpetas Alertas, AnalisisIA, Autenticacion, Dashboard, Escaneos): `DbPrueba` (InMemory; ignora `EsPosibleFalsoPositivo` y `EsFinal`; `DbPrueba.Nueva()`), `RelojFijo`, `UsuarioPrueba(id, rol)`, `HasherFalso`, `TokensFalsos`, `ListaBlancaFija`, `EventosEnMemoria`, `EscanerFalso` (Comportamiento, Llamadas), `IAFalsa` (Disponible, Probabilidad), `CorreoFalso`.
- Conteo ejecutado (dotnet test, casos expandidos) tras la fase 11: Domain 56, Application 95, Api.Tests 140 = 291 (antes 215). Nuevas carpetas: Application.Tests/{Auditoria,Metricas,Reportes,Usuarios,Configuracion}, Api.Tests/{Auditoria,Metricas,Reportes,Usuarios,Configuracion}; `FabricaApiEgida` define credenciales ficticias del objetivo (`UsuarioObjetivoFicticio`, `ContrasenaObjetivoFicticia`) para verificar que no se exponen; `Dobles.SesionesFalsas`. Conteo previo por grep: Domain 29, Application 45 (Escaneos: SolicitarEscaneo 16, EjecutarEscaneo 11), Api.Tests 82 (ColaEscaneos por perfil, SolicitarEscaneo con perfil, `ClienteZapTests` 15 con `ManejadorHttpFalso`, `ListaBlancaTests`, ClienteIA, Login, aislamiento, hub SignalR; `FabricaApiEgida` con Testcontainers). Total ~156.
- Progreso por fases (b43f813): `Domain.Tests/ProgresoEscaneoTests.cs`, `Application.Tests/Escaneos/ProgresoEscaneoTests.cs` (PlanFases, throttling), ajustes en `EjecutarEscaneoTests`, `ColaEscaneosTests`, `ClienteZapTests`; `LimiteTasaLoginTests` (IP por proxy confiable). Conteo no re-ejecutado tras esta fase.
- Escaneo autenticado/perfiles cubiertos por `ClienteZapTests` (secuencia ZAP simulada), `ListaBlancaTests` (login dentro del origen), cola por perfil y solicitud con perfil.
- `egida-ia/tests/test_ia.py` (120 líneas, 11 tests pytest con TestClient): /analizar camino feliz, inyección con evidencia -> prioridad Alta, lote vacío, 422 (campos inválidos/faltantes/ids duplicados/lote >500), truncado de evidencia, determinismo, /salud 200 y 503 sin modelo.
- Frontend: sin pruebas. CI: workflow en `.github/` (jobs .NET, Python, web, CodeQL, dependency review; commit d8f0d8a).

## 12. Flujo principal (solicitud de escaneo)
```mermaid
sequenceDiagram
  participant W as Web
  participant A as API
  participant DB as PostgreSQL
  participant K as Worker
  participant Z as ZAP
  participant I as egida-ia
  participant S as SMTP
  W->>A: POST /api/activos/{id}/escaneos
  A->>DB: INSERT escaneo Pendiente + auditoria
  A-->>W: 202 Accepted
  A->>DB: NOTIFY egida_eventos
  K->>DB: TomarSiguienteAsync (Pendiente -> EnCurso)
  K->>Z: spider + escaneo activo + pasivo
  K->>DB: progreso por fases (columnas fase_*; throttling 2 s)
  K->>DB: NOTIFY ProgresoEscaneo
  K->>DB: Hallazgos (OWASP 2025), Escaneo Terminado
  K->>I: POST /analizar (lotes de 200)
  K->>DB: analisis IA; Alerta si hay Alta
  K->>S: correo (outbox, 3 intentos)
  DB-->>A: LISTEN egida_eventos
  A-->>W: SignalR (EscaneoActualizado, ProgresoEscaneo, etc.)
```
Fases en orden: Preparacion, InicioSesion*, UrlsSemilla, Spider, SpiderAjax*, AnalisisPasivo, EscaneoActivo*, Normalizacion, AnalisisIA (* opcionales: pueden quedar `Omitida` según objetivo/perfil). Progreso global 0-99 ponderado por segundos típicos; 100 solo al terminar. Al fallar se conserva `FaseFallo` y el motivo incluye la fase.

## 13. Riesgos y deuda relevante para pruebas/CI
- Perfil Completo: ZAP propio (~+1.5 GB RAM); si `Completo:Habilitado` difiere entre API y Worker, los pendientes Completo fallan con `perfil_no_disponible` al iniciar el Worker.
- Escaneo autenticado: credenciales de Juice Shop por env (`JUICE_*`); la sesión viaja como regla del replacer de ZAP (se limpia al terminar); login confinado al origen autorizado.
- `.env` está versionado (commit "agregar .env compartido"), contradice `.env.example` ("nunca subir .env") y contiene credenciales: revisar.
- Índice único parcial de escaneos activos y NOTIFY/LISTEN solo funcionan con PostgreSQL real; InMemory no los emula.
- API migra y siembra al arrancar: cualquier `WebApplicationFactory` necesita BD y `Semilla:*Contrasena`, `Jwt:Clave`, `ConnectionStrings:Egida`, y ahora además intentará 10 reintentos si no hay BD.
- `TreatWarningsAsErrors=true`: CI fallará con cualquier warning nuevo.
- `ServiciosSegundoPlano.cs` muestra mojibake en comentarios (codificación); los .csproj tienen BOM en algunos archivos.
- Los tres escaneos/ZAP/IA/SMTP dependen de servicios externos; probar con dobles (`EscanerFalso`, `IAFalsa`, `CorreoFalso`).

- QuestPDF Community: gratis solo para uso académico/individuos/ONG/empresas < 1 M USD de ingresos; uso comercial mayor requiere licencia.
- Revocación de tokens con caché local de 30 s: con varias instancias de la API el efecto tarda hasta 30 s; conexiones SignalR abiertas no se cierran al desactivar.
- Publicar la web por Cloudflare Tunnel: la confianza en cabeceras de IP depende de las IP fijas de compose (172.30.10.10/.11/.12); si cambia la subred hay que actualizar nginx.conf y `Egida__ProxiesConfiables`. Quien acceda directo al puerto de la API (sin demo) no pasa por nginx.
- El progreso se persiste en la fila de `escaneos` (UPDATE cada >=2 s por escaneo en curso) y falla en silencio (solo log).
- Regla "último administrador" sin bloqueo transaccional (carrera teórica entre dos admins).

## Dudas / por validar
- Rango real de `ProgresoFase` (clamp 0-100, null si no medible) y restricciones de `progreso_global` en BD: confirmado en dominio, no en el esquema completo de la migración.
- Si `.env` versionado incluye ahora variables de demo (`CLOUDFLARE_TUNNEL_TOKEN` vacío o con valor): revisar sin exponerlo.
- Cobertura real y casos expandidos (Theory) no medidos; confirmar con `dotnet test`.
- Sección 6 (Program.cs): wiring de perfiles/HostedServices puede estar cambiando (otro agente edita Program.cs); revisar.
- Valores exactos de `EstadoEnvio` (solo vistos Pendiente/Enviado/Fallido por uso) y detalle del cuerpo de /analizar (ver `egida-ia/app/esquemas.py`, `ClienteIA.SolicitudAnalizar`).
- Comportamiento de 401/403 sin cuerpo ProblemDetails propio (StatusCodePages) no verificado con pruebas.
- Si el `.env` versionado es intencional (equipo) o debe retirarse del repositorio.
- Versión exacta del SDK .NET requerida en CI (no hay `global.json`; `dotnet-tools.json` existe, no revisado).
