import { useState } from "react";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import {
  Area, AreaChart, Bar, BarChart, CartesianGrid, Cell, Legend, ResponsiveContainer, Tooltip, XAxis, YAxis,
} from "recharts";
import { api } from "../api/cliente";
import type { Metricas as DatosMetricas } from "../api/tipos";
import { useSesion } from "../autenticacion/ContextoSesion";
import { Grafica } from "../componentes/Grafica";
import { limiteDia, ROTULO_PERFIL } from "../componentes/formato";

// Mismos colores que las insignias de severidad y de Prioridad IA (estilos.css).
const COLOR = { alta: "#b91c1c", media: "#c2410c", baja: "#a16207", informativa: "#475569" } as const;
const COLOR_IA = { alta: "#6d28d9", media: "#8b5cf6", baja: "#c4b5fd", pendiente: "#94a3b8" } as const;
const SEVERIDADES = [
  { clave: "alta", nombre: "Alta" },
  { clave: "media", nombre: "Media" },
  { clave: "baja", nombre: "Baja" },
  { clave: "informativa", nombre: "Informativa" },
] as const;

const fechaCorta = (iso: string) => new Date(iso).toLocaleString("es-CO", { day: "2-digit", month: "short", hour: "2-digit", minute: "2-digit" });
const minutos = (s: number | null) => (s == null ? "—" : s >= 60 ? `${(s / 60).toFixed(1)} min` : `${Math.round(s)} s`);
const ejes = { tick: { fontSize: 12, fill: "#475569" }, stroke: "#cbd5e1" };

export function Metricas() {
  const { esAdmin } = useSesion();
  const [borrador, setBorrador] = useState({ desde: "", hasta: "" });
  const [rango, setRango] = useState({ desde: "", hasta: "" });

  const { data, isLoading, error } = useQuery({
    queryKey: ["metricas", rango],
    queryFn: () => {
      const q = new URLSearchParams();
      if (rango.desde) q.set("desde", limiteDia(rango.desde, false));
      if (rango.hasta) q.set("hasta", limiteDia(rango.hasta, true));
      return api<DatosMetricas>(`/api/metricas?${q}`);
    },
    placeholderData: keepPreviousData,
  });

  const encabezado = (
    <>
      <h1>{esAdmin ? "Métricas de la plataforma" : "Mis métricas"}</h1>
      <form
        className="tarjeta filtros filtros-columna"
        onSubmit={(e) => {
          e.preventDefault();
          setRango(borrador);
        }}
      >
        <label>Desde<input type="date" value={borrador.desde} onChange={(e) => setBorrador({ ...borrador, desde: e.target.value })} /></label>
        <label>Hasta<input type="date" value={borrador.hasta} onChange={(e) => setBorrador({ ...borrador, hasta: e.target.value })} /></label>
        <div className="botones">
          <button className="boton" type="submit">Aplicar</button>
          <button className="boton-claro" type="button" onClick={() => { setBorrador({ desde: "", hasta: "" }); setRango({ desde: "", hasta: "" }); }}>
            Todo el periodo
          </button>
        </div>
        <p className="tenue pequeno">Se consideran los escaneos solicitados en el periodo; los hallazgos provienen de escaneos terminados.</p>
      </form>
    </>
  );

  if (isLoading) return <>{encabezado}<p className="tenue">Cargando…</p></>;
  if (error || !data) return <>{encabezado}<div className="aviso error">No se pudieron cargar las métricas.</div></>;

  const t = data.totales;
  const s = data.porSeveridad;
  const severidad = SEVERIDADES.map((x) => ({ nombre: x.nombre, total: s[x.clave], color: COLOR[x.clave] }));
  const ia = [
    { nombre: "Alta", total: data.prioridadIA.alta, color: COLOR_IA.alta },
    { nombre: "Media", total: data.prioridadIA.media, color: COLOR_IA.media },
    { nombre: "Baja", total: data.prioridadIA.baja, color: COLOR_IA.baja },
    { nombre: "Pendiente", total: data.prioridadIA.pendiente, color: COLOR_IA.pendiente },
  ];
  const duraciones = data.duracionPorPerfil.map((d) => ({
    nombre: ROTULO_PERFIL[d.perfil] ?? d.perfil,
    minutos: d.promedioSegundos == null ? 0 : Math.round((d.promedioSegundos / 60) * 10) / 10,
    escaneos: d.escaneos,
    texto: minutos(d.promedioSegundos),
  }));
  const evolucion = data.evolucion.map((p) => ({ ...p, rotulo: fechaCorta(p.fecha) }));

  return (
    <>
      {encabezado}

      <section className="tarjetas">
        <div className="tarjeta indicador"><span className="etiqueta">Escaneos terminados</span><strong>{t.escaneosTerminados}</strong>
          <span className="tenue pequeno">{t.escaneos} solicitados · {t.escaneosFallidos} fallidos</span></div>
        <div className="tarjeta indicador"><span className="etiqueta">Hallazgos</span><strong>{t.hallazgos}</strong>
          <span className="tenue pequeno">{t.activos} activo(s)</span></div>
        <div className="tarjeta indicador sev-borde-alta"><span className="etiqueta">Severidad Alta</span><strong className="txt-alta">{s.alta}</strong></div>
        <div className="tarjeta indicador indicador-ia"><span className="etiqueta">Posibles falsos positivos (IA)</span>
          <strong>{t.porcentajePosiblesFp.toLocaleString("es-CO")} %</strong>
          <span className="tenue pequeno">{t.posiblesFalsosPositivos} de {t.hallazgosAnalizados} analizados (prob. ≥ 0,5)</span></div>
      </section>

      <div className="dos-columnas">
        <Grafica titulo="Hallazgos por severidad" datos={severidad.map((x) => [x.nombre, x.total])} vacio={t.hallazgos === 0}>
          <ResponsiveContainer>
            <BarChart data={severidad} margin={{ top: 8, right: 12, left: 0, bottom: 4 }}>
              <CartesianGrid strokeDasharray="3 3" vertical={false} />
              <XAxis dataKey="nombre" {...ejes} />
              <YAxis allowDecimals={false} {...ejes} label={{ value: "Hallazgos", angle: -90, position: "insideLeft", fontSize: 12 }} />
              <Tooltip formatter={(v) => [v, "Hallazgos"]} />
              <Bar dataKey="total" name="Hallazgos" radius={[4, 4, 0, 0]}>
                {severidad.map((x) => <Cell key={x.nombre} fill={x.color} />)}
              </Bar>
            </BarChart>
          </ResponsiveContainer>
        </Grafica>

        <Grafica titulo="Hallazgos por categoría OWASP Top 10:2025" datos={data.porCategoria.map((c) => [`${c.codigo} ${c.nombre}`, c.total])}
          vacio={t.hallazgos === 0}>
          <ResponsiveContainer>
            <BarChart data={data.porCategoria} layout="vertical" margin={{ top: 4, right: 16, left: 4, bottom: 4 }}>
              <CartesianGrid strokeDasharray="3 3" horizontal={false} />
              <XAxis type="number" allowDecimals={false} {...ejes} />
              <YAxis type="category" dataKey="codigo" width={40} {...ejes} />
              <Tooltip formatter={(v) => [v, "Hallazgos"]}
                labelFormatter={(codigo) => {
                  const c = data.porCategoria.find((x) => x.codigo === codigo);
                  return c ? `${c.codigo}:2025 – ${c.nombre}` : String(codigo);
                }} />
              <Bar dataKey="total" name="Hallazgos" fill="#1d4ed8" radius={[0, 4, 4, 0]} />
            </BarChart>
          </ResponsiveContainer>
        </Grafica>
      </div>

      <Grafica titulo="Evolución por escaneo terminado" alto={300}
        descripcion={`Hallazgos por severidad en los últimos ${evolucion.length} escaneo(s) terminados, en orden cronológico.`}
        datos={evolucion.map((p) => [`${p.rotulo} · ${p.activo}`, `Alta ${p.alta}, Media ${p.media}, Baja ${p.baja}, Informativa ${p.informativa}`])}
        vacio={evolucion.length === 0}>
        <ResponsiveContainer>
          <AreaChart data={evolucion} margin={{ top: 8, right: 16, left: 0, bottom: 4 }}>
            <CartesianGrid strokeDasharray="3 3" />
            <XAxis dataKey="rotulo" {...ejes} />
            <YAxis allowDecimals={false} {...ejes} label={{ value: "Hallazgos", angle: -90, position: "insideLeft", fontSize: 12 }} />
            <Tooltip labelFormatter={(rotulo, carga) => {
              const activo = (carga?.[0]?.payload as { activo?: string } | undefined)?.activo;
              return activo ? `${rotulo} · ${activo}` : String(rotulo);
            }} />
            <Legend />
            {SEVERIDADES.map((x) => (
              <Area key={x.clave} type="monotone" dataKey={x.clave} name={x.nombre} stackId="sev"
                stroke={COLOR[x.clave]} fill={COLOR[x.clave]} fillOpacity={0.25} />
            ))}
          </AreaChart>
        </ResponsiveContainer>
      </Grafica>

      <div className="dos-columnas">
        <Grafica titulo="Duración promedio por perfil" descripcion="Desde que el Worker inicia el escaneo hasta que termina."
          datos={duraciones.map((d) => [d.nombre, `${d.texto} (${d.escaneos} escaneo(s))`])}
          vacio={duraciones.every((d) => d.escaneos === 0)}>
          <ResponsiveContainer>
            <BarChart data={duraciones} margin={{ top: 8, right: 12, left: 0, bottom: 4 }}>
              <CartesianGrid strokeDasharray="3 3" vertical={false} />
              <XAxis dataKey="nombre" {...ejes} />
              <YAxis {...ejes} label={{ value: "Minutos", angle: -90, position: "insideLeft", fontSize: 12 }} />
              <Tooltip formatter={(_v, _n, item) => {
                const d = item.payload as (typeof duraciones)[number];
                return [`${d.texto} · ${d.escaneos} escaneo(s)`, "Promedio"];
              }} />
              <Bar dataKey="minutos" name="Minutos" radius={[4, 4, 0, 0]}>
                {duraciones.map((d) => <Cell key={d.nombre} fill={d.nombre === "Completo" ? "#6d28d9" : "#0369a1"} />)}
              </Bar>
            </BarChart>
          </ResponsiveContainer>
        </Grafica>

        <Grafica titulo="Distribución de Prioridad IA" descripcion="Dato adicional del modelo; no sustituye la severidad del escáner."
          datos={ia.map((x) => [x.nombre, x.total])} vacio={t.hallazgos === 0}>
          <ResponsiveContainer>
            <BarChart data={ia} margin={{ top: 8, right: 12, left: 0, bottom: 4 }}>
              <CartesianGrid strokeDasharray="3 3" vertical={false} />
              <XAxis dataKey="nombre" {...ejes} />
              <YAxis allowDecimals={false} {...ejes} label={{ value: "Hallazgos", angle: -90, position: "insideLeft", fontSize: 12 }} />
              <Tooltip formatter={(v) => [v, "Hallazgos"]} />
              <Bar dataKey="total" name="Hallazgos" radius={[4, 4, 0, 0]}>
                {ia.map((x) => <Cell key={x.nombre} fill={x.color} />)}
              </Bar>
            </BarChart>
          </ResponsiveContainer>
        </Grafica>
      </div>
    </>
  );
}
