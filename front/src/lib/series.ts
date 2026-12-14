// Helpers to turn the Query API's metric series into Chart-ready {x,y} data.

import type { ChartData, ChartSeries } from "../components/Chart";
import type { HttpSeriesPoint, SeriesPoint } from "./types";

function label(iso: string): string {
  const d = new Date(iso);
  if (isNaN(d.getTime())) return "";
  const p = (n: number) => String(n).padStart(2, "0");
  return `${p(d.getHours())}:${p(d.getMinutes())}`;
}

// A null value is "no data" for that bucket: the chart leaves a gap there instead of drawing 0.
export function pointsToXY(points: SeriesPoint[] | undefined, transform: (v: number) => number = (v) => v): ChartData {
  const pts = points ?? [];
  return {
    x: pts.map((p) => label(p.t)),
    y: pts.map((p) => (p.v == null ? null : transform(p.v))),
  };
}

// Requests per bucket (0 where there were none) and latency percentiles (gaps where there were none).
export function httpCounts(points: HttpSeriesPoint[] | undefined): ChartData {
  const pts = points ?? [];
  return { x: pts.map((p) => label(p.t)), y: pts.map((p) => p.count) };
}

export function httpLatency(
  points: HttpSeriesPoint[] | undefined,
  colors: { p50: string; p95: string; p99: string },
): ChartData {
  const pts = points ?? [];
  return {
    x: pts.map((p) => label(p.t)),
    series: [
      { name: "p50", color: colors.p50, y: pts.map((p) => p.p50) },
      { name: "p95", color: colors.p95, y: pts.map((p) => p.p95) },
      { name: "p99", color: colors.p99, y: pts.map((p) => p.p99) },
    ],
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
      y: (l.points ?? []).map((p) => (p.v == null ? null : (l.transform ?? ((v) => v))(p.v))),
    })),
  };
}

export function lastValue(points: SeriesPoint[] | undefined): number | null {
  const pts = points ?? [];
  for (let i = pts.length - 1; i >= 0; i--) if (pts[i].v != null) return pts[i].v;
  return null;
}

export function sparkY(points: SeriesPoint[] | undefined): (number | null)[] {
  return (points ?? []).map((p) => p.v);
}
