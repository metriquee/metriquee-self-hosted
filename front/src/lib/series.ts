// Helpers to turn the Query API's series into chart data (see components/charts).

import type { HttpSeriesPoint, SeriesPoint } from "./types";

export interface ChartLine {
  name: string;
  color: string;
  // null is "no data" for that point: the line breaks there instead of dropping to 0.
  values: (number | null)[];
}

export interface TimeSeries {
  t: number[]; // seconds since the epoch, one per point
  lines: ChartLine[];
}

// ISO-8601 instants as epoch seconds, the time axis of every chart.
export function epochSeconds(isos: string[]): number[] {
  return isos.map((iso) => Date.parse(iso) / 1000);
}

export function line(
  points: SeriesPoint[] | undefined,
  name: string,
  color: string,
  transform: (v: number) => number = (v) => v,
): TimeSeries {
  const pts = points ?? [];
  return {
    t: epochSeconds(pts.map((p) => p.t)),
    lines: [{ name, color, values: pts.map((p) => (p.v == null ? null : transform(p.v))) }],
  };
}

// Several metric series on one time axis (the first one's).
export function lines(
  defs: { points: SeriesPoint[] | undefined; name: string; color: string; transform?: (v: number) => number }[],
): TimeSeries {
  const base = defs[0]?.points ?? [];
  return {
    t: epochSeconds(base.map((p) => p.t)),
    lines: defs.map((d) => ({
      name: d.name,
      color: d.color,
      values: (d.points ?? []).map((p) => (p.v == null ? null : (d.transform ?? ((v) => v))(p.v))),
    })),
  };
}

// Requests per bucket (0 where there were none).
export function httpCounts(points: HttpSeriesPoint[] | undefined, color: string, name = "Requests"): TimeSeries {
  const pts = points ?? [];
  return { t: epochSeconds(pts.map((p) => p.t)), lines: [{ name, color, values: pts.map((p) => p.count) }] };
}

// Latency percentiles (gaps where there were no requests).
export function httpLatency(
  points: HttpSeriesPoint[] | undefined,
  colors: { p50: string; p95: string; p99: string },
): TimeSeries {
  const pts = points ?? [];
  return {
    t: epochSeconds(pts.map((p) => p.t)),
    lines: [
      { name: "p50", color: colors.p50, values: pts.map((p) => p.p50) },
      { name: "p95", color: colors.p95, values: pts.map((p) => p.p95) },
      { name: "p99", color: colors.p99, values: pts.map((p) => p.p99) },
    ],
  };
}

// Whether a series has any value. The API answers with empty points for what an app's runtime does not
// have, such as garbage collections by generation in Node.js.
export function hasValues(points: SeriesPoint[] | undefined): boolean {
  return (points ?? []).some((p) => p.v != null);
}

export function lastValue(points: SeriesPoint[] | undefined): number | null {
  const pts = points ?? [];
  for (let i = pts.length - 1; i >= 0; i--) if (pts[i].v != null) return pts[i].v;
  return null;
}
