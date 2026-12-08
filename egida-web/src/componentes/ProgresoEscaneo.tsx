import type { EstadoEscaneo, EstadoFase, ProgresoEscaneoDto } from "../api/tipos";

const ROTULO_FASE: Record<EstadoFase, string> = {
  pendiente: "pendiente",
  en_curso: "en curso",
  completada: "completada",
  omitida: "omitida (no aplica)",
  fallida: "falló aquí",
};

/**
 * Progreso por fases del escaneo: barra global, fase actual (porcentaje y URLs descubiertas) y un stepper
 * compacto. En un escaneo fallido indica la fase en la que falló. `compacto` = versión para tablas.
 */
export function ProgresoEscaneo({
  progreso,
  estado,
  compacto = false,
}: {
  progreso: ProgresoEscaneoDto | null | undefined;
  estado: EstadoEscaneo;
  compacto?: boolean;
}) {
  if (!progreso) return null;
  if (estado === "Fallido") {
    return progreso.faseFalloEtiqueta ? (
      <div className={`progreso-escaneo${compacto ? " compacto" : ""}`}>
        <span className="txt-alta pequeno">Falló en la fase: {progreso.faseFalloEtiqueta}</span>
        <Stepper progreso={progreso} />
      </div>
    ) : null;
  }
  if (estado !== "EnCurso") return null;

  const global = Math.max(0, Math.min(100, progreso.progresoGlobal));
  const detalle = [
    progreso.progresoFase != null ? `${progreso.progresoFase} %` : null,
    progreso.urlsDescubiertas != null ? `${progreso.urlsDescubiertas} URL${progreso.urlsDescubiertas === 1 ? "" : "s"}` : null,
  ].filter(Boolean).join(" · ");

  return (
    <div className={`progreso-escaneo${compacto ? " compacto" : ""}`}>
      <div className="progreso-cabecera">
        <strong>{global} %</strong>
        <span className="tenue pequeno">
          {progreso.faseEtiqueta ?? "Iniciando"}
          {detalle && ` · ${detalle}`}
        </span>
      </div>
      <div className="progreso-barra" role="progressbar" aria-valuemin={0} aria-valuemax={100} aria-valuenow={global}
        aria-label="Progreso del escaneo">
        <div className="progreso-relleno" style={{ width: `${global}%` }} />
      </div>
      <Stepper progreso={progreso} />
    </div>
  );
}

function Stepper({ progreso }: { progreso: ProgresoEscaneoDto }) {
  if (!progreso.fases.length) return null;
  return (
    <ol className="fases" aria-label="Fases del escaneo">
      {progreso.fases.map((f) => (
        <li key={f.clave} className={`fase fase-${f.estado}`} title={`${f.etiqueta}: ${ROTULO_FASE[f.estado] ?? f.estado}`}>
          <span className="fase-punto" aria-hidden />
          <span className="fase-texto">{f.etiqueta}</span>
        </li>
      ))}
    </ol>
  );
}
