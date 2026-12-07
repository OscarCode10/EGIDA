/** Texto de ayuda de la política de contraseñas (PoliticaContrasenas en el dominio). */
export const AYUDA_CONTRASENA = "Entre 12 y 128 caracteres, con mayúscula, minúscula y dígito.";

/** Validación en el navegador (el servidor vuelve a validar). */
export function problemasContrasena(c: string): string[] {
  const p: string[] = [];
  if (c.length < 12) p.push("al menos 12 caracteres");
  if (c.length > 128) p.push("máximo 128 caracteres");
  if (!/\p{Lu}/u.test(c)) p.push("una mayúscula");
  if (!/\p{Ll}/u.test(c)) p.push("una minúscula");
  if (!/\p{Nd}/u.test(c)) p.push("un dígito");
  return p;
}
