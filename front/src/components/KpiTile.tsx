import { usePalette } from "../lib/appContext";
import { Sparkline } from "./charts/Sparkline";
import css from "./KpiTile.module.css";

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
  // Charts paint on a canvas, which does not resolve var(), so the colour arrives resolved.
  const palette = usePalette();
  return (
    <div className={`card ${css.box}`}>
      <div className={css.row}>
        <span className={css.label}>{label}</span>
        {delta && (
          <span className={`mono ${css.delta}`} style={{ color: deltaColor ?? "var(--text-3)" }}>
            {delta}
          </span>
        )}
      </div>
      <div className={css.row2}>
        <span className={`mono ${css.value}`}>{value}</span>
        {unit && <span className={css.unit}>{unit}</span>}
      </div>
      {sub && <div className={`mono ${css.sub}`}>{sub}</div>}
      {spark && spark.length > 1 && (
        <div className={css.box2}>
          <Sparkline values={spark} color={sparkColor ?? palette.accent} height={30} label={`${label} trend`} />
        </div>
      )}
    </div>
  );
}
