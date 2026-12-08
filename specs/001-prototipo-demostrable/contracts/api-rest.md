# Contrato: API REST de ÉGIDA (`Egida.Api`)

Base: `/api`. Formato JSON (camelCase). Errores en **ProblemDetails** (RFC 9457), con `title` en español y una extensión `codigo` legible por máquina. Todas las rutas requieren `Authorization: Bearer <jwt>` salvo las marcadas como **pública**.

Convención de autorización: **C** = Cliente (solo sus recursos), **A** = Administrador (todos). Un recurso que existe pero no pertenece al Cliente responde **404**, para no revelar que existe. El intento queda auditado como `AccesoDenegado`.

## Autenticación

### `POST /api/auth/login` — pública
Solicitud:
```json
{ "correo": "cliente@egida.test", "contrasena": "********" }
```
- **200**:
  ```json
  { "token": "<jwt>", "expiraEn": "2026-11-08T15:30:00Z",
    "usuario": { "id": "…", "nombre": "Cliente Demo", "correo": "cliente@egida.test", "rol": "Cliente" } }
  ```
- **401** `codigo: "credenciales_invalidas"`: mensaje genérico, también si la cuenta está bloqueada (FR-005) o **desactivada** (FR-041; se audita `LoginFallido` con resultado `Denegado`).
- **400** `codigo: "validacion"`: faltan campos.

### `GET /api/auth/yo` — C, A
- **200**: el objeto `usuario` de arriba.

## Objetivos permitidos

### `GET /api/objetivos-permitidos` — C, A
Sirve para que la UI sugiera la URL válida al registrar un activo.
- **200**: `[{ "nombre": "OWASP Juice Shop (pruebas)", "url": "http://juice-shop:3000" }]`

## Activos

### `GET /api/activos` — C, A
- **200**:
  ```json
  [{ "id": "…", "nombre": "Juice Shop", "url": "http://juice-shop:3000",
     "propietario": { "id": "…", "nombre": "Cliente Demo" },
     "creadoEn": "…", "ultimoEscaneo": { "id": "…", "estado": "Terminado", "finalizadoEn": "…" } }]
  ```
  `ultimoEscaneo` puede ser `null`. C recibe solo los suyos y A todos.

### `POST /api/activos` — C
Solicitud: `{ "nombre": "Juice Shop", "url": "http://juice-shop:3000" }`
- **201** + `Location: /api/activos/{id}`: el activo creado.
- **400** `codigo: "validacion"`: nombre vacío o URL inválida (detalle por campo en `errors`).
- **400** `codigo: "objetivo_no_autorizado"`: "Solo se permiten objetivos del entorno de pruebas autorizado."
- **409** `codigo: "activo_duplicado"`.
- **403**: si lo intenta un Administrador.

### `GET /api/activos/{id}` — C (propio), A
- **200** | **404**

## Escaneos

### `POST /api/activos/{id}/escaneos` — C (propio), A
Cuerpo **opcional** `{ "perfil": "Rapido" | "Completo" }` (sin distinguir mayúsculas). Sin cuerpo o sin `perfil` → `Rapido` (compatibilidad hacia atrás). Responde sin esperar al escaneo (FR-012).
- **202** + `Location: /api/escaneos/{escaneoId}`:
  ```json
  { "id": "…", "activoId": "…", "estado": "Pendiente", "solicitadoEn": "…", "solicitadoPor": { "id": "…", "rol": "Administrador" }, "perfil": "Rapido" }
  ```
- **400** `codigo: "perfil_no_disponible"`: se pidió `Completo` y su carril no está habilitado en este entorno (`Egida:Escaneo:Perfiles:Completo:Habilitado=false`).
- **400** `codigo: "validacion"` (`errors.perfil`): perfil desconocido.
- **404**: el activo no existe o no es del Cliente.
- **409** `codigo: "escaneo_en_curso"` (FR-015): hay un escaneo pendiente o en curso sobre el activo, **de cualquier perfil** (no se permiten un Rápido y un Completo simultáneos sobre el mismo activo).
- **400** `codigo: "objetivo_no_autorizado"`: el objetivo salió de la lista blanca después de registrarse.

### `GET /api/escaneos?activoId={id}&limite={n}&estado={Pendiente|EnCurso|Terminado|Fallido}` — C, A
`estado` es opcional (la página Reportes usa `estado=Terminado`); un valor desconocido → **400** `validacion`.
- **200**: lista ordenada por `solicitadoEn` desc (límite por defecto 20, máximo 100). Cada elemento trae `id`, `activo {id, nombre, url, propietario}`, `estado`, `solicitadoEn`, `iniciadoEn`, `finalizadoEn`, `motivoFallo`, `totalHallazgos`, `conteoPorSeveridad {alta, media, baja, informativa}`, `perfil` (`Rapido` | `Completo`) y `progreso` (ver abajo).

  **`progreso`** (progreso por fases; también es la carga del evento SignalR `ProgresoEscaneo`):
  ```json
  { "fase": "Spider", "faseEtiqueta": "Spider", "progresoFase": 40, "progresoGlobal": 23, "urlsDescubiertas": 57,
    "faseIniciadaEn": "…", "faseFallo": null, "faseFalloEtiqueta": null,
    "fases": [ { "clave": "Preparacion", "etiqueta": "Preparación", "estado": "completada" },
               { "clave": "InicioSesion", "etiqueta": "Inicio de sesión", "estado": "omitida" }, … ] }
  ```
  - Fases en orden de ejecución: `Preparacion`, `InicioSesion`, `UrlsSemilla`, `Spider`, `SpiderAjax`, `AnalisisPasivo`, `EscaneoActivo`, `Normalizacion`, `AnalisisIA`. `InicioSesion`, `SpiderAjax` y `EscaneoActivo` pueden quedar `omitida` según el objetivo y el perfil.
  - `estado` de cada fase: `pendiente` | `en_curso` | `completada` | `omitida` | `fallida`.
  - `fase`, `faseEtiqueta` y `progresoFase` (0–100) solo tienen valor mientras el escaneo está `EnCurso`; `progresoFase` puede ser `null` si la fase no se puede medir. `urlsDescubiertas` = URLs del origen conocidas por ZAP (`null` hasta el primer conteo).
  - `progresoGlobal` (0–100): ponderado por la duración típica de cada fase aplicable; es monótono, no pasa de 99 mientras está en curso y vale 100 al terminar. Los escaneos anteriores a la migración `ProgresoFasesEscaneo` traen 0.
  - `faseFallo`/`faseFalloEtiqueta`: fase en la que falló un escaneo `Fallido` (null si falló antes de empezar a escanear). El `motivoFallo` añade el sufijo ` (fase: <etiqueta>)` en ese caso.

### `GET /api/escaneos/perfiles` — C, A
- **200**: perfiles de escaneo y si están disponibles en este entorno (la web habilita o no la opción Completo):
  ```json
  [ { "perfil": "Rapido", "disponible": true, "tiempoMaximoMinutos": 15 },
    { "perfil": "Completo", "disponible": false, "tiempoMaximoMinutos": 60 } ]
  ```

### `GET /api/escaneos/{id}` — C (propio), A
- **200**: el mismo objeto, más `alerta { id, estadoEnvio } | null`. Se audita como `ResultadoEscaneoConsultado`.
- **404**

### `GET /api/escaneos/{id}/hallazgos?severidad={Alta|Media|Baja|Informativa}&orden={severidad|prioridadIA}` — C (propio), A
- **200**:
  ```json
  [{ "id": "…", "nombre": "SQL Injection - SQLite", "descripcion": "…",
     "severidad": "Alta", "categoriaOwasp": "A05:2025 - Injection", "origenCategoria": "EtiquetaZap2025",
     "urlAfectada": "http://juice-shop:3000/rest/products/search?q=…", "recomendacion": "…",
     "metodoHttp": "GET", "parametro": "q", "cweId": 89, "ocurrencias": 1,
     "ia": { "estado": "Analizado", "prioridad": "Alta", "probabilidadFalsoPositivo": 0.08,
             "esPosibleFalsoPositivo": false, "justificacion": "…", "versionModelo": "rf-2026.11.1" } }]
  ```
  Si `ia.estado = "Pendiente"`, los demás campos de `ia` son `null`.
  - `orden=severidad` (por defecto): severidad desc y luego Prioridad IA desc.
  - `orden=prioridadIA`: Prioridad IA desc (las pendientes al final) y luego severidad desc.

  Nota: las categorías OWASP de los ejemplos son ilustrativas; los valores reales salen de las etiquetas de ZAP y de la tabla de mapeo.

### `GET /api/escaneos/{id}/reporte?formato={csv|pdf}` — C (propio), A
Reporte exportable de un escaneo **Terminado** (FR-037). Se audita `ReporteExportado` (recurso `escaneos/{id}/reporte.{csv|pdf}`).
- **200** con `Content-Disposition: attachment; filename=egida-escaneo-{yyyy-MM-dd}-{activo}.{ext}` (nombre saneado a `[a-z0-9-]`), `Cache-Control: no-store`, `X-Content-Type-Options: nosniff`.
  - `csv`: `text/csv; charset=utf-8`, UTF-8 **con BOM**, separador `;`, CRLF. Columnas: Severidad, Hallazgo, Categoría OWASP, URL afectada, Método, Parámetro, CWE, Ocurrencias, Prioridad IA, Probabilidad falso positivo, Posible falso positivo, Recomendación, Descripción, Evidencia, Activo, URL del activo, Perfil, Fecha del escaneo. Las celdas de texto que empiezan por `= + - @`, tabulador o CR se prefijan con `'` (CSV injection).
  - `pdf`: `application/pdf` (QuestPDF): encabezado ÉGIDA, datos del activo/escaneo/perfil, resumen por severidad y posibles FP, tabla de hallazgos (severidad, nombre/URL, categoría OWASP, Prioridad IA, posible FP, recomendación).
- **400** `validacion` (`errors.formato`): formato ausente o distinto de `csv`/`pdf`.
- **404**: no existe o es ajeno (se audita `AccesoDenegado`).
- **409** `codigo: "escaneo_no_terminado"`.

La web descarga con `fetch` + `Authorization` + `Blob`; el token nunca va en la URL.

## Alertas

### `GET /api/alertas?limite={n}` — C (propias), A
- **200**: `[{ "id", "escaneoId", "activo": {"id","nombre"}, "creadaEn", "totalAltas", "totalPosiblesFp", "resumen", "estadoEnvio", "destinatario": {"id","nombre"} }]`
- `estadoEnvio`: `Pendiente` | `Enviado` | `Fallido` | `Omitido` (el destinatario desactivó las alertas por correo: la alerta existe pero no se envía, FR-045).

## Auditoría

### `GET /api/auditoria?desde&hasta&accion&resultado&correo&pagina&tamano` — C (propios), A (todos)
Registro de auditoría paginado, orden por `fecha` desc (FR-035). C recibe solo los registros con `usuario_id` = él (aunque filtre por `correo` ajeno).
- `desde`/`hasta`: ISO 8601 (se comparan en UTC); `desde > hasta` → **400**.
- `accion`: una de `LoginExitoso, LoginFallido, CuentaBloqueada, ActivoRegistrado, EscaneoSolicitado, EscaneoSolicitadoPorAdmin, ResultadoEscaneoConsultado, AccesoDenegado, ReporteExportado, UsuarioCreado, UsuarioEditado, UsuarioActivado, UsuarioDesactivado, ContrasenaRestablecida, ContrasenaCambiada, PerfilActualizado, PreferenciasActualizadas`; otra → **400**.
- `resultado`: `Exito` | `Fallo` | `Denegado`; otro → **400**.
- `correo`: contiene (sin distinguir mayúsculas) sobre el correo del usuario o el correo intentado en el login.
- `pagina` ≥ 1 (def. 1); `tamano` 1..100 (def. 20; mayor → 100).
- **200**:
  ```json
  { "elementos": [ { "id": "…", "fecha": "…", "usuario": { "id": "…", "nombre": "…", "correo": "…" } | null,
                     "correoIntentado": "…" | null, "accion": "LoginExitoso", "recurso": "auth/login",
                     "resultado": "Exito", "ipOrigen": "…" } ],
    "pagina": 1, "tamano": 20, "total": 57 }
  ```

## Métricas

### `GET /api/metricas?desde&hasta` — C (propias), A (globales)
Agregados sobre los escaneos visibles **solicitados** en el rango; los hallazgos salen de los escaneos `Terminado` (FR-036). `desde > hasta` → **400**.
- **200**:
  ```json
  { "desde": null, "hasta": null,
    "porSeveridad": { "alta": 3, "media": 12, "baja": 20, "informativa": 8 },
    "porCategoria": [ { "codigo": "A01", "nombre": "Broken Access Control", "total": 0 }, … 10 elementos A01–A10 ],
    "evolucion": [ { "escaneoId": "…", "fecha": "…", "activo": "Juice Shop", "alta": 1, "media": 4, "baja": 6, "informativa": 2 } ],
    "duracionPorPerfil": [ { "perfil": "Rapido", "escaneos": 4, "promedioSegundos": 212.5 }, { "perfil": "Completo", "escaneos": 0, "promedioSegundos": null } ],
    "prioridadIA": { "alta": 2, "media": 5, "baja": 30, "pendiente": 6 },
    "totales": { "activos": 1, "escaneos": 5, "escaneosTerminados": 4, "escaneosFallidos": 1, "hallazgos": 43,
                 "hallazgosAnalizados": 37, "posiblesFalsosPositivos": 3, "porcentajePosiblesFp": 8.1 } }
  ```
  `evolucion`: últimos 50 escaneos terminados del rango en orden cronológico. Posible FP = probabilidad ≥ 0.5 entre los analizados.

## Usuarios — solo A (C recibe 403)

Objeto `UsuarioAdmin`: `{ "id", "nombre", "correo", "rol": "Cliente"|"Administrador", "activo", "recibirAlertasCorreo", "creadoEn", "bloqueadoHasta" }`.

### `GET /api/usuarios?rol&activo&busqueda`
- **200**: lista ordenada por nombre (máx. 500). `busqueda` contiene sobre nombre o correo; `rol` desconocido → **400**.

### `POST /api/usuarios`
Solicitud: `{ "nombre", "correo", "rol", "contrasena" }`. Política (FR-039): 12–128 caracteres con mayúscula, minúscula y dígito.
- **201** + `Location: /api/usuarios/{id}`. Se audita `UsuarioCreado`.
- **400** `validacion` (`errors.nombre|correo|rol|contrasena`). **409** `codigo: "correo_duplicado"`.

### `PUT /api/usuarios/{id}`
Solicitud: `{ "nombre", "rol" }`. **200** `UsuarioAdmin`. Cambiar el rol invalida los tokens vigentes de ese usuario.
- **409** `operacion_sobre_si_mismo` (quitarse el rol de administrador) | `ultimo_administrador`. **404**.

### `PUT /api/usuarios/{id}/estado`
Solicitud: `{ "activo": true|false }` (obligatorio; si falta → **400**). **200** `UsuarioAdmin`. Desactivar revoca los tokens vigentes (FR-041).
- **409** `operacion_sobre_si_mismo` (desactivarse) | `ultimo_administrador` (no pueden quedar 0 administradores activos). **404**.

### `PUT /api/usuarios/{id}/contrasena`
Solicitud: `{ "contrasena" }`. **204**. Levanta el bloqueo por intentos. Se audita `ContrasenaRestablecida`. **400** política, **404**.

Los rechazos por las reglas de administradores se auditan con resultado `Denegado`.

## Configuración

### `GET /api/perfil` — C, A
- **200** `{ "id", "nombre", "correo", "rol", "recibirAlertasCorreo" }`.

### `PUT /api/perfil` — C, A
Solicitud: `{ "nombre", "recibirAlertasCorreo"?: bool }` (si se omite la preferencia, no cambia). **200** el perfil. Audita `PerfilActualizado` y/o `PreferenciasActualizadas` solo si cambian. **400** nombre vacío o > 100.

### `PUT /api/perfil/contrasena` — C, A (límite de tasa "login")
Solicitud: `{ "contrasenaActual", "contrasenaNueva" }`. **204**.
- **400** `codigo: "contrasena_actual_incorrecta"` (`errors.contrasenaActual`; auditado `ContrasenaCambiada`/`Fallo`) | `validacion` (`errors.contrasenaNueva`: política o igual a la actual). **429**.

### `GET /api/configuracion/escaneo` — solo A
Parámetros de escaneo vigentes, solo lectura (FR-046). **Nunca** incluye usuario, contraseña, cuerpo de login, ruta del token ni tokens.
- **200**:
  ```json
  { "completoHabilitado": false,
    "perfiles": [ { "perfil": "Rapido", "disponible": true, "tiempoMaximoMinutos": 15, "politica": "egida-demo",
                    "reglasActivas": "40018,…", "reglasExcluidas": "", "intensidadAtaque": "LOW", "spiderAjax": true,
                    "escaneoActivo": true, "segundosSpider": 60, "segundosSpiderAjax": 60, "segundosEscaneoActivo": 120,
                    "segundosPasivo": 60 }, … ],
    "objetivos": [ { "nombre": "OWASP Juice Shop (pruebas)", "url": "http://juice-shop:3000", "urlsSemilla": 8,
                     "usarSpiderAjax": true, "autenticado": true, "tipoAutenticacion": "TokenBearer" } ] }
  ```
  `autenticado` = el objetivo tiene login configurado (tipo + URL); las credenciales solo las recibe el Worker.

## Dashboard

### `GET /api/dashboard` — C, A
Alcance por rol (FR-031).
- **200**:
  ```json
  { "totalActivos": 1,
    "escaneosRecientes": [ /* 5, mismo formato que /api/escaneos */ ],
    "hallazgosPorSeveridad": { "alta": 3, "media": 12, "baja": 20, "informativa": 8 },
    "alertasRecientes": [ /* 5, mismo formato que /api/alertas */ ] }
  ```

## Salud

### `GET /salud` — pública
- **200** `{ "estado": "ok" }`. Se usa en el `healthcheck` de Docker Compose.

## Seguridad transversal

- Fallback policy: autenticado. Cada endpoint declara `[Authorize(Roles = …)]` o `[AllowAnonymous]` explícitamente.
- Límite de tasa en `/api/auth/login` y `PUT /api/perfil/contrasena`: 10 solicitudes/min por IP (`Microsoft.AspNetCore.RateLimiting`).
- Revocación de tokens: en cada solicitud autenticada (`JwtBearerEvents.OnTokenValidated`, también al conectar a SignalR) se verifica que la cuenta siga activa y que el rol del token sea el vigente (`VerificadorSesiones`, caché en memoria de 30 s invalidada al desactivar/activar o cambiar el rol). Si no → **401**.
- Cabeceras de seguridad (CSP, `X-Content-Type-Options`, `Referrer-Policy`) aplicadas por nginx en `web`.
- Swagger/OpenAPI solo en `Development`.
