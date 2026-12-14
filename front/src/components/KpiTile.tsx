import { useApp, usePalette } from "../lib/appContext";
import { Chart } from "./Chart";

interface KpiTileProps {
  label: string;
  value: string;
  unit?: string;
  delta?: string;
  deltaColor?: string;
  // A line under the value, e.g. the range's peak.
  sub?: string;
  spark?: (number | null)[];
  sparkColor?: string;
}

export function KpiTile({ label, value, unit, delta, deltaColor, sub, spark, sparkColor }: KpiTileProps) {
  const { theme } = useApp();
  // Charts paint into SVG attributes, which are not var()-substituted, so the
  // accent has to arrive as a resolved colour rather than a token reference.
  const palette = usePalette();
  return (
    <div className="card" style={{ padding: "var(--sp-lg)", position: "relative", overflow: "hidden" }}>
      <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between" }}>
        <span
          style={{
            fontSize: "var(--fs-caption)",
            fontWeight: "var(--fw-bold)",
            letterSpacing: ".04em",
            textTransform: "uppercase",
            color: "var(--mq-stone)",
          }}
        >
          {label}
        </span>
        {delta && (
          <span
            className="mono"
            style={{
              fontSize: "var(--fs-caption)",
              fontWeight: "var(--fw-bold)",
              color: deltaColor ?? "var(--text-3)",
            }}
          >
            {delta}
          </span>
        )}
      </div>
      <div style={{ display: "flex", alignItems: "baseline", gap: 5, marginTop: 8 }}>
        <span className="mono" style={{ fontSize: "var(--fs-h2)", fontWeight: "var(--fw-bold)", lineHeight: 1.1 }}>
          {value}
        </span>
        {unit && (
          <span style={{ fontSize: "var(--fs-sm)", color: "var(--text-3)", fontWeight: "var(--fw-regular)" }}>
            {unit}
          </span>
        )}
      </div>
      {sub && (
        <div className="mono" style={{ marginTop: 4, fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
          {sub}
        </div>
      )}
      {spark && spark.length > 1 && (
        <div style={{ marginTop: 8, height: 30 }}>
          <Chart kind="sparkline" height={30} line={sparkColor ?? palette.accent} theme={theme} data={{ y: spark }} />
        </div>
      )}
    </div>
  );
}
