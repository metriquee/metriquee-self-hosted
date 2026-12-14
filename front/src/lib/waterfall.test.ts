import { describe, expect, it } from "vitest";
import { buildWaterfall } from "./waterfall";
import type { Span } from "./types";

const span = (
  id: string,
  parent: string | null,
  startMs: number,
  durationMs: number,
  extra: Partial<Span> = {},
): Span => ({
  spanId: id,
  parentSpanId: parent,
  name: id,
  kind: "internal",
  start: new Date(Date.UTC(2026, 0, 1) + startMs).toISOString(),
  durationMs,
  status: "ok",
  statusMessage: null,
  service: "api",
  scope: null,
  environment: null,
  release: null,
  host: null,
  attributes: null,
  events: null,
  ...extra,
});

describe("buildWaterfall", () => {
  it("nests children under parents, orders siblings by start and places bars on the timeline", () => {
    const w = buildWaterfall([
      span("db2", "root", 60, 20),
      span("root", null, 0, 100),
      span("db1", "root", 10, 30, { status: "error", service: "db" }),
      span("q", "db1", 15, 5),
    ]);
    expect(w.rows.map((r) => [r.span.spanId, r.depth])).toEqual([
      ["root", 0],
      ["db1", 1],
      ["q", 2],
      ["db2", 1],
    ]);
    expect(w.totalMs).toBe(100);
    expect(w.rows[3].offset).toBeCloseTo(0.6);
    expect(w.rows[3].width).toBeCloseTo(0.2);
    expect(w.services).toEqual(["api", "db"]);
    expect(w.errors).toBe(1);
  });

  it("shows spans with a missing parent as roots and survives cycles", () => {
    const w = buildWaterfall([span("a", "gone", 0, 10), span("b", "c", 1, 1), span("c", "b", 2, 1)]);
    expect(w.rows.map((r) => r.span.spanId).sort()).toEqual(["a", "b", "c"]);
    expect(w.rows.find((r) => r.span.spanId === "a")!.depth).toBe(0);
  });
});
