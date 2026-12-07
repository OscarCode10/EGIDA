import type { ReactNode } from "react";

interface Props {
  titulo: string;
  descripcion?: string;
  /** Filas [rótulo, valor] para la tabla equivalente que leen los lectores de pantalla. */
  datos: [string, string | number][];
  vacio: boolean;
  alto?: number;
  children: ReactNode;
}

/**
 * Marco accesible de una gráfica: título, estado vacío y una tabla equivalente oculta visualmente
 * (los lectores de pantalla no dependen del SVG).
 */
export function Grafica({ titulo, descripcion, datos, vacio, alto = 260, children }: Props) {
  return (
    <figure className="tarjeta grafica">
      <figcaption>
        <h2>{titulo}</h2>
        {descripcion && <p className="tenue pequeno">{descripcion}</p>}
      </figcaption>
      {vacio ? (
        <p className="grafica-vacia tenue" style={{ height: alto / 2 }}>Sin datos para el periodo seleccionado.</p>
      ) : (
        <>
          <div style={{ width: "100%", height: alto }} aria-hidden>{children}</div>
          <table className="solo-lectores">
            <caption>{titulo}</caption>
            <tbody>
              {datos.map(([rotulo, valor]) => (
                <tr key={rotulo}><th scope="row">{rotulo}</th><td>{valor}</td></tr>
              ))}
            </tbody>
          </table>
        </>
      )}
    </figure>
  );
}
