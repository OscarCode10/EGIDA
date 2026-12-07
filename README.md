# ÉGIDA

Prototipo de tesis de una plataforma de escaneo de seguridad de aplicaciones web (DAST). Un cliente registra sus activos (solo URL de una lista blanca del entorno aislado) y solicita escaneos. El Worker los ejecuta con OWASP ZAP, clasifica los hallazgos en 4 severidades y en OWASP Top 10:2025, los prioriza con un microservicio de IA (Prioridad IA y probabilidad de falso positivo) y envía una alerta por correo si hay hallazgos de severidad Alta. La web muestra todo en tiempo real con SignalR.

Especificación y guion de la demo: [specs/001-prototipo-demostrable/quickstart.md](specs/001-prototipo-demostrable/quickstart.md) (plan en [plan.md](specs/001-prototipo-demostrable/plan.md)).

## Requisitos

- Docker Desktop (WSL 2 en Windows 11) con al menos 6 GB de RAM asignados.
- Puertos libres: 5173 (web) y 5080 (API).
- Una cuenta SMTP real para las alertas (por defecto Gmail con contraseña de aplicación).
- Solo para correr pruebas fuera de Docker: .NET SDK 10, Python 3.12 con [uv](https://docs.astral.sh/uv/) y Node 22 LTS (mínimo 20.19).

## Levantar el sistema

La configuración va en `.env` (plantilla: `.env.example`). En esta rama el `.env` se versiona a propósito para que el equipo comparta el mismo entorno de demo; no copies sus valores a otros sitios.

```powershell
docker compose up -d --build
```

```powershell
docker compose ps
```

Todos los servicios deben quedar `running` / `healthy` (ZAP puede tardar unos 60 s). Para apagar: `docker compose down` (agrega `-v` para borrar también los datos de PostgreSQL).

| Servicio | URL |
|---|---|
| Web (React) | http://localhost:5173 |
| API REST | http://localhost:5080 (salud: `/salud`) |
| Hub SignalR | http://localhost:5080/hubs/notificaciones |

PostgreSQL, ZAP, Juice Shop y egida-ia no publican puertos; solo se alcanzan desde la red interna de Docker.

Publicar solo la web por Internet (sustentación, Cloudflare Tunnel): [docs/despliegue-sustentacion.md](docs/despliegue-sustentacion.md).

### Perfil de escaneo Completo (opcional)

Por defecto solo existe el perfil **Rápido** (política reducida, ~85 s contra Juice Shop). El perfil **Completo** (todas las reglas activas, intensidad media, sin spider AJAX, tiempo máximo 60 min; suele tardar 20–40 min) corre en un carril propio con su propia instancia de ZAP (`zap-completo`, ~+1.5 GB de RAM), así que no retrasa a los escaneos Rápidos. Para habilitarlo:

1. En `.env`, `EGIDA_COMPLETO_HABILITADO=true` (se aplica a `api` y `worker` como `Egida__Escaneo__Perfiles__Completo__Habilitado`).
2. Levantar con el profile:

```powershell
docker compose --profile completo up -d --build
```

Sin el profile y con la variable en `false` (valor por defecto), la web muestra "No disponible en este entorno" y la API responde 400 `perfil_no_disponible`. Para volver al modo base: `docker compose --profile completo stop zap-completo`, poner la variable en `false` y `docker compose up -d`. Si quedaran escaneos Completo pendientes al arrancar el Worker sin carril Completo, se marcan como fallidos ("Perfil de escaneo no disponible") para no bloquear el activo.

Parámetros por perfil (`Egida:Escaneo:Perfiles:{Rapido|Completo}:...`): `Politica`, `ReglasActivas` (IDs separados por comas o `todas`), `ReglasExcluidas` (Completo: `40026`, DOM XSS, que abre un navegador headless), `IntensidadAtaque`, `SpiderAjax`, `TiempoMaximoMinutos`, `SegundosSpider`, `SegundosSpiderAjax`, `EscaneoActivo`, `SegundosEscaneoActivo`, `SegundosPasivo`. Las claves antiguas `Egida:Escaneo:SegundosSpider` etc. pasaron a `Egida:Escaneo:Perfiles:Rapido:...`. URL del ZAP de cada carril: `Zap:Url` (Rápido) y `Zap:UrlCompleto` (por defecto `http://zap-completo:8080`).

## Usuarios semilla

La API los crea al arrancar:

| Rol | Correo por defecto |
|---|---|
| Administrador | `admin@egida.test` |
| Cliente | `cliente@egida.test` |

Las contraseñas no se documentan aquí: se definen en `.env` (`SEMILLA_ADMIN_CONTRASENA`, `SEMILLA_CLIENTE_CONTRASENA`), que llegan a la API como `Semilla__AdminContrasena` y `Semilla__ClienteContrasena`. Los correos se pueden cambiar con `SEMILLA_ADMIN_CORREO` y `SEMILLA_CLIENTE_CORREO` para recibir las alertas en una bandeja real.

## Arquitectura (contenedores)

```mermaid
flowchart LR
  U((Navegador)) -->|5173| WEB[web<br/>nginx + React]
  WEB -->|/api, /hubs| API[api<br/>ASP.NET Core 10<br/>REST + SignalR]
  U -.->|5080| API
  API --> DB[(postgres 17)]
  DB -. LISTEN/NOTIFY .-> API
  WK[worker<br/>.NET 10] --> DB
  WK -->|API REST| ZAP[zap<br/>OWASP ZAP]
  WK -.->|API REST, profile completo| ZAPC[zap-completo<br/>OWASP ZAP]
  ZAPC -.->|escaneo| JS
  WK -->|POST /analizar| IA[egida-ia<br/>FastAPI + scikit-learn]
  WK -->|SMTP| MAIL[[Servidor SMTP externo]]
  ZAP -->|escaneo| JS[juice-shop<br/>objetivo autorizado]

  subgraph red-app
    WEB
    API
    DB
    WK
    IA
    ZAP
  end
  subgraph red-objetivos [red-objetivos: internal, sin Internet]
    JS
  end
```

- **api**: autenticación JWT por roles, activos, solicitud de escaneos (responde 202 y encola), consultas y dashboard. Migra la base y siembra usuarios al arrancar.
- **worker**: toma escaneos pendientes por carril (Rápido siempre; Completo si está habilitado, en paralelo y con su propio ZAP), ejecuta ZAP, clasifica hallazgos, llama a la IA (con reintentos si no está disponible) y envía alertas por correo (outbox con 3 intentos).
- **egida-ia**: modelo RandomForest entrenado con un dataset sintético; asigna Prioridad IA y probabilidad de falso positivo.
- Los eventos de tiempo real viajan por `LISTEN/NOTIFY` de PostgreSQL desde el Worker hasta la API, que los reenvía por SignalR.

## Pruebas

Desde la raíz del repo, un comando a la vez:

```powershell
dotnet test Egida.slnx
```

Las pruebas de integración de la API usan Testcontainers, así que Docker debe estar en marcha.

```powershell
cd egida-ia
```

```powershell
uv run pytest
```

```powershell
cd ..\egida-web
```

```powershell
npm ci
```

```powershell
npm run lint
```

```powershell
npm run build
```

El pipeline de CI (`.github/workflows/ci.yml`) ejecuta lo mismo, además de `dotnet list package --vulnerable`, `pip-audit`, CodeQL (C#, Python, JS/TS) y la revisión de dependencias en los pull request.

## Módulos de la web

| Página | Quién | Qué hace |
|---|---|---|
| Auditoría | Cliente (lo suyo) y Administrador (todo) | Registro de seguridad paginado con filtros por fechas, acción, resultado y correo (`GET /api/auditoria`). |
| Métricas | Cliente (lo suyo) y Administrador (global) | Gráficas (Recharts) por severidad, categoría OWASP A01–A10, evolución por escaneo, duración por perfil, Prioridad IA y % de posibles falsos positivos (`GET /api/metricas`). |
| Reportes | Propietario y Administrador | Descarga CSV/PDF de escaneos terminados (ver abajo). |
| Usuarios | Solo Administrador | Alta, edición de nombre y rol, activar/desactivar y restablecer contraseña (`/api/usuarios`). |
| Configuración | Todos | Nombre, cambio de contraseña y preferencia "recibir alertas por correo"; el Administrador ve además los parámetros de escaneo vigentes en solo lectura (sin credenciales). |

### Usuarios y sesiones

- Contraseñas creadas o cambiadas en la web: 12–128 caracteres con mayúscula, minúscula y dígito.
- Un administrador no puede desactivarse ni quitarse el rol a sí mismo, y nunca quedan 0 administradores activos (409 `operacion_sobre_si_mismo` / `ultimo_administrador`).
- Un usuario desactivado recibe el mismo mensaje genérico que con credenciales inválidas (auditado como `Denegado`).
- **Revocación de tokens**: en cada solicitud autenticada la API comprueba que la cuenta siga activa y que el rol del token sea el vigente (`VerificadorSesiones`, en `JwtBearerEvents.OnTokenValidated`). El estado se cachea 30 s en memoria y se invalida al desactivar, activar o cambiar el rol, así que con una sola instancia de la API el efecto es inmediato; con varias instancias tardaría como máximo 30 s (habría que usar una caché distribuida). Las conexiones SignalR ya abiertas no se cierran solas: solo se rechaza la siguiente reconexión.
- La migración `UsuariosActivoPreferencias` agrega `usuarios.activo` y `usuarios.recibir_alertas_correo` (DEFAULT `true`); la API la aplica sola al arrancar.

### Alertas sin correo

Si un usuario desactiva "recibir alertas por correo", sus alertas se siguen creando y se ven en la web con el estado **Correo omitido** (`EstadoEnvio.Omitido`); el Worker no las envía. Si la preferencia cambia antes del envío, se respeta la vigente.

## Reportes exportables

Cada escaneo **Terminado** se puede exportar desde la página *Reportes* o desde el detalle del escaneo (`GET /api/escaneos/{id}/reporte?formato=csv|pdf`; propietario del activo o Administrador; se audita como `ReporteExportado`).

- **CSV**: UTF-8 con BOM, separador `;` (Excel en español) y protección contra *CSV/formula injection*: las celdas de texto que empiezan por `=`, `+`, `-`, `@`, tabulador o retorno de carro se prefijan con `'`.
- **PDF**: generado con [QuestPDF](https://www.questpdf.com/). La licencia **Community** se declara explícitamente en `GeneradorPdfQuestPdf` (`QuestPDF.Settings.License = LicenseType.Community`). Es gratuita para uso académico, personas, ONG y empresas con ingresos brutos anuales inferiores a 1 M USD; un uso comercial por encima de ese umbral requiere una licencia de pago (revisar los términos de QuestPDF antes de llevarlo a producción).
- La web descarga con `fetch` + cabecera `Authorization` + `Blob` (el token nunca viaja en la URL).

## Limitaciones del escaneo

- **Escaneo autenticado** (opcional por objetivo, `Egida:Escaneo:Objetivos:{i}:Autenticacion`): ÉGIDA inicia sesión a través de ZAP y añade la cabecera `Authorization: Bearer ...` (o `Cookie`) con una regla del *replacer* limitada al origen; la regla se elimina al terminar, también ante error o tiempo excedido. Las credenciales llegan por `.env` (`JUICE_USUARIO`, `JUICE_CONTRASENA`) y solo las recibe el Worker. Si el login falla, el escaneo continúa **sin sesión** y solo queda un aviso en el log del Worker (la interfaz todavía no lo muestra).
- El token no se renueva durante el escaneo (si caduca, el resto se hace sin sesión efectiva) y las rutas de logout o cambio de contraseña se excluyen por configuración (`RutasExcluidas`).
- **Spider AJAX** (opcional, `UsarSpiderAjax`; tiempo en `Egida:Escaneo:Perfiles:Rapido:SegundosSpiderAjax`, 60 s por defecto; desactivado en el perfil Completo) con Firefox headless de ZAP. La sesión llega por cabecera, pero la SPA no tiene el token en `localStorage`/cookie, así que su interfaz navega como usuario anónimo (en Juice Shop, `/rest/user/whoami` lee la cookie y devuelve un usuario vacío). Las rutas autenticadas se cubren con URL semilla (`/api/Cards`, `/rest/basket/2`).
- El spider AJAX genera ruido de `socket.io` (alertas "Session ID in URL Rewrite" de severidad Media).
- ZAP necesita más memoria por el navegador: `mem_limit: 2560m` (antes 1536m).

## Trabajo futuro

- Cola de trabajos con **Hangfire** en lugar del sondeo de PostgreSQL.
- **Redis** como backplane de SignalR y caché para escalar horizontalmente.
- Mostrar en la interfaz el aviso "escaneo sin sesión" cuando falla el login (requiere un campo nuevo en `escaneos`), renovar el token durante escaneos largos e inyectar la sesión en el navegador del spider AJAX (script de autenticación de ZAP).
- Despliegue en la nube (fuera del alcance del prototipo).
