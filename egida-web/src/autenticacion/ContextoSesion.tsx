import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from "react";
import { Navigate, useLocation, useNavigate } from "react-router";
import { useQueryClient } from "@tanstack/react-query";
import { api, borrarSesion, guardarSesion, obtenerToken, registrarAlNoAutorizado, usuarioGuardado } from "../api/cliente";
import type { RespuestaLogin, Usuario } from "../api/tipos";

interface Sesion {
  usuario: Usuario | null;
  esAdmin: boolean;
  iniciarSesion: (correo: string, contrasena: string) => Promise<Usuario>;
  cerrarSesion: () => void;
  /** Refleja en la barra un cambio del propio perfil (p. ej. el nombre). */
  actualizarUsuario: (cambios: Partial<Usuario>) => void;
}

const Contexto = createContext<Sesion | null>(null);

function usuarioInicial(): Usuario | null {
  const json = usuarioGuardado();
  if (!json || !obtenerToken()) return null;
  try {
    return JSON.parse(json) as Usuario;
  } catch {
    return null;
  }
}

export function ProveedorSesion({ children }: { children: ReactNode }) {
  const [usuario, setUsuario] = useState<Usuario | null>(usuarioInicial);
  const cliente = useQueryClient();
  const navegar = useNavigate();
  const ubicacion = useLocation();

  const cerrarSesion = useCallback(() => {
    borrarSesion();
    cliente.clear();
    setUsuario(null);
    navegar("/login");
  }, [cliente, navegar]);

  useEffect(() => {
    registrarAlNoAutorizado(() => {
      cliente.clear();
      setUsuario(null);
      const volver = encodeURIComponent(ubicacion.pathname + ubicacion.search);
      navegar(`/login?volver=${volver}`);
    });
  }, [cliente, navegar, ubicacion]);

  const iniciarSesion = useCallback(async (correo: string, contrasena: string) => {
    const r = await api<RespuestaLogin>("/api/auth/login", {
      method: "POST",
      body: JSON.stringify({ correo, contrasena }),
    });
    guardarSesion(r.token, JSON.stringify(r.usuario));
    setUsuario(r.usuario);
    return r.usuario;
  }, []);

  const actualizarUsuario = useCallback((cambios: Partial<Usuario>) => {
    setUsuario((actual) => {
      if (!actual) return actual;
      const nuevo = { ...actual, ...cambios };
      const token = obtenerToken();
      if (token) guardarSesion(token, JSON.stringify(nuevo));
      return nuevo;
    });
  }, []);

  const valor = useMemo(
    () => ({ usuario, esAdmin: usuario?.rol === "Administrador", iniciarSesion, cerrarSesion, actualizarUsuario }),
    [usuario, iniciarSesion, cerrarSesion, actualizarUsuario],
  );
  return <Contexto.Provider value={valor}>{children}</Contexto.Provider>;
}

// El hook vive junto a su contexto; solo afecta al Fast Refresh de este archivo en desarrollo.
// oxlint-disable-next-line react/only-export-components
export function useSesion() {
  const s = useContext(Contexto);
  if (!s) throw new Error("useSesion fuera de ProveedorSesion");
  return s;
}

/** HU1-4: sin sesión, cualquier ruta redirige al inicio de sesión. */
export function RutaProtegida({ children }: { children: ReactNode }) {
  const { usuario } = useSesion();
  const ubicacion = useLocation();
  if (!usuario) {
    const volver = encodeURIComponent(ubicacion.pathname + ubicacion.search);
    return <Navigate to={`/login?volver=${volver}`} replace />;
  }
  return <>{children}</>;
}

/** Rutas solo para Administrador. Es solo UX: la API exige el rol en el servidor (403). */
export function SoloAdministrador({ children }: { children: ReactNode }) {
  const { esAdmin } = useSesion();
  if (!esAdmin) {
    return (
      <section className="sin-permiso">
        <h1>Acceso restringido</h1>
        <p className="tenue">Esta sección solo está disponible para el Administrador.</p>
      </section>
    );
  }
  return <>{children}</>;
}
