// Tipos de contracts/api-rest.md

export type Rol = "Administrador" | "Cliente";
export type Severidad = "Alta" | "Media" | "Baja" | "Informativa";
export type PrioridadIA = "Alta" | "Media" | "Baja";
export type EstadoEscaneo = "Pendiente" | "EnCurso" | "Terminado" | "Fallido";
export type EstadoEnvio = "Pendiente" | "Enviado" | "Fallido" | "Omitido";
export type PerfilEscaneo = "Rapido" | "Completo";

/** GET /api/escaneos/perfiles: el Completo solo está disponible si su carril está habilitado. */
export interface PerfilDisponible {
  perfil: PerfilEscaneo;
  disponible: boolean;
  tiempoMaximoMinutos: number;
}

export interface Usuario {
  id: string;
  nombre: string;
  correo: string;
  rol: Rol;
}

export interface RespuestaLogin {
  token: string;
  expiraEn: string;
  usuario: Usuario;
}

export interface Persona {
  id: string;
  nombre: string;
}

export interface ObjetivoPermitido {
  nombre: string;
  url: string;
}

export interface Activo {
  id: string;
  nombre: string;
  url: string;
  propietario: Persona;
  creadoEn: string;
  ultimoEscaneo: { id: string; estado: EstadoEscaneo; finalizadoEn: string | null } | null;
}

export interface ConteoSeveridad {
  alta: number;
  media: number;
  baja: number;
  informativa: number;
}

export interface Escaneo {
  id: string;
  activo: { id: string; nombre: string; url: string; propietario: Persona };
  estado: EstadoEscaneo;
  solicitadoEn: string;
  iniciadoEn: string | null;
  finalizadoEn: string | null;
  motivoFallo: string | null;
  totalHallazgos: number;
  conteoPorSeveridad: ConteoSeveridad;
  solicitadoPor: { id: string; nombre: string; rol: Rol };
  alerta: { id: string; estadoEnvio: EstadoEnvio } | null;
  perfil: PerfilEscaneo;
  progreso: ProgresoEscaneoDto;
}

/** Estado de una fase en el stepper del progreso. */
export type EstadoFase = "pendiente" | "en_curso" | "completada" | "omitida" | "fallida";

export interface FaseProgresoDto {
  clave: string;
  etiqueta: string;
  estado: EstadoFase;
}

/** Progreso por fases (GET /api/escaneos[/{id}] y carga del evento SignalR ProgresoEscaneo). */
export interface ProgresoEscaneoDto {
  fase: string | null;
  faseEtiqueta: string | null;
  progresoFase: number | null;
  progresoGlobal: number;
  urlsDescubiertas: number | null;
  faseIniciadaEn: string | null;
  faseFallo: string | null;
  faseFalloEtiqueta: string | null;
  fases: FaseProgresoDto[];
}

/** Carga del evento SignalR ProgresoEscaneo. */
export interface EventoProgresoEscaneo {
  escaneoId: string;
  activoId: string;
  estado: EstadoEscaneo;
  progreso: ProgresoEscaneoDto;
}

export interface Hallazgo {
  id: string;
  nombre: string;
  descripcion: string;
  severidad: Severidad;
  categoriaOwasp: string;
  origenCategoria: string;
  urlAfectada: string;
  recomendacion: string;
  metodoHttp: string | null;
  parametro: string | null;
  evidencia: string | null;
  cweId: number | null;
  ocurrencias: number;
  ia: {
    estado: "Analizado" | "Pendiente";
    prioridad: PrioridadIA | null;
    probabilidadFalsoPositivo: number | null;
    esPosibleFalsoPositivo: boolean | null;
    justificacion: string | null;
    versionModelo: string | null;
  };
}

export interface Alerta {
  id: string;
  escaneoId: string;
  activo: { id: string; nombre: string };
  creadaEn: string;
  totalAltas: number;
  totalPosiblesFp: number;
  resumen: string;
  estadoEnvio: EstadoEnvio;
  destinatario: Persona;
}

export interface Dashboard {
  totalActivos: number;
  escaneosRecientes: Escaneo[];
  hallazgosPorSeveridad: ConteoSeveridad;
  alertasRecientes: Alerta[];
}

export interface Pagina<T> {
  elementos: T[];
  pagina: number;
  tamano: number;
  total: number;
}

export type ResultadoAuditoria = "Exito" | "Fallo" | "Denegado";

export interface RegistroAuditoria {
  id: string;
  fecha: string;
  usuario: { id: string; nombre: string; correo: string } | null;
  correoIntentado: string | null;
  accion: string;
  recurso: string | null;
  resultado: ResultadoAuditoria;
  ipOrigen: string | null;
}

export interface Metricas {
  desde: string | null;
  hasta: string | null;
  porSeveridad: ConteoSeveridad;
  porCategoria: { codigo: string; nombre: string; total: number }[];
  evolucion: { escaneoId: string; fecha: string; activo: string; alta: number; media: number; baja: number; informativa: number }[];
  duracionPorPerfil: { perfil: PerfilEscaneo; escaneos: number; promedioSegundos: number | null }[];
  prioridadIA: { alta: number; media: number; baja: number; pendiente: number };
  totales: {
    activos: number;
    escaneos: number;
    escaneosTerminados: number;
    escaneosFallidos: number;
    hallazgos: number;
    hallazgosAnalizados: number;
    posiblesFalsosPositivos: number;
    porcentajePosiblesFp: number;
  };
}

export interface UsuarioAdmin {
  id: string;
  nombre: string;
  correo: string;
  rol: Rol;
  activo: boolean;
  recibirAlertasCorreo: boolean;
  creadoEn: string;
  bloqueadoHasta: string | null;
}

export interface PerfilUsuario {
  id: string;
  nombre: string;
  correo: string;
  rol: Rol;
  recibirAlertasCorreo: boolean;
}

export interface ConfiguracionEscaneo {
  completoHabilitado: boolean;
  perfiles: {
    perfil: PerfilEscaneo;
    disponible: boolean;
    tiempoMaximoMinutos: number;
    politica: string;
    reglasActivas: string;
    reglasExcluidas: string;
    intensidadAtaque: string;
    spiderAjax: boolean;
    escaneoActivo: boolean;
    segundosSpider: number;
    segundosSpiderAjax: number;
    segundosEscaneoActivo: number;
    segundosPasivo: number;
  }[];
  objetivos: { nombre: string; url: string; urlsSemilla: number; usarSpiderAjax: boolean; autenticado: boolean; tipoAutenticacion: string | null }[];
}
