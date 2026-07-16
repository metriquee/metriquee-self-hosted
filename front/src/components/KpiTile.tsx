import { useApp } from "../lib/appContext";
import { Chart } from "./Chart";

interface KpiTileProps {
  label: string;
  value: string;
  unit?: string;
  delta?: string;
  deltaColor?: string;
  spark?: number[];
  sparkColor?: string;
}

export function KpiTile({ label, value, unit, delta, deltaColor, spark, sparkColor = "#8b5cf6" }: KpiTileProps) {
  const { theme } = useApp();
  return (
    <div className="card" style={{ padding: "14px 15px", position: "relative", overflow: "hidden" }}>
      <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between" }}>
        <span style={{ fontSize: 11, fontWeight: 600, letterSpacing: ".04em", textTransform: "uppercase", color: "var(--text-3)" }}>
          {label}
        </span>
        {delta && (
          <span className="mono" style={{ fontSize: 11, fontWeight: 600, color: deltaColor ?? "var(--text-3)" }}>
            {delta}
          </span>
        )}
      </div>
      <div style={{ display: "flex", alignItems: "baseline", gap: 5, marginTop: 8 }}>
        <span className="mono" style={{ fontSize: 27, fontWeight: 700, letterSpacing: "-.02em" }}>
          {value}
        </span>
        {unit && <span style={{ fontSize: 13, color: "var(--text-3)", fontWeight: 500 }}>{unit}</span>}
      </div>
      {spark && spark.length > 1 && (
        <div style={{ marginTop: 8, height: 30 }}>
          <Chart kind="sparkline" height={30} line={sparkColor} theme={theme} data={{ y: spark }} />
        </div>
      )}
    </div>
  );
}
