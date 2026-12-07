import { useState, type FormEvent } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, ErrorApi } from "../api/cliente";
import type { Rol, UsuarioAdmin } from "../api/tipos";
import { useSesion } from "../autenticacion/ContextoSesion";
import { ErroresCampo } from "../componentes/ErroresCampo";
import { AYUDA_CONTRASENA, problemasContrasena } from "../componentes/politicaContrasena";
import { Modal } from "../componentes/Modal";
import { fecha } from "../componentes/formato";

type Dialogo = { tipo: "nuevo" } | { tipo: "editar"; u: UsuarioAdmin } | { tipo: "contrasena"; u: UsuarioAdmin } | null;

const errorDe = (e: unknown) => (e instanceof ErrorApi ? e : null);

export function Usuarios() {
  const { usuario: yo } = useSesion();
  const cliente = useQueryClient();
  const [filtros, setFiltros] = useState({ busqueda: "", rol: "", activo: "" });
  const [dialogo, setDialogo] = useState<Dialogo>(null);
  const [aviso, setAviso] = useState<{ tipo: "ok" | "error"; texto: string } | null>(null);

  const q = new URLSearchParams();
  if (filtros.busqueda.trim()) q.set("busqueda", filtros.busqueda.trim());
  if (filtros.rol) q.set("rol", filtros.rol);
  if (filtros.activo) q.set("activo", filtros.activo);
  const { data, isLoading, error } = useQuery({
    queryKey: ["usuarios", filtros],
    queryFn: () => api<UsuarioAdmin[]>(`/api/usuarios?${q}`),
  });

  const refrescar = () => cliente.invalidateQueries({ queryKey: ["usuarios"] });
  const estado = useMutation({
    mutationFn: (u: UsuarioAdmin) =>
      api<UsuarioAdmin>(`/api/usuarios/${u.id}/estado`, { method: "PUT", body: JSON.stringify({ activo: !u.activo }) }),
    onSuccess: (u) => {
      setAviso({ tipo: "ok", texto: `${u.nombre} quedó ${u.activo ? "activo" : "desactivado"}.` });
      refrescar();
    },
    onError: (e) => setAviso({ tipo: "error", texto: e.message }),
  });

  const cambiarEstado = (u: UsuarioAdmin) => {
    if (u.activo && !window.confirm(`¿Desactivar a ${u.nombre}? No podrá iniciar sesión y su sesión actual dejará de funcionar.`)) return;
    estado.mutate(u);
  };

  const cerrar = (mensaje?: string) => {
    setDialogo(null);
    if (mensaje) {
      setAviso({ tipo: "ok", texto: mensaje });
      refrescar();
    }
  };

  return (
    <>
      <h1>
        Usuarios
        <button className="boton" onClick={() => { setAviso(null); setDialogo({ tipo: "nuevo" }); }}>+ Nuevo usuario</button>
      </h1>
      <p className="tenue">Alta, edición, activación y restablecimiento de contraseña de clientes y administradores.</p>
      {aviso && <div className={`aviso ${aviso.tipo}`} role="status">{aviso.texto}</div>}

      <div className="tarjeta filtros filtros-columna">
        <label>Buscar<input type="search" placeholder="nombre o correo" maxLength={254} value={filtros.busqueda}
          onChange={(e) => setFiltros({ ...filtros, busqueda: e.target.value })} /></label>
        <label>Rol
          <select value={filtros.rol} onChange={(e) => setFiltros({ ...filtros, rol: e.target.value })}>
            <option value="">Todos</option><option value="Cliente">Cliente</option><option value="Administrador">Administrador</option>
          </select>
        </label>
        <label>Estado
          <select value={filtros.activo} onChange={(e) => setFiltros({ ...filtros, activo: e.target.value })}>
            <option value="">Todos</option><option value="true">Activos</option><option value="false">Inactivos</option>
          </select>
        </label>
      </div>

      <section className="tarjeta">
        {isLoading ? (
          <p className="tenue">Cargando…</p>
        ) : error ? (
          <div className="aviso error">{error.message}</div>
        ) : !data?.length ? (
          <p className="tenue">No hay usuarios con estos filtros.</p>
        ) : (
          <div className="tabla-envoltura">
            <table className="tabla">
              <thead>
                <tr>
                  <th>Nombre</th><th>Correo</th><th>Rol</th><th>Estado</th><th>Alertas por correo</th><th>Creado</th>
                  <th className="acciones">Acciones</th>
                </tr>
              </thead>
              <tbody>
                {data.map((u) => {
                  const soyYo = u.id === yo?.id;
                  const bloqueado = u.bloqueadoHasta && new Date(u.bloqueadoHasta) > new Date();
                  return (
                    <tr key={u.id} className={u.activo ? "" : "fila-inactiva"}>
                      <td>{u.nombre}{soyYo && <span className="tenue pequeno"> (tú)</span>}</td>
                      <td>{u.correo}</td>
                      <td><span className={`insignia ${u.rol === "Administrador" ? "rol-insignia-admin" : "rol-insignia-cliente"}`}>{u.rol}</span></td>
                      <td>
                        <span className={`estado ${u.activo ? "resultado-exito" : "resultado-fallo"}`}>{u.activo ? "Activo" : "Inactivo"}</span>
                        {bloqueado && <span className="estado resultado-denegado" title={`Hasta ${fecha(u.bloqueadoHasta)}`}> Bloqueado</span>}
                      </td>
                      <td>{u.recibirAlertasCorreo ? "Sí" : "No"}</td>
                      <td>{fecha(u.creadoEn)}</td>
                      <td className="acciones">
                        <button className="enlace" onClick={() => { setAviso(null); setDialogo({ tipo: "editar", u }); }}>Editar</button>
                        <button className="enlace" onClick={() => { setAviso(null); setDialogo({ tipo: "contrasena", u }); }}>Contraseña</button>
                        <button className="enlace" disabled={soyYo || estado.isPending} onClick={() => cambiarEstado(u)}
                          title={soyYo ? "No puedes desactivar tu propia cuenta" : undefined}>
                          {u.activo ? "Desactivar" : "Activar"}
                        </button>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </section>

      <Modal titulo="Nuevo usuario" abierto={dialogo?.tipo === "nuevo"} alCerrar={() => cerrar()}>
        <FormularioNuevo alTerminar={cerrar} />
      </Modal>
      <Modal titulo="Editar usuario" abierto={dialogo?.tipo === "editar"} alCerrar={() => cerrar()}>
        {dialogo?.tipo === "editar" && <FormularioEditar u={dialogo.u} esYo={dialogo.u.id === yo?.id} alTerminar={cerrar} />}
      </Modal>
      <Modal titulo="Restablecer contraseña" abierto={dialogo?.tipo === "contrasena"} alCerrar={() => cerrar()}>
        {dialogo?.tipo === "contrasena" && <FormularioContrasena u={dialogo.u} alTerminar={cerrar} />}
      </Modal>
    </>
  );
}

function FormularioNuevo({ alTerminar }: { alTerminar: (mensaje?: string) => void }) {
  const [d, setD] = useState({ nombre: "", correo: "", rol: "Cliente" as Rol, contrasena: "" });
  const crear = useMutation({
    mutationFn: () => api<UsuarioAdmin>("/api/usuarios", { method: "POST", body: JSON.stringify(d) }),
    onSuccess: (u) => alTerminar(`Usuario ${u.correo} creado.`),
  });
  const e = errorDe(crear.error);
  const problemas = d.contrasena ? problemasContrasena(d.contrasena) : [];
  const enviar = (ev: FormEvent) => {
    ev.preventDefault();
    if (problemas.length === 0) crear.mutate();
  };

  return (
    <form className="formulario-modal" onSubmit={enviar}>
      <label>Nombre<input required maxLength={100} value={d.nombre} onChange={(x) => setD({ ...d, nombre: x.target.value })} />
        <ErroresCampo errores={e?.errores?.nombre} /></label>
      <label>Correo<input type="email" required maxLength={254} value={d.correo} onChange={(x) => setD({ ...d, correo: x.target.value })} />
        <ErroresCampo errores={e?.errores?.correo} /></label>
      <label>Rol
        <select value={d.rol} onChange={(x) => setD({ ...d, rol: x.target.value as Rol })}>
          <option value="Cliente">Cliente</option><option value="Administrador">Administrador</option>
        </select></label>
      <label>Contraseña inicial
        <input type="password" required autoComplete="new-password" maxLength={128} value={d.contrasena}
          onChange={(x) => setD({ ...d, contrasena: x.target.value })} aria-describedby="ayuda-nueva" />
        <span id="ayuda-nueva" className="tenue pequeno">{AYUDA_CONTRASENA}</span>
        {problemas.length > 0 && <span className="error-campo pequeno">Falta: {problemas.join(", ")}.</span>}
        <ErroresCampo errores={e?.errores?.contrasena} /></label>
      {e && !e.errores && <div className="aviso error">{e.message}</div>}
      <div className="botones-modal">
        <button type="button" className="boton-claro" onClick={() => alTerminar()}>Cancelar</button>
        <button className="boton" disabled={crear.isPending}>{crear.isPending ? "Creando…" : "Crear usuario"}</button>
      </div>
    </form>
  );
}

function FormularioEditar({ u, esYo, alTerminar }: { u: UsuarioAdmin; esYo: boolean; alTerminar: (mensaje?: string) => void }) {
  const [d, setD] = useState({ nombre: u.nombre, rol: u.rol });
  const editar = useMutation({
    mutationFn: () => api<UsuarioAdmin>(`/api/usuarios/${u.id}`, { method: "PUT", body: JSON.stringify(d) }),
    onSuccess: (x) => alTerminar(`Usuario ${x.correo} actualizado.`),
  });
  const e = errorDe(editar.error);

  return (
    <form className="formulario-modal" onSubmit={(ev) => { ev.preventDefault(); editar.mutate(); }}>
      <p className="tenue pequeno">{u.correo}</p>
      <label>Nombre<input required maxLength={100} value={d.nombre} onChange={(x) => setD({ ...d, nombre: x.target.value })} />
        <ErroresCampo errores={e?.errores?.nombre} /></label>
      <label>Rol
        <select value={d.rol} disabled={esYo} onChange={(x) => setD({ ...d, rol: x.target.value as Rol })}>
          <option value="Cliente">Cliente</option><option value="Administrador">Administrador</option>
        </select>
        {esYo && <span className="tenue pequeno">No puedes cambiar tu propio rol.</span>}
        {!esYo && d.rol !== u.rol && <span className="tenue pequeno">La sesión abierta de este usuario se cerrará.</span>}
      </label>
      {e && !e.errores && <div className="aviso error">{e.message}</div>}
      <div className="botones-modal">
        <button type="button" className="boton-claro" onClick={() => alTerminar()}>Cancelar</button>
        <button className="boton" disabled={editar.isPending}>{editar.isPending ? "Guardando…" : "Guardar"}</button>
      </div>
    </form>
  );
}

function FormularioContrasena({ u, alTerminar }: { u: UsuarioAdmin; alTerminar: (mensaje?: string) => void }) {
  const [c, setC] = useState("");
  const restablecer = useMutation({
    mutationFn: () => api<void>(`/api/usuarios/${u.id}/contrasena`, { method: "PUT", body: JSON.stringify({ contrasena: c }) }),
    onSuccess: () => alTerminar(`Contraseña de ${u.correo} restablecida. Comunícasela por un canal seguro.`),
  });
  const e = errorDe(restablecer.error);
  const problemas = c ? problemasContrasena(c) : [];

  return (
    <form className="formulario-modal" onSubmit={(ev) => { ev.preventDefault(); if (problemas.length === 0) restablecer.mutate(); }}>
      <p className="tenue pequeno">{u.nombre} · {u.correo}. También se levanta el bloqueo por intentos fallidos.</p>
      <label>Nueva contraseña
        <input type="password" required autoComplete="new-password" maxLength={128} value={c} onChange={(x) => setC(x.target.value)} />
        <span className="tenue pequeno">{AYUDA_CONTRASENA}</span>
        {problemas.length > 0 && <span className="error-campo pequeno">Falta: {problemas.join(", ")}.</span>}
        <ErroresCampo errores={e?.errores?.contrasena} /></label>
      {e && !e.errores && <div className="aviso error">{e.message}</div>}
      <div className="botones-modal">
        <button type="button" className="boton-claro" onClick={() => alTerminar()}>Cancelar</button>
        <button className="boton" disabled={restablecer.isPending}>Restablecer</button>
      </div>
    </form>
  );
}
