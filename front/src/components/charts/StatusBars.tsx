// Vertical bars for a few labelled counts (requests per status class). Plain HTML, so the
// numbers are text that screen readers and copy-paste can reach.

import { fmtNum } from "../../lib/format";
import css from "./charts.module.css";

export interface Bar {
  label: string;
  value: number;
  // A CSS colour, e.g. var(--ok).
  color: string;
}

export function StatusBars({ bars, height, title }: { bars: Bar[]; height: number; title: string }) {
  const max = Math.max(1, ...bars.map((b) => b.value));
  return (
    <ul className={css.bars} style={{ height }} aria-label={title}>
      {bars.map((b) => (
        <li key={b.label} className={css.bar}>
          <span className={css.barValue}>{fmtNum(b.value)}</span>
          <span className={css.barTrack} aria-hidden="true">
            <span className={css.barFill} style={{ height: `${(b.value / max) * 100}%`, background: b.color }} />
          </span>
          <span className={css.barLabel}>{b.label}</span>
        </li>
      ))}
    </ul>
  );
}
