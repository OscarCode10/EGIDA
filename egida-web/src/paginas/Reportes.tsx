import { useQuery } from "@tanstack/react-query";
import { Link } from "react-router";
import { api } from "../api/cliente";
import type { Escaneo } from "../api/tipos";
import { useSesion } from "../autenticacion/ContextoSesion";
import { BotonesReporte } from "../componentes/BotonesReporte";
import { InsigniaPerfil } from "../componentes/Insignias";
import { fecha } from "../componentes/formato";

export function Reportes() {
  const { esAdmin } = useSesion();
  const { data, isLoading, error } = useQuery({
    queryKey: ["escaneos", "terminados"],
    queryFn: () => api<Escaneo[]>("/api/escaneos?estado=Terminado&limite=100"),
  });

  return (
    <>
      <h1>Reportes</h1>
      <p className="tenue">
        Exporta los resultados de los escaneos terminados: <strong>CSV</strong> (separado por punto y coma, listo para Excel)
        o <strong>PDF</strong> (resumen por severidad y tabla de hallazgos con categoría OWASP y análisis IA).
      </p>
      <section className="tarjeta">
        {isLoading ? (
          <p className="tenue">Cargando…</p>
        ) : error ? (
          <div className="aviso error">No se pudieron cargar los escaneos.</div>
        ) : !data?.length ? (
          <p className="tenue">Aún no hay escaneos terminados. <Link to="/escaneos">Ir a escaneos</Link></p>
        ) : (
          <div className="tabla-envoltura">
            <table className="tabla">
              <thead>
                <tr>
                  <th>Finalizado</th>
                  <th>Activo</th>
                  {esAdmin && <th>Propietario</th>}
                  <th>Perfil</th>
                  <th>Hallazgos</th>
                  <th>Alta / Media / Baja / Info</th>
                  <th className="acciones">Descargar</th>
                </tr>
              </thead>
              <tbody>
                {data.map((e) => (
                  <tr key={e.id}>
                    <td>{fecha(e.finalizadoEn)}</td>
                    <td><Link to={`/escaneos/${e.id}`}>{e.activo.nombre}</Link><br /><span className="tenue pequeno">{e.activo.url}</span></td>
                    {esAdmin && <td>{e.activo.propietario.nombre}</td>}
                    <td><InsigniaPerfil perfil={e.perfil} /></td>
                    <td>{e.totalHallazgos}</td>
                    <td>
                      <span className="txt-alta">{e.conteoPorSeveridad.alta}</span> / <span className="txt-media">{e.conteoPorSeveridad.media}</span>
                      {" / "}<span className="txt-baja">{e.conteoPorSeveridad.baja}</span> / <span className="txt-info">{e.conteoPorSeveridad.informativa}</span>
                    </td>
                    <td className="acciones"><BotonesReporte escaneoId={e.id} /></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </>
  );
}
