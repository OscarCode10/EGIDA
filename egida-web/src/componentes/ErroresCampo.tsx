/** Errores de validación de un campo (ValidationProblemDetails.errors). */
export function ErroresCampo({ errores }: { errores?: string[] }) {
  if (!errores?.length) return null;
  return <span className="error-campo pequeno" role="alert">{errores.join(" ")}</span>;
}
