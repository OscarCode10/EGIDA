import type { PerfilEscaneo } from "../api/tipos";
/** Utilidades de formato compartidas por las páginas. */

export const fecha = (iso: string | null | undefined) =>
  iso ? new Date(iso).toLocaleString("es-CO", { dateStyle: "medium", timeStyle: "short" }) : "—";

export function duracion(inicio: string | null, fin: string | null) {
  if (!inicio || !fin) return "—";
  const s = Math.round((new Date(fin).getTime() - new Date(inicio).getTime()) / 1000);
  return s >= 60 ? `${Math.floor(s / 60)} min ${s % 60} s` : `${s} s`;
}

export const ROTULO_PERFIL: Record<PerfilEscaneo, string> = { Rapido: "Rápido", Completo: "Completo" };
