// Cliente HTTP: agrega el JWT, interpreta ProblemDetails y redirige al login ante 401.

const CLAVE_TOKEN = "egida.token";
const CLAVE_USUARIO = "egida.usuario";

let tokenEnMemoria: string | null = leer(CLAVE_TOKEN);

function leer(clave: string): string | null {
  try {
    return sessionStorage.getItem(clave);
  } catch {
    return null;
  }
}

export function guardarSesion(token: string, usuarioJson: string) {
  tokenEnMemoria = token;
  try {
    sessionStorage.setItem(CLAVE_TOKEN, token);
    sessionStorage.setItem(CLAVE_USUARIO, usuarioJson);
  } catch {
    /* sin almacenamiento: queda solo en memoria */
  }
}

export function borrarSesion() {
  tokenEnMemoria = null;
  try {
    sessionStorage.removeItem(CLAVE_TOKEN);
    sessionStorage.removeItem(CLAVE_USUARIO);
  } catch {
    /* nada */
  }
}

export const obtenerToken = () => tokenEnMemoria;
export const usuarioGuardado = () => leer(CLAVE_USUARIO);

export class ErrorApi extends Error {
  constructor(
    public estado: number,
    public codigo: string,
    mensaje: string,
    public errores?: Record<string, string[]>,
  ) {
    super(mensaje);
  }
}

let alNoAutorizado: (() => void) | null = null;
export const registrarAlNoAutorizado = (f: () => void) => (alNoAutorizado = f);

/** fetch con JWT: ante 401 cierra la sesión y ante error lanza ErrorApi con el ProblemDetails. */
async function solicitar(ruta: string, opciones: RequestInit = {}): Promise<Response> {
  const cabeceras = new Headers(opciones.headers);
  if (opciones.body) cabeceras.set("Content-Type", "application/json");
  if (tokenEnMemoria) cabeceras.set("Authorization", `Bearer ${tokenEnMemoria}`);

  const r = await fetch(ruta, { ...opciones, headers: cabeceras });
  if (r.status === 401 && !ruta.endsWith("/auth/login")) {
    borrarSesion();
    alNoAutorizado?.();
  }
  if (!r.ok) {
    let cuerpo: { title?: string; codigo?: string; errors?: Record<string, string[]> } = {};
    try {
      cuerpo = await r.json();
    } catch {
      /* sin cuerpo */
    }
    throw new ErrorApi(r.status, cuerpo.codigo ?? "error", cuerpo.title ?? `Error ${r.status}`, cuerpo.errors);
  }
  return r;
}

export async function api<T>(ruta: string, opciones: RequestInit = {}): Promise<T> {
  const r = await solicitar(ruta, opciones);
  if (r.status === 204) return undefined as T;
  return (await r.json()) as T;
}

/** Nombre del archivo de Content-Disposition (filename* RFC 5987 o filename). */
function nombreArchivo(disposicion: string | null): string | null {
  if (!disposicion) return null;
  const extendido = /filename\*=UTF-8''([^;]+)/i.exec(disposicion);
  if (extendido) return decodeURIComponent(extendido[1]);
  const simple = /filename="?([^";]+)"?/i.exec(disposicion);
  return simple ? simple[1] : null;
}

/**
 * Descarga un archivo protegido: fetch con el token en la cabecera Authorization (nunca en la URL) y Blob.
 */
export async function descargar(ruta: string, nombrePorDefecto: string): Promise<void> {
  const r = await solicitar(ruta);
  const blob = await r.blob();
  const url = URL.createObjectURL(blob);
  const enlace = document.createElement("a");
  enlace.href = url;
  enlace.download = nombreArchivo(r.headers.get("Content-Disposition")) ?? nombrePorDefecto;
  document.body.appendChild(enlace);
  enlace.click();
  enlace.remove();
  setTimeout(() => URL.revokeObjectURL(url), 10_000);
}
