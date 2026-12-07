# Despliegue para la sustentación (Cloudflare Tunnel)

Durante la sustentación el PC del equipo actúa como servidor y **solo la web** (nginx + React, servicio `web`) se publica en Internet mediante un *named tunnel* de Cloudflare con dominio propio. La API, PostgreSQL, ZAP, Juice Shop y egida-ia siguen sin exponerse; la web hace de proxy hacia la API (`/api`, `/hubs`).

```
Navegador --HTTPS--> Cloudflare --túnel saliente--> cloudflared --HTTP--> web (nginx) --> api
```

El túnel es una conexión **saliente** desde `cloudflared`: no hay que abrir puertos en el router ni en el firewall de Windows.

## 1. Crear el tunnel con dominio (una sola vez)

Requisito: el dominio debe estar agregado a la cuenta de Cloudflare (DNS gestionado por Cloudflare, nameservers cambiados en el registrador y zona en estado *Active*).

1. Panel de Cloudflare → **Zero Trust** → **Networks** → **Tunnels** → **Create a tunnel**.
2. Tipo **Cloudflared**; nombre, por ejemplo, `egida-sustentacion`.
3. En *Install and run a connector* elige Docker y **copia solo el token** (la cadena larga después de `--token`). No ejecutes el comando que muestra el panel: el contenedor lo levanta el compose.
4. Pega el token en `.env`: `CLOUDFLARE_TUNNEL_TOKEN=<token>`.
5. Pestaña **Public Hostname** → *Add a public hostname*:
   - Subdomain: `egida` · Domain: `<tu dominio>`
   - Service: Type **HTTP**, URL **`web:80`** (nombre del servicio en la red de Docker, no `localhost`).
6. En `.env`:
   - `EGIDA_DOMINIO=egida.<tu dominio>` (lo muestra el script).
   - `EGIDA_URL_PUBLICA=https://egida.<tu dominio>` (enlace del correo de alerta).

> Si el token se filtra, en el panel: Tunnel → *Refresh token* (o borra el tunnel y crea otro) y actualiza `.env`.

## 2. Arrancar

Desde la raíz del repo, en PowerShell (5.1 o 7):

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\demo.ps1 -Build
```

- Con `CLOUDFLARE_TUNNEL_TOKEN` usa el named tunnel (profile `tunel`) y muestra `https://<EGIDA_DOMINIO>`.
- Sin token usa un **quick tunnel** (profile `tunel-rapido`) y muestra una URL aleatoria `https://*.trycloudflare.com` (sin garantías de disponibilidad; solo para probar).
- `-Build` reconstruye imágenes (omítelo si no cambió el código). `-Dominio egida.midominio.com` sobrescribe `EGIDA_DOMINIO`.
- `-Completo` levanta además `zap-completo` (requiere `EGIDA_COMPLETO_HABILITADO=true` en `.env` y ~1.5 GB más de RAM).

Equivalente manual (sin el script):

```powershell
docker compose -f docker-compose.yml -f docker-compose.demo.yml --profile tunel up -d --build
```

En modo demo (`docker-compose.demo.yml`) la API **no** se publica en el host (5080 cerrado) y la web solo escucha en `127.0.0.1:5173` (plan B local, no accesible desde la LAN).

Cerrar el túnel y volver al modo base:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\demo.ps1 -Detener
```

## 3. Checklist del día

- [ ] Portátil conectado a la corriente; plan de energía en *Alto rendimiento*.
- [ ] Suspensión e hibernación de Windows **desactivadas** (Configuración → Sistema → Inicio/apagado y suspensión → *Nunca*), también al cerrar la tapa si se usa proyector externo.
- [ ] Docker Desktop configurado para iniciarse al iniciar sesión, con ≥ 6 GB de RAM asignados.
- [ ] Actualizaciones de Windows pausadas ese día.
- [ ] Red estable (cable si es posible). El túnel solo necesita salida HTTPS/QUIC.
- [ ] Arrancar con `scripts\demo.ps1` y abrir la URL pública desde **otro dispositivo** (p. ej. el celular con datos móviles).
- [ ] **Escaneo de prueba 30 min antes** (perfil Rápido contra Juice Shop) y confirmar que llega el correo de alerta.
- [ ] Plan B abierto en una pestaña: `http://localhost:5173` (funciona aunque falle Internet o Cloudflare).
- [ ] Al terminar: `scripts\demo.ps1 -Detener` para **cerrar el túnel** (no dejar la URL pública abierta).

## 4. Seguridad

- **Solo la web queda expuesta.** La API, la base de datos, ZAP y la IA no publican puertos en modo demo.
- **IP real del cliente y límite de intentos de login** (10/min por IP): nginx toma `CF-Connecting-IP` solo cuando la conexión viene de `cloudflared` (IPs fijas `172.30.10.11/12` en la red `red-app`, subred `172.30.10.0/24`) y la API acepta `X-Forwarded-For` solo desde nginx (`Egida__ProxiesConfiables__0: 172.30.10.10`). Un `X-Forwarded-For` inventado por el cliente no evade el límite. Si cambias la subred o las IPs fijas, actualiza `docker-compose.yml`, `docker-compose.demo.yml` y `egida-web/nginx.conf` a la vez.
- **Credenciales**: el `.env` se versiona a propósito para que el equipo comparta el entorno de demo. Si el repositorio es (o pasa a ser) público, cambia **antes** de publicar la web las contraseñas semilla, `JWT_CLAVE`, `POSTGRES_PASSWORD`, `ZAP_API_KEY` y la contraseña SMTP, y no subas el token del túnel (quien lo tenga puede conectar su propio conector a tu dominio).
- **Cloudflare Access (opcional)**: para restringir quién entra, en Zero Trust → Access → Applications → *Self-hosted* con el hostname `egida.<dominio>` y una política (por ejemplo, correos del jurado y del equipo con código de un solo uso). Agrega una pantalla de login antes de llegar a ÉGIDA.
- El quick tunnel genera una URL pública sin control de acceso; úsalo solo para pruebas breves y ciérralo después.
- El objetivo escaneable sigue limitado a la lista blanca interna (Juice Shop en `red-objetivos`, sin Internet): exponer la web no permite escanear sitios de terceros.
