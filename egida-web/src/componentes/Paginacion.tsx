interface Props {
  pagina: number;
  tamano: number;
  total: number;
  alCambiar: (pagina: number) => void;
}

/** Controles Anterior/Siguiente para respuestas paginadas de la API. */
export function Paginacion({ pagina, tamano, total, alCambiar }: Props) {
  const paginas = Math.max(1, Math.ceil(total / tamano));
  return (
    <nav className="paginacion" aria-label="Paginación">
      <button className="boton-claro" disabled={pagina <= 1} onClick={() => alCambiar(pagina - 1)}>
        ← Anterior
      </button>
      <span className="tenue pequeno">
        Página {pagina} de {paginas} · {total} registro(s)
      </span>
      <button className="boton-claro" disabled={pagina >= paginas} onClick={() => alCambiar(pagina + 1)}>
        Siguiente →
      </button>
    </nav>
  );
}
