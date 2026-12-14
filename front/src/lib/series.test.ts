import { describe, expect, it } from "vitest";
import { httpCounts, httpLatency, lastValue, multiSeries, pointsToXY } from "./series";
import type { HttpSeriesPoint, SeriesPoint } from "./types";

const t = (minute: number) => new Date(Date.UTC(2026, 0, 1, 10, minute)).toISOString();

describe("HTTP series", () => {
  const points: HttpSeriesPoint[] = [
    { t: t(0), count: 10, errors4xx: 1, errors5xx: 0, p50: 12, p95: 40, p99: 90 },
    { t: t(1), count: 0, errors4xx: 0, errors5xx: 0, p50: null, p95: null, p99: null },
    { t: t(2), count: 4, errors4xx: 0, errors5xx: 1, p50: 0.4, p95: 1.2, p99: 3 },
  ];

  it("counts a quiet bucket as 0 requests", () => {
    expect(httpCounts(points).y).toEqual([10, 0, 4]);
  });

  it("leaves latency empty (a gap) where there were no requests", () => {
    const latency = httpLatency(points, { p50: "a", p95: "b", p99: "c" });
    expect(latency.series?.map((s) => s.name)).toEqual(["p50", "p95", "p99"]);
    expect(latency.series?.[1].y).toEqual([40, null, 1.2]);
    expect(latency.x).toHaveLength(3);
  });

  it("is empty without data", () => {
    expect(httpCounts(undefined)).toEqual({ x: [], y: [] });
  });
});

describe("metric series", () => {
  const points: SeriesPoint[] = [
    { t: t(0), v: 1024 * 1024 },
    { t: t(1), v: null },
    { t: t(2), v: 2 * 1024 * 1024 },
  ];

  it("keeps missing values missing through a transform", () => {
    expect(pointsToXY(points, (v) => v / 1024 / 1024).y).toEqual([1, null, 2]);
    expect(multiSeries(points, [{ points, name: "MB", color: "x", transform: (v) => v / 1024 }]).series?.[0].y).toEqual([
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
