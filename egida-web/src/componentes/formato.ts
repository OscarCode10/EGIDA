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

/** Acciones de auditoría (AccionesAuditoria) en lenguaje natural. */
export const ROTULO_ACCION: Record<string, string> = {
  LoginExitoso: "Inicio de sesión",
  LoginFallido: "Inicio de sesión fallido",
  CuentaBloqueada: "Cuenta bloqueada",
  ActivoRegistrado: "Activo registrado",
  EscaneoSolicitado: "Escaneo solicitado",
  EscaneoSolicitadoPorAdmin: "Escaneo solicitado por administrador",
  ResultadoEscaneoConsultado: "Resultado de escaneo consultado",
  AccesoDenegado: "Acceso denegado",
  ReporteExportado: "Reporte exportado",
  UsuarioCreado: "Usuario creado",
  UsuarioEditado: "Usuario editado",
  UsuarioActivado: "Usuario activado",
  UsuarioDesactivado: "Usuario desactivado",
  ContrasenaRestablecida: "Contraseña restablecida",
  ContrasenaCambiada: "Contraseña cambiada",
  PerfilActualizado: "Perfil actualizado",
  PreferenciasActualizadas: "Preferencias actualizadas",
};

export const ROTULO_RESULTADO: Record<string, string> = { Exito: "Éxito", Fallo: "Fallo", Denegado: "Denegado" };

/** "2026-12-06" (input date, hora local) -> ISO UTC del inicio o del final de ese día. */
export function limiteDia(dia: string, final: boolean) {
  return new Date(`${dia}T${final ? "23:59:59.999" : "00:00:00"}`).toISOString();
}
