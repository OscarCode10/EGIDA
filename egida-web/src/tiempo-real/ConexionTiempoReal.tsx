import { useEffect, useState } from "react";
import { HubConnectionBuilder, HubConnectionState, LogLevel } from "@microsoft/signalr";
import { useQueryClient } from "@tanstack/react-query";
import { obtenerToken } from "../api/cliente";
import type { EventoProgresoEscaneo } from "../api/tipos";
import { useSesion } from "../autenticacion/ContextoSesion";

const EVENTOS = ["EscaneoActualizado", "HallazgosAnalizados", "AlertaCreada", "AlertaEnvioActualizado"];

/** Avance por fases (llega cada ~2 s por escaneo): se aplica en la caché, sin volver a pedir por REST. */
const EVENTO_PROGRESO = "ProgresoEscaneo";

/**
 * Devuelve una copia de `datos` con el `progreso` del escaneo del evento actualizado, o `undefined` si esa
 * consulta no lo contiene (react-query no la toca). Cubre un escaneo suelto (detalle), listas de escaneos y
 * objetos con listas (p. ej. `escaneosRecientes` del dashboard). Solo afecta escaneos aún no finalizados.
 */
function conProgreso(datos: unknown, evento: EventoProgresoEscaneo): unknown {
  if (Array.isArray(datos)) {
    let cambio = false;
    const nuevos = datos.map((x) => {
      const r = conProgreso(x, evento);
      if (r === undefined) return x;
      cambio = true;
      return r;
    });
    return cambio ? nuevos : undefined;
  }
  if (!datos || typeof datos !== "object") return undefined;
  const o = datos as Record<string, unknown>;
  if (o.id === evento.escaneoId && "progreso" in o) {
    return o.estado === "EnCurso" || o.estado === "Pendiente" ? { ...o, progreso: evento.progreso } : undefined;
  }
  let copia: Record<string, unknown> | undefined;
  for (const [clave, valor] of Object.entries(o)) {
    if (!Array.isArray(valor)) continue;
    const r = conProgreso(valor, evento);
    if (r !== undefined) (copia ??= { ...o })[clave] = r;
  }
  return copia;
}

/**
 * Conexión SignalR (contracts/signalr-notificaciones.md). Los eventos son avisos de invalidación:
 * se vuelven a pedir los datos por REST. Excepción: ProgresoEscaneo actualiza la caché directamente
 * (setQueryData) para no hacer un GET cada 2 s. Al reconectar se invalida todo.
 */
export function useTiempoReal() {
  const { usuario } = useSesion();
  const cliente = useQueryClient();
  const [conectado, setConectado] = useState(false);

  useEffect(() => {
    if (!usuario) return;
    const conexion = new HubConnectionBuilder()
      .withUrl("/hubs/notificaciones", { accessTokenFactory: () => obtenerToken() ?? "" })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();

    for (const evento of EVENTOS) {
      conexion.on(evento, () => cliente.invalidateQueries());
    }
    conexion.on(EVENTO_PROGRESO, (evento: EventoProgresoEscaneo) => {
      if (!evento?.escaneoId || !evento.progreso) return;
      cliente.setQueriesData({}, (datos: unknown) => conProgreso(datos, evento));
    });
    conexion.onreconnecting(() => setConectado(false));
    conexion.onreconnected(() => {
      setConectado(true);
      cliente.invalidateQueries();
    });
    conexion.onclose(() => setConectado(false));

    conexion
      .start()
      .then(() => setConectado(conexion.state === HubConnectionState.Connected))
      .catch(() => setConectado(false));

    return () => {
      conexion.stop();
    };
  }, [usuario, cliente]);

  return conectado;
}
