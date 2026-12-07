import { useState, type FormEvent } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api, ErrorApi } from "../api/cliente";
import type { ConfiguracionEscaneo, PerfilUsuario } from "../api/tipos";
import { useSesion } from "../autenticacion/ContextoSesion";
import { ErroresCampo } from "../componentes/ErroresCampo";
import { InsigniaPerfil } from "../componentes/Insignias";
import { AYUDA_CONTRASENA, problemasContrasena } from "../componentes/politicaContrasena";

const errorDe = (e: unknown) => (e instanceof ErrorApi ? e : null);
const SiNo = ({ valor }: { valor: boolean }) => <span className={valor ? "si" : "no"}>{valor ? "Sí" : "No"}</span>;

export function Configuracion() {
  const { esAdmin } = useSesion();
  const perfil = useQuery({ queryKey: ["perfil"], queryFn: () => api<PerfilUsuario>("/api/perfil") });

  return (
    <>
      <h1>Configuración</h1>
      {perfil.isLoading ? (
        <p className="tenue">Cargando…</p>
      ) : perfil.error || !perfil.data ? (
        <div className="aviso error">No se pudo cargar tu perfil.</div>
      ) : (
        <div className="dos-columnas">
          <FormularioPerfil perfil={perfil.data} />
          <FormularioContrasena />
        </div>
      )}
      {esAdmin && <ParametrosEscaneo />}
    </>
  );
}

function FormularioPerfil({ perfil }: { perfil: PerfilUsuario }) {
  const cliente = useQueryClient();
  const { actualizarUsuario } = useSesion();
  const [nombre, setNombre] = useState(perfil.nombre);
  const [recibir, setRecibir] = useState(perfil.recibirAlertasCorreo);
  const [ok, setOk] = useState(false);
  const guardar = useMutation({
    mutationFn: () => api<PerfilUsuario>("/api/perfil", { method: "PUT", body: JSON.stringify({ nombre, recibirAlertasCorreo: recibir }) }),
    onSuccess: (p) => {
      setOk(true);
      cliente.setQueryData(["perfil"], p);
      actualizarUsuario({ nombre: p.nombre });
    },
  });
  const e = errorDe(guardar.error);
  const enviar = (ev: FormEvent) => {
    ev.preventDefault();
    setOk(false);
    guardar.mutate();
  };

  return (
    <section className="tarjeta">
      <h2>Mi perfil</h2>
      <form className="formulario-ajustes" onSubmit={enviar}>
        <label>Correo<input value={perfil.correo} disabled /></label>
        <label>Nombre<input required maxLength={100} value={nombre} onChange={(x) => setNombre(x.target.value)} />
          <ErroresCampo errores={e?.errores?.nombre} /></label>
        <label className="casilla">
          <input type="checkbox" checked={recibir} onChange={(x) => setRecibir(x.target.checked)} />
          <span>
            Recibir alertas por correo
            <span className="tenue pequeno" style={{ display: "block", fontWeight: 400 }}>
              Si lo desactivas, las alertas se siguen mostrando en la web (estado «Correo omitido»), pero no se envía correo.
            </span>
          </span>
        </label>
        {ok && <div className="aviso ok" role="status">Cambios guardados.</div>}
        {e && !e.errores && <div className="aviso error">{e.message}</div>}
        <div><button className="boton" disabled={guardar.isPending}>{guardar.isPending ? "Guardando…" : "Guardar"}</button></div>
      </form>
    </section>
  );
}

function FormularioContrasena() {
  const [d, setD] = useState({ contrasenaActual: "", contrasenaNueva: "", confirmacion: "" });
  const [ok, setOk] = useState(false);
  const cambiar = useMutation({
    mutationFn: () => api<void>("/api/perfil/contrasena", {
      method: "PUT",
      body: JSON.stringify({ contrasenaActual: d.contrasenaActual, contrasenaNueva: d.contrasenaNueva }),
    }),
    onSuccess: () => {
      setOk(true);
      setD({ contrasenaActual: "", contrasenaNueva: "", confirmacion: "" });
    },
  });
  const e = errorDe(cambiar.error);
  const problemas = d.contrasenaNueva ? problemasContrasena(d.contrasenaNueva) : [];
  const noCoincide = d.confirmacion.length > 0 && d.confirmacion !== d.contrasenaNueva;
  const enviar = (ev: FormEvent) => {
    ev.preventDefault();
    setOk(false);
    if (problemas.length === 0 && !noCoincide) cambiar.mutate();
  };

  return (
    <section className="tarjeta">
      <h2>Cambiar contraseña</h2>
      <form className="formulario-ajustes" onSubmit={enviar}>
        <label>Contraseña actual
          <input type="password" required autoComplete="current-password" value={d.contrasenaActual}
            onChange={(x) => setD({ ...d, contrasenaActual: x.target.value })} />
          <ErroresCampo errores={e?.errores?.contrasenaActual} /></label>
        <label>Nueva contraseña
          <input type="password" required autoComplete="new-password" maxLength={128} value={d.contrasenaNueva}
            onChange={(x) => setD({ ...d, contrasenaNueva: x.target.value })} />
          <span className="tenue pequeno">{AYUDA_CONTRASENA}</span>
          {problemas.length > 0 && <span className="error-campo pequeno">Falta: {problemas.join(", ")}.</span>}
          <ErroresCampo errores={e?.errores?.contrasenaNueva} /></label>
        <label>Confirmar nueva contraseña
          <input type="password" required autoComplete="new-password" maxLength={128} value={d.confirmacion}
            onChange={(x) => setD({ ...d, confirmacion: x.target.value })} />
          {noCoincide && <span className="error-campo pequeno">No coincide con la nueva contraseña.</span>}</label>
        {ok && <div className="aviso ok" role="status">Contraseña actualizada.</div>}
        {e && !e.errores && <div className="aviso error">{e.message}</div>}
        <div><button className="boton" disabled={cambiar.isPending}>{cambiar.isPending ? "Guardando…" : "Cambiar contraseña"}</button></div>
      </form>
    </section>
  );
}

function ParametrosEscaneo() {
  const { data, isLoading, error } = useQuery({
    queryKey: ["configuracion-escaneo"],
    queryFn: () => api<ConfiguracionEscaneo>("/api/configuracion/escaneo"),
  });
  if (isLoading) return <p className="tenue">Cargando parámetros de escaneo…</p>;
  if (error || !data) return <div className="aviso error">No se pudieron cargar los parámetros de escaneo.</div>;

  return (
    <>
      <h2>Parámetros de escaneo vigentes <span className="tenue pequeno">(solo lectura; se definen al desplegar)</span></h2>
      {!data.completoHabilitado && (
        <div className="aviso info">El perfil Completo está deshabilitado en este entorno (EGIDA_COMPLETO_HABILITADO=false).</div>
      )}
      <div className="dos-columnas">
        {data.perfiles.map((p) => (
          <section className="tarjeta" key={p.perfil}>
            <h2><InsigniaPerfil perfil={p.perfil} /> {p.disponible ? <span className="si pequeno">Disponible</span> : <span className="no pequeno">No disponible</span>}</h2>
            <dl className="datos-config">
              <dt>Tiempo máximo</dt><dd>{p.tiempoMaximoMinutos} min</dd>
              <dt>Política ZAP</dt><dd><code>{p.politica}</code></dd>
              <dt>Reglas activas</dt><dd>{p.reglasActivas === "todas" ? "Todas" : `${p.reglasActivas.split(",").filter(Boolean).length} reglas`}</dd>
              {p.reglasExcluidas && <><dt>Reglas excluidas</dt><dd><code>{p.reglasExcluidas}</code></dd></>}
              <dt>Intensidad de ataque</dt><dd>{p.intensidadAtaque}</dd>
              <dt>Spider</dt><dd>{p.segundosSpider} s</dd>
              <dt>Spider AJAX</dt><dd><SiNo valor={p.spiderAjax} />{p.spiderAjax && ` · ${p.segundosSpiderAjax} s`}</dd>
              <dt>Escaneo activo</dt><dd><SiNo valor={p.escaneoActivo} />{p.escaneoActivo && ` · ${p.segundosEscaneoActivo} s`}</dd>
              <dt>Análisis pasivo</dt><dd>{p.segundosPasivo} s</dd>
            </dl>
          </section>
        ))}
      </div>
      <section className="tarjeta">
        <h2>Objetivos permitidos (lista blanca)</h2>
        <div className="tabla-envoltura">
          <table className="tabla">
            <thead><tr><th>Nombre</th><th>URL</th><th>URL semilla</th><th>Spider AJAX</th><th>Escaneo autenticado</th></tr></thead>
            <tbody>
              {data.objetivos.map((o) => (
                <tr key={o.url}>
                  <td>{o.nombre}</td>
                  <td className="url">{o.url}</td>
                  <td>{o.urlsSemilla}</td>
                  <td><SiNo valor={o.usarSpiderAjax} /></td>
                  <td><SiNo valor={o.autenticado} />{o.tipoAutenticacion && <span className="tenue pequeno"> ({o.tipoAutenticacion})</span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <p className="tenue pequeno">Las credenciales del escaneo autenticado solo las conoce el Worker y nunca se muestran.</p>
      </section>
    </>
  );
}
