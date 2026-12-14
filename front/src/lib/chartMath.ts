// Pure helpers for the uPlot charts (see components/charts), kept apart so they can be tested.

// Axis and tooltip numbers: 1.2M, 35k, 120, 12, 1.5, 0.25, -3.5.
export function niceNum(v: number): string {
  if (v < 0) return "-" + niceNum(-v);
  if (v >= 1000000) return (v / 1000000).toFixed(v % 1000000 === 0 ? 0 : 1) + "M";
  if (v >= 1000) return (v / 1000).toFixed(v % 1000 === 0 ? 0 : 1) + "k";
  if (v >= 100) return Math.round(v).toString();
  if (v >= 10) return v.toFixed(0);
  if (v >= 1) return v.toFixed(1);
  if (v === 0) return "0";
  return v.toFixed(2);
}

// The value axis: from 0 (unless the data goes below it or min0 is off), with headroom above the top value.
// Never empty or NaN: no data gives 0–1, a single value or a flat line a range around it.
export function yRange(min: number | null, max: number | null, min0 = true): [number, number] {
  if (min == null || max == null || !isFinite(min) || !isFinite(max)) return [0, 1];
  let lo = min0 ? Math.min(0, min) : min;
  let hi = max;
  if (hi === lo) {
    const pad = Math.abs(hi) * 0.1 || 1;
    if (!(min0 && lo === 0)) lo -= pad;
    hi += pad;
  } else hi += (hi - lo) * 0.08;
  return [lo, hi];
}

// The time axis: the data's span, or a minute around a single point so it is not drawn on an empty axis.
export function xRange(min: number | null, max: number | null): [number, number] {
  if (min == null || max == null || !isFinite(min) || !isFinite(max)) {
    const now = Math.floor(Date.now() / 1000);
    return [now - 60, now];
  }
  return min === max ? [min - 30, max + 30] : [min, max];
}

// Points with a value but no neighbour that has one: a line cannot show them, so they are drawn as dots.
export function isolatedPoints(values: ArrayLike<number | null | undefined>): number[] {
  const has = (i: number) => i >= 0 && i < values.length && values[i] != null;
  const out: number[] = [];
  for (let i = 0; i < values.length; i++) if (has(i) && !has(i - 1) && !has(i + 1)) out.push(i);
  return out;
}

// A colour with transparency, for area fills: #rgb, #rrggbb and rgb() are understood; anything else is returned as is.
export function withAlpha(color: string, alpha: number): string {
  const c = color.trim();
  let r: number, g: number, b: number;
  const hex = /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(c);
  const rgb = /^rgba?\(\s*(\d+)[,\s]+(\d+)[,\s]+(\d+)/i.exec(c);
  if (hex) {
    const h = hex[1].length === 3 ? [...hex[1]].map((x) => x + x).join("") : hex[1];
    [r, g, b] = [0, 2, 4].map((i) => parseInt(h.slice(i, i + 2), 16));
  } else if (rgb) [r, g, b] = [rgb[1], rgb[2], rgb[3]].map(Number);
  else return c;
  return `rgba(${r}, ${g}, ${b}, ${alpha})`;
}

// The text alternative of a chart: each line's latest value and peak, for screen readers.
export function describeSeries(
  title: string,
  lines: { name: string; values: (number | null | undefined)[] }[],
  unit = "",
): string {
  const parts = lines.map((l) => {
    const vs = l.values.filter((v): v is number => v != null);
    if (!vs.length) return `${l.name}: no data`;
    const latest = vs[vs.length - 1];
    return `${l.name}: latest ${niceNum(latest)}${unit}, peak ${niceNum(Math.max(...vs))}${unit}`;
  });
  return `${title}. ${parts.join("; ")}.`;
}
