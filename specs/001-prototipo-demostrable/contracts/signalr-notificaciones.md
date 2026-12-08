# Contrato: hub SignalR de notificaciones

- **Ruta**: `/hubs/notificaciones`
- **Autenticación**: JWT por query `access_token` (solo en `/hubs/*`). Si no hay token válido, la conexión se rechaza.
- **Grupos**: al conectarse, el servidor agrega la conexión a `usuario-{id}`. Si el rol es Administrador, también a `administradores`. El cliente **no** puede unirse a grupos por su cuenta (el hub no expone métodos de cliente → servidor).

## Eventos servidor → cliente

Cada evento se envía al grupo `usuario-{propietarioDelActivo}` y al grupo `administradores`.

| Evento | Carga | Cuándo |
|---|---|---|
| `EscaneoActualizado` | `{ escaneoId, activoId, activo, estado, motivoFallo, totalHallazgos, totalAltas, faseFallo }` | Cada transición de estado (FR-017) |
| `ProgresoEscaneo` | `{ escaneoId, activoId, estado, progreso }` (`progreso` = `ProgresoEscaneoDto`, ver abajo) | Avance por fases de un escaneo `EnCurso`, con throttling |
| `HallazgosAnalizados` | `{ escaneoId, analizados, pendientes }` | Al terminar el análisis IA o un reintento (FR-025) |
| `AlertaCreada` | `{ alertaId, escaneoId, totalAltas }` | Al crear una alerta (FR-027) |
| `AlertaEnvioActualizado` | `{ alertaId, estadoEnvio }` | Al enviarse o fallar definitivamente el correo |

Los eventos son **avisos de invalidación**: el frontend vuelve a pedir los datos por REST (TanStack Query `invalidateQueries`). Así no se duplica la lógica de autorización en el hub y el dashboard se actualiza solo (FR-032). **Excepción**: `ProgresoEscaneo` trae el progreso completo y el frontend lo aplica directamente en la caché (`setQueriesData` sobre las consultas que contienen ese escaneo: detalle, lista y `escaneosRecientes` del dashboard), sin GET; solo afecta a escaneos que en caché siguen `Pendiente`/`EnCurso`.

### Campos de `EscaneoActualizado`

- `activo`: nombre del activo (para avisos sin otra consulta).
- `totalAltas`: hallazgos de severidad Alta (0 salvo en `Terminado`).
- `faseFallo`: clave de la fase en la que falló (`Fallido`), o `null` (falló antes de escanear o no es un fallo). `motivoFallo` lleva entonces el sufijo ` (fase: <etiqueta>)`.

### Evento `ProgresoEscaneo`

```json
{ "escaneoId": "…", "activoId": "…", "estado": "EnCurso",
  "progreso": { "fase": "EscaneoActivo", "faseEtiqueta": "Escaneo activo", "progresoFase": 35, "progresoGlobal": 61,
                "urlsDescubiertas": 142, "faseIniciadaEn": "…", "faseFallo": null, "faseFalloEtiqueta": null,
                "fases": [ { "clave": "Preparacion", "etiqueta": "Preparación", "estado": "completada" }, … ] } }
```

- `progreso` tiene el mismo formato que el campo `progreso` de `GET /api/escaneos` (ver [api-rest.md](api-rest.md)).
- **Throttling** (Worker, `ReportadorProgresoEscaneo`): como máximo **un evento cada 2 s por escaneo** y solo si algo cambió; lo que llega dentro del intervalo se guarda en la entidad y sale en el siguiente reporte fuera de él. Se fuerza (sin esperar) al empezar (`Preparacion`) y al pasar a `AnalisisIA`. Cada evento persiste antes el progreso en la fila del escaneo, así un GET posterior ve lo mismo.
- El conteo de URLs consulta ZAP como mucho cada 6 s.
- Un fallo al guardar o publicar el progreso se registra como advertencia y **nunca** falla el escaneo.
- No hay evento de progreso al terminar o fallar: el estado final llega por `EscaneoActualizado` (al terminar, `progresoGlobal` = 100 en REST).
- Carga típica ~1 KB, por debajo del límite de 8000 bytes de `NOTIFY`.

## Origen de los eventos

El Worker emite `NOTIFY egida_eventos, '{"tipo":"EscaneoActualizado","propietarioId":"…","datos":{…}}'`. El `ReenviadorEventos` de la API escucha con `LISTEN egida_eventos` y reenvía (ver [research.md](../research.md) R5). Si la conexión LISTEN se cae, se reconecta con backoff. Entretanto, el frontend sigue funcionando al recargar.

Reconexión del cliente: `withAutomaticReconnect()`. Al reconectar, el cliente invalida todas sus consultas.
