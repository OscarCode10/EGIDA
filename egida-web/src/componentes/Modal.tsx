import { useEffect, useRef, type ReactNode } from "react";

interface Props {
  titulo: string;
  abierto: boolean;
  alCerrar: () => void;
  children: ReactNode;
}

/** Diálogo modal nativo (<dialog>): foco atrapado, Escape cierra y el fondo queda inerte. */
export function Modal({ titulo, abierto, alCerrar, children }: Props) {
  const ref = useRef<HTMLDialogElement>(null);

  useEffect(() => {
    const d = ref.current;
    if (!d) return;
    if (abierto && !d.open) d.showModal();
    if (!abierto && d.open) d.close();
  }, [abierto]);

  return (
    <dialog ref={ref} className="modal" onClose={alCerrar} aria-labelledby="titulo-modal">
      <header>
        <h2 id="titulo-modal">{titulo}</h2>
        <button type="button" className="enlace" onClick={alCerrar} aria-label="Cerrar">✕</button>
      </header>
      {abierto && children}
    </dialog>
  );
}
