Actualizado: 2026-12-06 (rama 001-prototipo-demostrable)

# ÉGIDA - contexto de arquitectura (para escribir pruebas y CI)

Prototipo de escaneo DAST: el Cliente registra activos (URL de la lista blanca), solicita escaneos; el Worker los ejecuta con OWASP ZAP, clasifica OWASP 2025, analiza con IA (FastAPI/scikit-learn), genera alertas (>=1 hallazgo Alto) y las envía por SMTP; la web (React) muestra todo con SignalR en tiempo real. BD: PostgreSQL 17.

NOTA: el código está CONSOLIDADO (un `Endpoints.cs`, un `ServicioX.cs` por módulo, `Infrastructure/Comun/Servicios.cs`); NO sigue las rutas de `specs/001-prototipo-demostrable/tasks.md`. Idioma del código: español.

## 1. Proyectos .NET 10 (`Egida.slnx`, `Directory.Build.props`: net10.0, Nullable, ImplicitUsings, TreatWarningsAsErrors=true, NoWarn CS1591)
| Proyecto | Referencia a | Paquetes clave |
|---|---|---|
| src/Egida.Domain | - | ninguno |
| src/Egida.Application | Domain | EF Core 10.0.14 (abstracciones), Logging/Options/DI Abstractions |
| src/Egida.Infrastructure | Application | Npgsql.EFCore.PostgreSQL 10.0.3, EFCore.NamingConventions (snake_case), MailKit 4.18.2, Http.Resilience, Identity.Core (hasher), System.IdentityModel.Tokens.Jwt |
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
- `Escaneo(Guid activoId, Guid solicitadoPorId, DateTimeOffset ahora)` estado Pendiente; `Iniciar(ahora)` (solo desde Pendiente), `Terminar(int total, ahora)` (solo EnCurso), `Fallar(string motivo, ahora)` (no final, motivo obligatorio, recorta a 500), `EsFinal`. Violación -> `transicion_invalida`. Enum `EstadoEscaneo` {Pendiente, EnCurso, Terminado, Fallido}; `MotivosFallo` (TiempoExcedido, Interrumpido, ObjetivoNoDisponible, ObjetivoNoAutorizado).
- `Hallazgo(Guid escaneoId, DatosHallazgo datos)`: exige Severidad, Categoria (CategoriaOwasp), Nombre, UrlAfectada, Recomendacion, ConfianzaEscaner 1..3 (`hallazgo_incompleto`); recorta Nombre 300, Url 2048, Evidencia 2000, Parametro 300; `EstadoIA`=Pendiente. `RegistrarAnalisisIA(PrioridadIA, decimal prob, string justificacion, string? version, ahora)` (prob 0..1, justificación obligatoria, redondea a 4 dec., `ia_invalida`), `RegistrarFalloIA()`, `EsPosibleFalsoPositivo` (prob >= `UmbralFalsoPositivo` 0.5). Enums: `Severidad` {Informativa=0,Baja,Media,Alta=3}, `PrioridadIA` {Baja=1,Media,Alta}, `EstadoAnalisisIA` {Pendiente, Analizado}.
- `Alerta(Guid escaneoId, Guid destinatarioId, string correoDestino, int totalAltas, int totalPosiblesFp, string resumen, ahora)`: totalAltas>=1 (`alerta_invalida`); `RegistrarEnvioExitoso(ahora)`, `RegistrarFalloEnvio(string error, ahora)`; `MaxIntentos`=3, `Esperas` 10s/30s/90s; `EstadoEnvio` {Pendiente, Enviado, Fallido,...} (ver Alerta.cs).
- `Usuario(string nombre, string correo, Rol rol, ahora)`: `Rol` {Cliente, Administrador}; correo normalizado a minúsculas; `CambiarCorreo`, `EstablecerHash`, `EstaBloqueado(ahora)`, `RegistrarLoginFallido(ahora)` (true si bloquea; `MaxFallos`=5, `DuracionBloqueo`=15 min), `RegistrarLoginExitoso()`.
- `RegistroAuditoria(fecha, usuarioId, accion, resultado, ...)`; constantes `AccionesAuditoria` (LoginExitoso/Fallido, CuentaBloqueada, ActivoRegistrado, EscaneoSolicitado[PorAdmin], ResultadoEscaneoConsultado, AccesoDenegado), `ResultadosAuditoria` (Exito/Fallo/Denegado).
- Clasificación: `MapeadorOwasp.Mapear(IEnumerable<string>? etiquetas, int? cweId) -> CategoriaOwasp(Codigo, Nombre, Origen)` (prioridad: etiqueta 2025 > 2021 traducida > tabla CWE > "A02" por defecto), `RecomendacionPara(CategoriaOwasp)`; tablas `CategoriasOwasp2025`, `TablaOwasp2021a2025`, `TablaCweOwasp2025`, `RecomendacionesPorCategoria`. `OrigenCategoriaOwasp` enum.

## 3. Aplicación (src/Egida.Application)
`Comun/ErrorAplicacion(TipoError tipo, string codigo, string mensaje, IDictionary<string,string[]>? errores)`: `TipoError` {Validacion, NoAutorizado, Prohibido, NoEncontrado, Conflicto}; fábricas `NoEncontrado(recurso)`, `Validacion(campo, mensaje)`. No hay clase `Resultado`: los casos de uso lanzan excepciones.
`Comun/Consultas.cs`: `FiltroAlcance` (`ActivosVisibles/EscaneosVisibles/AlertasVisibles(this IEgidaDbContext, IUsuarioActual)`: Cliente solo lo suyo, Admin todo) y `Consultas.Proyectar*`/`AHallazgoDto`. `Comun/Contratos.cs`: DTO (records; camelCase).
Abstracciones (`Abstracciones/Abstracciones.cs`): `IReloj{Ahora}`; `IEgidaDbContext` (DbSet Usuarios/Activos/Escaneos/Hallazgos/Alertas/RegistrosAuditoria + SaveChangesAsync); `IUsuarioActual{Id,Rol,EsAdministrador,IpOrigen}`; `IHasherContrasenas{Hash,Verificar}`; `IGeneradorTokens.Generar(Usuario)->(Token,ExpiraEn)`; `IListaBlancaObjetivos{Objetivos, Buscar(UrlNormalizada)}`; `IColaEscaneos{TomarSiguienteAsync, MarcarInterrumpidosAsync}`; `IEscaner.EscanearAsync(ObjetivoPermitido, string urlActivo, ct)->IReadOnlyList<DatosHallazgo>`; `IAnalizadorIA{AnalizarAsync(escaneoId, hallazgos, ct)->RespuestaIA?, DisponibleAsync}` (+ records `ResultadoIA`, `RespuestaIA`); `IEnviadorCorreo.EnviarAsync(MensajeCorreo, ct)`; `IPublicadorEventos.PublicarAsync(tipo, propietarioId, datos, ct)`; `TiposEvento` (EscaneoActualizado, HallazgosAnalizados, AlertaCreada, AlertaEnvioActualizado).
Servicios (todos scoped, ctor con primarios; DI en `Application/DependencyInjection.cs`: `AgregarAplicacion()` y `AgregarCasosUsoWorker()`):
- `ServicioAutenticacion`: `IniciarSesionAsync(correo, contrasena, ip, ct)->RespuestaLogin` (mensaje genérico "Correo o contraseña incorrectos"; audita; bloqueo 5 fallos), `ObtenerAsync(Guid id)->UsuarioDto`, `static ADto`.
- `ServicioActivos`: `ObjetivosPermitidos()`, `ListarAsync`, `ObtenerAsync(id)`, `ObtenerVisibleAsync(id)->Activo` (NoEncontrado si no visible), `RegistrarAsync(nombre,url)` (Admin -> Prohibido `prohibido`; URL fuera de lista blanca -> Validacion `objetivo_no_autorizado`; duplicado por propietario+URL -> Conflicto `activo_duplicado`).
- `ServicioEscaneos`: `SolicitarAsync(activoId)->EscaneoSolicitadoDto` (valida lista blanca; Conflicto `escaneo_en_curso` si hay Pendiente/EnCurso, también por índice único parcial -> DbUpdateException; audita; publica evento), `ListarAsync(activoId?, limite?)` (clamp 1..100, def. 20), `ObtenerAsync(id)`, `HallazgosAsync(id, severidad?, orden?)`, `static Ordenar`.
- `ServicioAlertas.ListarAsync(IUsuarioActual, limite?)`; `GeneradorAlertas.CrearSiCorrespondeAsync(escaneo, activo, hallazgos, ...)->Alerta?`; `ConstructorCorreoAlerta.Construir(alerta, activo, escaneo, ...)->MensajeCorreo`; `ServicioEnvioAlertas.EnviarPendientesAsync(ct)->int`; `OpcionesAlertas` (sección "Egida", `UrlPublica`).
- `ServicioDashboard.ObtenerAsync()->DashboardDto` (`Recientes`=5).
- Worker: `EjecutorEscaneos.EjecutarAsync(escaneoId, ct)` (Iniciar -> relee lista blanca -> escáner con timeout `TiempoMaximoMinutos` -> crea Hallazgos -> Terminar -> IA -> alerta; fallo de IA/correo nunca falla el escaneo), `ServicioAnalisisIA.AnalizarAsync(escaneoId, hallazgos, ct)->(Analizados, Pendientes)` (lotes `TamanoLote`=200) y `ReintentarPendientesAsync(ct)->int`.
- `OpcionesEscaneo` (sección "Egida:Escaneo"): `Objetivos` (List<ObjetivoPermitido{Url,Nombre,UrlsSemilla}>), `TiempoMaximoMinutos`=15, `SegundosSpider`=60, `SegundosEscaneoActivo`=120, `SegundosPasivo`=60.

## 4. Infraestructura (src/Egida.Infrastructure)
- `Persistencia/EgidaDbContext` (snake_case; índices: Usuario.Correo único; Activo(PropietarioId,Url) único; Escaneo.ActivoId único parcial `estado IN ('Pendiente','EnCurso')` (requiere PostgreSQL real, InMemory no lo aplica); Alerta.EscaneoId único). Migración `Migraciones/20261109022035_Inicial`. `SembradorUsuarios.SembrarAsync()`: crea admin/cliente demo (correos por defecto `admin@egida.test`, `cliente@egida.test`), lanza InvalidOperationException si falta contraseña semilla.
- `Comun/Servicios.cs`: `RelojSistema`, `HasherContrasenas` (Identity PasswordHasher), `OpcionesJwt` (sección "Jwt": Clave, Emisor="egida", Audiencia="egida-web", MinutosVigencia=30), `GeneradorJwt` (HS256, claims `sub`, `role`), `ListaBlancaObjetivosConfig`, `PublicadorEventosPostgres` (NOTIFY canal `egida_eventos`), `ColaEscaneosPostgres` (toma Pendiente más antiguo -> EnCurso; marca Interrumpido), `OpcionesCorreo` (sección "Correo": Host, Puerto, Seguridad, Usuario, Contrasena, Remitente, NombreRemitente), `EnviadorCorreoMailKit`.
- `Zap/ClienteZap` (`OpcionesZap` sección "Zap": Url, ClaveApi; política `egida-demo`; reglas activas fijas) y `NormalizadorAlertasZap.Normalizar(JsonElement)` (estático, testeable con JSON). `IA/ClienteIA` (`OpcionesIA` sección "IA": Url; `static Validar(RespuestaAnalizar?, hallazgos)`; HttpClient con resiliencia: 10 s/intento, 2 reintentos, circuit breaker).
- `DependencyInjection`: `AgregarInfraestructura(config)` (exige `ConnectionStrings:Egida`; DbContext Npgsql, opciones Egida:Escaneo/Jwt/Egida, singletons reloj/hasher/tokens/lista blanca/publicador/cola, `SembradorUsuarios`) y `AgregarClientesExternos(config)` (solo Worker: ZAP, IA, SMTP).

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
| POST | /api/activos/{id}/escaneos | C,A | 202 + Location; 400 objetivo_no_autorizado; 404; 409 escaneo_en_curso |
| GET | /api/escaneos?activoId&limite | C,A | 200 |
| GET | /api/escaneos/{id} | C,A | 200; 404 |
| GET | /api/escaneos/{id}/hallazgos?severidad&orden | C,A | 200; 404 |
| GET | /api/alertas?limite | C,A | 200 |
| GET | /api/dashboard | C,A | 200 DashboardDto |
| GET | /openapi/v1.json (MapOpenApi) | anónimo, solo Development | 200 |
| WS | /hubs/notificaciones (SignalR) | autenticado (token en `?access_token=` solo bajo /hubs) | eventos EscaneoActualizado, HallazgosAnalizados, AlertaCreada, AlertaEnvioActualizado a grupo `usuario-{id}` y `administradores` |
Errores: `Servicios/ManejadorErrores` (IExceptionHandler) -> ProblemDetails RFC 9457 con `status`, `title` en español y extensión `codigo`; con errores de campo usa `ValidationProblemDetails` (`errors`). Mapeo: Validacion/ExcepcionDominio/BadHttpRequest->400, NoAutorizado->401, Prohibido->403, NoEncontrado->404, Conflicto->409, otro->500 `error_interno`. 401/403 de la autenticación salen por StatusCodePages (sin cuerpo propio).
Auth: JwtBearer HS256, `MapInboundClaims=false`, RoleClaimType=`role`, NameClaimType=`sub`, ClockSkew 30 s, Issuer/Audience de `Jwt:Emisor/Audiencia`, clave `Jwt:Clave` (mínimo 32 caracteres; `ClaveFirma()`). `UsuarioActualHttp` lee `sub`/`role`.
`ReenviadorEventos` (HostedService en la API): LISTEN `egida_eventos` en Postgres -> SignalR (reintento con backoff hasta 30 s).

## 6. Program.cs
API (`src/Egida.Api/Program.cs`): registra Infraestructura+Aplicación, HttpContextAccessor, `IUsuarioActual`, ProblemDetails, ManejadorErrores, OpenApi, SignalR, `ReenviadorEventos`, JWT, autorización, rate limiter, ForwardedHeaders (limpia proxies conocidos). Al arrancar SIEMPRE ejecuta `db.Database.MigrateAsync()` (hasta 10 reintentos cada 3 s) y `SembradorUsuarios.SembrarAsync()`. Termina con `public partial class Program;` -> accesible para `WebApplicationFactory<Program>`. Para pruebas de integración se necesita Postgres real (Testcontainers) o sustituir `EgidaDbContext`/NpgsqlDataSource; `AgregarInfraestructura` crea `NpgsqlDataSource` (Singleton) y lo usan publicador, cola y `ReenviadorEventos` (LISTEN) -> requieren Postgres.
Worker (`src/Egida.Worker/Program.cs`): `Host.CreateApplicationBuilder`; `AgregarInfraestructura`, `AgregarClientesExternos`, `AgregarCasosUsoWorker`, 3 HostedServices. NO migra ni siembra (depende de que la API ya haya migrado; `ProcesadorEscaneos` reintenta hasta que la BD esté lista). Sin `Program` público.

Claves de configuración (formato env con `__`):
- `ConnectionStrings:Egida` (API y Worker; obligatoria).
- `Jwt:Clave` (obligatoria, >=32), `Jwt:Emisor`, `Jwt:Audiencia`, `Jwt:MinutosVigencia`.
- `Semilla:AdminContrasena`, `Semilla:ClienteContrasena` (obligatorias en API), `Semilla:AdminCorreo`, `Semilla:ClienteCorreo` (opcionales).
- `Egida:Escaneo:Objetivos:{i}:Url|Nombre|UrlsSemilla:{j}`, `Egida:Escaneo:TiempoMaximoMinutos|SegundosSpider|SegundosEscaneoActivo|SegundosPasivo`.
- `Egida:UrlPublica` (enlace en el correo).
- Worker: `Zap:Url`, `Zap:ClaveApi`, `IA:Url`, `IA:SegundosReintento` (def. 60), `Correo:Host|Puerto|Seguridad|Usuario|Contrasena|Remitente`.
- Los appsettings.json de Api y Worker solo contienen Logging/AllowedHosts (sin secretos). `.env` (versionado en esta rama; ver `.env.example`) aporta: POSTGRES_DB/USER/PASSWORD, JWT_CLAVE, ZAP_API_KEY, SEMILLA_*, EGIDA_URL_PUBLICA, SMTP_*. No copiar sus valores.

## 7. Worker (`src/Egida.Worker/ServiciosSegundoPlano.cs`)
- `ProcesadorEscaneos`: al iniciar `MarcarInterrumpidosAsync`; bucle cada 3 s: `TomarSiguienteAsync` -> `EjecutorEscaneos.EjecutarAsync` (uno a la vez).
- `ReintentadorAnalisisIA`: cada `IA:SegundosReintento` (60 s) -> `ServicioAnalisisIA.ReintentarPendientesAsync`.
- `EnviadorAlertas`: cada 3 s -> `ServicioEnvioAlertas.EnviarPendientesAsync` (outbox, 3 intentos con backoff).

## 8. egida-ia (FastAPI, Python 3.12, uv)
`pyproject.toml`: fastapi, uvicorn, scikit-learn, pandas, joblib; dev: pytest, httpx, pip-audit; pytest `testpaths=tests`, `pythonpath=.`. Estructura: `app/main.py` (GET `/salud` 200 `{estado, version_modelo}` o 503 `{estado:"sin_modelo"}`; POST `/analizar`, 422 por validación, lote <=500, ids únicos), `app/modelo.py` (`ModeloEgida`, `entrenar`, `guardar`, `cargar_o_entrenar`), `app/caracteristicas.py`, `app/esquemas.py`, `app/justificacion.py`, `scripts/entrenar.py`, `scripts/generar_dataset.py`, `datos/hallazgos_sinteticos.csv`. Dockerfile entrena el modelo en el build, usuario no root, puerto 8000. Ejecutar: `cd egida-ia && uv sync && uv run pytest`.

## 9. egida-web (Vite 8 + React 19 + TS 7)
Scripts: `dev` (vite, puerto 5173, proxy /api y /hubs -> localhost:5080), `build` (`tsc -b && vite build`), `preview`. Sin script `test`/`lint` ni dependencias de prueba. Deps: react-router 7, @tanstack/react-query 5, @microsoft/signalr. Fuente: `src/api/{cliente,tipos}.ts`, `src/autenticacion/ContextoSesion.tsx`, `src/tiempo-real/ConexionTiempoReal.tsx`, `src/paginas/*` (Login, Dashboard, Activos, Escaneos, DetalleEscaneo, Alertas, EnMantenimiento), `src/componentes/*`. Producción: nginx (`nginx.conf`) sirve estáticos y hace proxy de /api y /hubs (mismo origen).

## 10. docker-compose.yml (proyecto `egida`)
Redes: `red-app`; `red-objetivos` (internal, sin Internet: solo juice-shop y zap). Servicios: postgres (17-alpine, healthcheck pg_isready, sin puerto publicado), zap (zaproxy/zap-stable daemon 8080 interno), juice-shop (objetivo autorizado, solo red-objetivos), egida-ia (8000 interno, healthcheck /salud), api (publica **5080->8080**, healthcheck /salud, depende de postgres healthy), worker (depende de api y zap healthy; exige SMTP_USUARIO y SMTP_CONTRASENA o compose falla), web (**5173->80**). Un comando: `docker compose up -d --build`.

## 11. Estado de pruebas existentes
- `tests/Egida.Domain.Tests/DominioTests.cs` (270 líneas, ~30 tests xunit): Usuario (correo minúsculas, bloqueo al 5.º fallo, reinicio), `UrlNormalizada` (normalización/invalidas), Activo (nombre), Escaneo (flujo, motivo, estados finales, transiciones), Hallazgo (severidad/categoría/confianza, truncado, umbral FP 0.5, prob. fuera de rango, sin setter público), `MapeadorOwasp` (2025, 2021, CWE, por defecto, formato), Alerta (sin altas, reintentos/backoff, fallo al 3.er intento, éxito).
- `tests/Egida.Application.Tests/Dobles.cs` (116 líneas): SOLO infraestructura de pruebas, sin tests: `DbPrueba` (InMemory; ignora `EsPosibleFalsoPositivo` y `EsFinal`; `DbPrueba.Nueva()`), `RelojFijo`, `UsuarioPrueba(id, rol)`, `HasherFalso`, `TokensFalsos`, `ListaBlancaFija`, `EventosEnMemoria`, `EscanerFalso` (Comportamiento, Llamadas), `IAFalsa` (Disponible, Probabilidad), `CorreoFalso`. No hay doble de `IColaEscaneos`. Pendiente: tests de servicios (auth, activos, escaneos, ejecutor, IA, alertas, dashboard, alcance por rol).
- `tests/Egida.Api.Tests`: vacío (solo .csproj con Mvc.Testing, SignalR.Client, Testcontainers). Sin pruebas de integración.
- `egida-ia/tests/test_ia.py` (120 líneas, 11 tests pytest con TestClient): /analizar camino feliz, inyección con evidencia -> prioridad Alta, lote vacío, 422 (campos inválidos/faltantes/ids duplicados/lote >500), truncado de evidencia, determinismo, /salud 200 y 503 sin modelo.
- Frontend: sin pruebas. Sin CI (no hay `.github/`).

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
  K->>DB: Hallazgos (OWASP 2025), Escaneo Terminado
  K->>I: POST /analizar (lotes de 200)
  K->>DB: analisis IA; Alerta si hay Alta
  K->>S: correo (outbox, 3 intentos)
  DB-->>A: LISTEN egida_eventos
  A-->>W: SignalR (EscaneoActualizado, etc.)
```

## 13. Riesgos y deuda relevante para pruebas/CI
- Cobertura casi nula fuera de Dominio; Api.Tests vacío; sin CI.
- `.env` está versionado (commit "agregar .env compartido"), contradice `.env.example` ("nunca subir .env") y contiene credenciales: revisar.
- Índice único parcial de escaneos activos y NOTIFY/LISTEN solo funcionan con PostgreSQL real; InMemory no los emula.
- API migra y siembra al arrancar: cualquier `WebApplicationFactory` necesita BD y `Semilla:*Contrasena`, `Jwt:Clave`, `ConnectionStrings:Egida`, y ahora además intentará 10 reintentos si no hay BD.
- `TreatWarningsAsErrors=true`: CI fallará con cualquier warning nuevo.
- `ServiciosSegundoPlano.cs` muestra mojibake en comentarios (codificación); los .csproj tienen BOM en algunos archivos.
- Los tres escaneos/ZAP/IA/SMTP dependen de servicios externos; probar con dobles (`EscanerFalso`, `IAFalsa`, `CorreoFalso`).

## Dudas / por validar
- Valores exactos de `EstadoEnvio` (solo vistos Pendiente/Enviado/Fallido por uso) y detalle del cuerpo de /analizar (ver `egida-ia/app/esquemas.py`, `ClienteIA.SolicitudAnalizar`).
- Comportamiento de 401/403 sin cuerpo ProblemDetails propio (StatusCodePages) no verificado con pruebas.
- Si el `.env` versionado es intencional (equipo) o debe retirarse del repositorio.
- Versión exacta del SDK .NET requerida en CI (no hay `global.json`; `dotnet-tools.json` existe, no revisado).
