import { describe, expect, it } from "vitest";
import { describeSeries, isolatedPoints, niceNum, padLonePoint, withAlpha, xRange, yRange } from "./chartMath";

describe("a series with a single point", () => {
  it("gets a real time axis around the point instead of an empty one", () => {
    const [lo, hi] = xRange(1_700_000_000, 1_700_000_000);
    expect(hi - lo).toBe(60);
    expect(lo).toBeLessThan(1_700_000_000);
    expect(hi).toBeGreaterThan(1_700_000_000);
  });

  it("gets a value axis from 0 above the value, never NaN", () => {
    const [lo, hi] = yRange(42, 42);
    expect(lo).toBe(0);
    expect(hi).toBeGreaterThan(42);
    expect(Number.isNaN(lo) || Number.isNaN(hi)).toBe(false);
  });

  it("gets an empty hour on each side, so uPlot can lay out the time axis", () => {
    const { t, lines } = padLonePoint([1_700_000_000], [[42], [null]]);
    expect(t).toEqual([1_699_996_400, 1_700_000_000, 1_700_003_600]);
    expect(lines).toEqual([
      [null, 42, null],
      [null, null, null],
    ]);
    expect(isolatedPoints(lines[0])).toEqual([1]);
  });

  it("leaves longer series as they are", () => {
    const series = { t: [1, 2], lines: [[1, 2]] };
    expect(padLonePoint(series.t, series.lines)).toEqual(series);
  });

  it("is drawn as a dot", () => {
    expect(isolatedPoints([5])).toEqual([0]);
  });
});

describe("yRange", () => {
  it("starts at 0 and leaves headroom above the top value", () => {
    const [lo, hi] = yRange(10, 100);
    expect(lo).toBe(0);
    expect(hi).toBeGreaterThan(100);
  });

  it("goes below 0 only when the data does", () => {
    expect(yRange(-20, 100)[0]).toBe(-20);
  });

  it("follows the data when min0 is off", () => {
    expect(yRange(90, 100, false)[0]).toBe(90);
  });

  it("is 0–1 without data", () => {
    expect(yRange(null, null)).toEqual([0, 1]);
  });

  it("keeps a flat zero line on the bottom of the chart", () => {
    expect(yRange(0, 0)).toEqual([0, 1]);
  });
});

describe("isolatedPoints", () => {
  it("finds values whose neighbours are gaps", () => {
    expect(isolatedPoints([1, null, 3, null, 5, 6, null])).toEqual([0, 2]);
  });

  it("keeps zero as a value: no requests is 0, not a gap", () => {
    expect(isolatedPoints([0, 0, 0])).toEqual([]);
    expect(isolatedPoints([null, 0, null])).toEqual([1]);
  });

  it("has none without data", () => {
    expect(isolatedPoints([])).toEqual([]);
    expect(isolatedPoints([null, null])).toEqual([]);
  });
});

describe("withAlpha", () => {
  it.each([
    ["#0064e0", "rgba(0, 100, 224, 0.2)"],
    ["#fff", "rgba(255, 255, 255, 0.2)"],
    ["rgb(10, 20, 30)", "rgba(10, 20, 30, 0.2)"],
  ])("%s → %s", (color, out) => {
    expect(withAlpha(color, 0.2)).toBe(out);
  });

  it("leaves a colour it does not understand alone", () => {
    expect(withAlpha("red", 0.2)).toBe("red");
  });
});

describe("niceNum", () => {
  it.each([
    [2_500_000, "2.5M"],
    [3_000_000, "3M"],
    [35_000, "35k"],
    [1_500, "1.5k"],
    [120.4, "120"],
    [12.4, "12"],
    [1.55, "1.6"],
    [0.25, "0.25"],
    [0, "0"],
    [-3.5, "-3.5"],
  ])("%d → %s", (value, label) => {
    expect(niceNum(value)).toBe(label);
  });
});

describe("describeSeries", () => {
  it("names each line's latest value and peak", () => {
    expect(describeSeries("Latency", [{ name: "p95", values: [120, null, 300, 80] }], " ms")).toBe(
      "Latency. p95: latest 80 ms, peak 300 ms.",
    );
  });
  it("says when a line has no data", () => {
    expect(describeSeries("CPU", [{ name: "CPU", values: [null, null] }])).toBe("CPU. CPU: no data.");
  });
});
