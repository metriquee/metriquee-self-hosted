import { describe, expect, it } from "vitest";
import { hasValues, httpCounts, httpLatency, lastValue, line, lines } from "./series";
import type { HttpSeriesPoint, SeriesPoint } from "./types";

const t = (minute: number) => new Date(Date.UTC(2026, 0, 1, 10, minute)).toISOString();
const sec = (minute: number) => Date.UTC(2026, 0, 1, 10, minute) / 1000;

describe("HTTP series", () => {
  const points: HttpSeriesPoint[] = [
    { t: t(0), count: 10, errors4xx: 1, errors5xx: 0, p50: 12, p95: 40, p99: 90 },
    { t: t(1), count: 0, errors4xx: 0, errors5xx: 0, p50: null, p95: null, p99: null },
    { t: t(2), count: 4, errors4xx: 0, errors5xx: 1, p50: 0.4, p95: 1.2, p99: 3 },
  ];

  it("counts a quiet bucket as 0 requests on an epoch-seconds time axis", () => {
    const counts = httpCounts(points, "c");
    expect(counts.t).toEqual([sec(0), sec(1), sec(2)]);
    expect(counts.lines[0].values).toEqual([10, 0, 4]);
  });

  it("leaves latency empty (a gap) where there were no requests", () => {
    const latency = httpLatency(points, { p50: "a", p95: "b", p99: "c" });
    expect(latency.lines.map((s) => s.name)).toEqual(["p50", "p95", "p99"]);
    expect(latency.lines[1].values).toEqual([40, null, 1.2]);
    expect(latency.t).toHaveLength(3);
  });

  it("is empty without data", () => {
    expect(httpCounts(undefined, "c")).toEqual({ t: [], lines: [{ name: "Requests", color: "c", values: [] }] });
  });
});

describe("metric series", () => {
  const points: SeriesPoint[] = [
    { t: t(0), v: 1024 * 1024 },
    { t: t(1), v: null },
    { t: t(2), v: 2 * 1024 * 1024 },
  ];

  it("has values when any point has one", () => {
    expect(hasValues(points)).toBe(true);
    expect(hasValues([{ t: t(0), v: 0 }])).toBe(true);
    expect(hasValues([{ t: t(0), v: null }])).toBe(false);
    expect(hasValues(undefined)).toBe(false);
  });

  it("keeps missing values missing through a transform", () => {
    expect(line(points, "MB", "x", (v) => v / 1024 / 1024).lines[0].values).toEqual([1, null, 2]);
    expect(lines([{ points, name: "KB", color: "x", transform: (v) => v / 1024 }]).lines[0].values).toEqual([
      1024,
      null,
      2048,
    ]);
  });

  it("takes the last value that exists", () => {
    expect(lastValue([...points, { t: t(3), v: null }])).toBe(2 * 1024 * 1024);
    expect(lastValue([])).toBeNull();
  });
});
