import { useState } from "react";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { api } from "../api/cliente";
import type { Pagina, RegistroAuditoria } from "../api/tipos";
import { useSesion } from "../autenticacion/ContextoSesion";
import { Paginacion } from "../componentes/Paginacion";
import { fecha, limiteDia, ROTULO_ACCION, ROTULO_RESULTADO } from "../componentes/formato";

const TAMANO = 25;

interface Filtros {
  desde: string;
  hasta: string;
  accion: string;
  resultado: string;
  correo: string;
}

const VACIOS: Filtros = { desde: "", hasta: "", accion: "", resultado: "", correo: "" };

function consulta(f: Filtros, pagina: number) {
  const q = new URLSearchParams({ pagina: String(pagina), tamano: String(TAMANO) });
  if (f.desde) q.set("desde", limiteDia(f.desde, false));
  if (f.hasta) q.set("hasta", limiteDia(f.hasta, true));
  if (f.accion) q.set("accion", f.accion);
  if (f.resultado) q.set("resultado", f.resultado);
  if (f.correo.trim()) q.set("correo", f.correo.trim());
  return q.toString();
}

export function Auditoria() {
  const { esAdmin } = useSesion();
  const [borrador, setBorrador] = useState<Filtros>(VACIOS);
  const [filtros, setFiltros] = useState<Filtros>(VACIOS);
  const [pagina, setPagina] = useState(1);

  const { data, isLoading, error, isFetching } = useQuery({
    queryKey: ["auditoria", filtros, pagina],
    queryFn: () => api<Pagina<RegistroAuditoria>>(`/api/auditoria?${consulta(filtros, pagina)}`),
    placeholderData: keepPreviousData,
  });

  const aplicar = (f: Filtros) => {
    setFiltros(f);
    setPagina(1);
  };
  const campo = (k: keyof Filtros) => ({
    value: borrador[k],
    onChange: (e: { target: { value: string } }) => setBorrador({ ...borrador, [k]: e.target.value }),
  });

  return (
    <>
      <h1>{esAdmin ? "Auditoría de la plataforma" : "Mi actividad"}</h1>
      <p className="tenue">
        {esAdmin
          ? "Registro de seguridad de todos los usuarios: inicios de sesión, activos, escaneos, reportes y cambios de cuentas."
          : "Registro de tus acciones en ÉGIDA: inicios de sesión, activos, escaneos y reportes."}
      </p>

      <form
        className="tarjeta filtros filtros-columna"
        onSubmit={(e) => {
          e.preventDefault();
          aplicar(borrador);
        }}
      >
        <label>Desde<input type="date" {...campo("desde")} /></label>
        <label>Hasta<input type="date" {...campo("hasta")} /></label>
        <label>
          Acción
          <select {...campo("accion")}>
            <option value="">Todas</option>
            {Object.entries(ROTULO_ACCION).map(([valor, texto]) => <option key={valor} value={valor}>{texto}</option>)}
          </select>
        </label>
        <label>
          Resultado
          <select {...campo("resultado")}>
            <option value="">Todos</option>
            {Object.entries(ROTULO_RESULTADO).map(([valor, texto]) => <option key={valor} value={valor}>{texto}</option>)}
          </select>
        </label>
        {esAdmin && <label>Correo<input type="search" placeholder="contiene…" maxLength={254} {...campo("correo")} /></label>}
        <div className="botones">
          <button className="boton" type="submit">Filtrar</button>
          <button className="boton-claro" type="button" onClick={() => { setBorrador(VACIOS); aplicar(VACIOS); }}>
            Limpiar
          </button>
        </div>
      </form>

      <section className="tarjeta">
        {isLoading ? (
          <p className="tenue">Cargando…</p>
        ) : error ? (
          <div className="aviso error">{error.message}</div>
        ) : !data?.elementos.length ? (
          <p className="tenue">No hay registros con estos filtros.</p>
        ) : (
          <>
            <div className="tabla-envoltura" aria-busy={isFetching}>
              <table className="tabla">
                <thead>
                  <tr>
                    <th>Fecha</th>
                    <th>Usuario</th>
                    <th>Acción</th>
                    <th>Recurso</th>
                    <th>Resultado</th>
                    <th>IP</th>
                  </tr>
                </thead>
                <tbody>
                  {data.elementos.map((r) => (
                    <tr key={r.id}>
                      <td>{fecha(r.fecha)}</td>
                      <td>
                        {r.usuario ? (
                          <>{r.usuario.nombre}<br /><span className="tenue pequeno">{r.usuario.correo}</span></>
                        ) : (
                          <span className="tenue">{r.correoIntentado ?? "—"} <span className="pequeno">(sin cuenta)</span></span>
                        )}
                      </td>
                      <td>{ROTULO_ACCION[r.accion] ?? r.accion}</td>
                      <td className="url" title={r.recurso ?? ""}>{r.recurso ?? "—"}</td>
                      <td>
                        <span className={`estado resultado-${r.resultado.toLowerCase()}`}>
                          {ROTULO_RESULTADO[r.resultado] ?? r.resultado}
                        </span>
                      </td>
                      <td><code>{r.ipOrigen ?? "—"}</code></td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <Paginacion pagina={data.pagina} tamano={data.tamano} total={data.total} alCambiar={setPagina} />
          </>
        )}
      </section>
    </>
  );
}
