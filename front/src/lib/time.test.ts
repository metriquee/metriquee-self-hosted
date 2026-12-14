import { describe, expect, it } from "vitest";
import { RANGES, rangeToFromTo, stepSeconds, suggestStep } from "./time";

describe("time ranges", () => {
  it("end at the given moment and span the preset", () => {
    const now = Date.UTC(2026, 5, 1, 12, 0, 0);
    const { from, to } = rangeToFromTo("1h", now);
    expect(to).toBe("2026-06-01T12:00:00.000Z");
    expect(from).toBe("2026-06-01T11:00:00.000Z");
  });

  it("suggest a step that gives a readable number of points", () => {
    for (const range of RANGES) {
      const step = suggestStep(range.key);
      const unit = { s: 1, m: 60, h: 3600, d: 86400 }[step.slice(-1)]!;
      const points = range.seconds / (Number(step.slice(0, -1)) * unit);
      expect(points).toBeGreaterThanOrEqual(24);
      expect(points).toBeLessThanOrEqual(2000);
    }
  });

  it("read a step's length in seconds", () => {
    expect(stepSeconds("30s")).toBe(30);
    expect(stepSeconds("5m")).toBe(300);
    expect(stepSeconds("1h")).toBe(3600);
    expect(stepSeconds("1d")).toBe(86400);
    expect(stepSeconds("—")).toBeNull();
    expect(stepSeconds(undefined)).toBeNull();
  });
});
