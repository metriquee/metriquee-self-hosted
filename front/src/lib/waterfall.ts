import type { Span } from "./types";

export interface WaterfallRow {
  span: Span;
  depth: number;
  // Where the bar starts and how wide it is, as fractions of the whole trace.
  offset: number;
  width: number;
  startMs: number;
}

export interface Waterfall {
  rows: WaterfallRow[];
  totalMs: number;
  services: string[];
  errors: number;
}

// Orders spans as a tree (each child under its parent, siblings by start time) and places each bar on the
// trace's timeline. A span whose parent was not received is shown as a root.
export function buildWaterfall(spans: Span[]): Waterfall {
  if (spans.length === 0) return { rows: [], totalMs: 0, services: [], errors: 0 };

  const start = (s: Span) => Date.parse(s.start);
  const t0 = Math.min(...spans.map(start));
  const t1 = Math.max(...spans.map((s) => start(s) + s.durationMs));
  const totalMs = Math.max(t1 - t0, 0.001);

  const ids = new Set(spans.map((s) => s.spanId));
  const children = new Map<string | null, Span[]>();
  for (const s of spans) {
    const parent = s.parentSpanId && ids.has(s.parentSpanId) && s.parentSpanId !== s.spanId ? s.parentSpanId : null;
    const list = children.get(parent) ?? [];
    list.push(s);
    children.set(parent, list);
  }
  for (const list of children.values()) list.sort((a, b) => start(a) - start(b) || b.durationMs - a.durationMs);

  const rows: WaterfallRow[] = [];
  const seen = new Set<string>();
  const visit = (span: Span, depth: number) => {
    if (seen.has(span.spanId)) return; // a cycle in bad data must not loop
    seen.add(span.spanId);
    const startMs = start(span) - t0;
    rows.push({
      span,
      depth,
      startMs,
      offset: startMs / totalMs,
      width: Math.max(span.durationMs / totalMs, 0.002),
    });
    for (const child of children.get(span.spanId) ?? []) visit(child, depth + 1);
  };
  for (const root of children.get(null) ?? []) visit(root, 0);
  // Spans only reachable through a cycle.
  for (const s of spans) if (!seen.has(s.spanId)) visit(s, 0);

  const services = [...new Set(spans.map((s) => s.service).filter((s): s is string => !!s))].sort();
  return { rows, totalMs, services, errors: spans.filter((s) => s.status === "error").length };
}
