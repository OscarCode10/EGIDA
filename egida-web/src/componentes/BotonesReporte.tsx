import { useState } from "react";
import { descargar } from "../api/cliente";

/** Descarga del reporte CSV/PDF de un escaneo terminado (fetch + Authorization + Blob). */
export function BotonesReporte({ escaneoId }: { escaneoId: string }) {
  const [descargando, setDescargando] = useState<"csv" | "pdf" | null>(null);
  const [error, setError] = useState<string | null>(null);

  const bajar = async (formato: "csv" | "pdf") => {
    setDescargando(formato);
    setError(null);
    try {
      await descargar(`/api/escaneos/${escaneoId}/reporte?formato=${formato}`, `egida-escaneo.${formato}`);
    } catch (e) {
      setError(e instanceof Error ? e.message : "No se pudo descargar el reporte.");
    } finally {
      setDescargando(null);
    }
  };

  return (
    <span className="botones-reporte">
      <button className="boton-claro" disabled={descargando !== null} onClick={() => bajar("csv")}
        aria-label="Descargar reporte en CSV">
        {descargando === "csv" ? "Generando…" : "⬇ CSV"}
      </button>
      <button className="boton-claro" disabled={descargando !== null} onClick={() => bajar("pdf")}
        aria-label="Descargar reporte en PDF">
        {descargando === "pdf" ? "Generando…" : "⬇ PDF"}
      </button>
      {error && <span className="error-campo pequeno" role="alert">{error}</span>}
    </span>
  );
}
