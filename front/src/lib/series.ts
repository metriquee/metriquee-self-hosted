// Helpers to turn the Query API's metric series into Chart-ready {x,y} data.

import type { ChartData, ChartSeries } from "../components/Chart";
import type { SeriesPoint } from "./types";

function label(iso: string): string {
  const d = new Date(iso);
  if (isNaN(d.getTime())) return "";
  const p = (n: number) => String(n).padStart(2, "0");
  return `${p(d.getHours())}:${p(d.getMinutes())}`;
}

export function pointsToXY(points: SeriesPoint[] | undefined, transform: (v: number) => number = (v) => v): ChartData {
  const pts = points ?? [];
  return {
    x: pts.map((p) => label(p.t)),
    y: pts.map((p) => (p.v == null ? 0 : transform(p.v))),
  };
}

export function multiSeries(
  points: SeriesPoint[] | undefined,
  lines: { points: SeriesPoint[] | undefined; name: string; color: string; transform?: (v: number) => number }[],
): ChartData {
  const base = points ?? lines[0]?.points ?? [];
  return {
    x: base.map((p) => label(p.t)),
    series: lines.map<ChartSeries>((l) => ({
      name: l.name,
      color: l.color,
      y: (l.points ?? []).map((p) => (p.v == null ? 0 : (l.transform ?? ((v) => v))(p.v))),
    })),
  };
}

export function lastValue(points: SeriesPoint[] | undefined): number | null {
  const pts = points ?? [];
  for (let i = pts.length - 1; i >= 0; i--) if (pts[i].v != null) return pts[i].v;
  return null;
}

export function sparkY(points: SeriesPoint[] | undefined): number[] {
  return (points ?? []).map((p) => p.v ?? 0);
}
