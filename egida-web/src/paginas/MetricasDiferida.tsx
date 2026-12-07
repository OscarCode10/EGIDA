import { lazy, Suspense } from "react";

// Recharts pesa ~450 kB: la página de métricas se descarga solo cuando se visita.
const Metricas = lazy(() => import("./Metricas").then((m) => ({ default: m.Metricas })));

export function MetricasDiferida() {
  return (
    <Suspense fallback={<p className="tenue">Cargando…</p>}>
      <Metricas />
    </Suspense>
  );
}
