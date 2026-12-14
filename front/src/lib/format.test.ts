import { describe, expect, it } from "vitest";
import {
  fmtBytes,
  fmtMs,
  fmtNum,
  fmtPct,
  fmtRps,
  fmtUptime,
  timespanToMs,
  userLabel,
  daysUntil,
  plural,
} from "./format";

describe("plural", () => {
  it("uses the singular for exactly one", () => {
    expect(plural(1, "app")).toBe("1 app");
    expect(plural(0, "app")).toBe("0 apps");
    expect(plural(1204, "message")).toBe("1,204 messages");
    expect(plural(2, "entry", "entries")).toBe("2 entries");
  });
});

describe("fmtRps", () => {
  it.each([
    [0, "0.00"],
    [0.049, "0.05"],
    [3.4, "3.40"],
    [42.25, "42.3"],
    [1234, "1.2k"],
  ])("%d req/s → %s", (rps, text) => {
    expect(fmtRps(rps)).toBe(text);
  });

  it("shows an unknown rate as a dash", () => {
    expect(fmtRps(null)).toBe("—");
  });
});

describe("fmtMs", () => {
  it.each([
    [0, "<0.1 ms"],
    [0.04, "<0.1 ms"],
    [0.4, "0.4 ms"],
    [9.96, "10.0 ms"],
    [12.3, "12 ms"],
    [999, "999 ms"],
    [1200, "1.20 s"],
  ])("%d ms → %s", (ms, text) => {
    expect(fmtMs(ms)).toBe(text);
  });

  it("shows no value as a dash, never as 0", () => {
    expect(fmtMs(null)).toBe("—");
    expect(fmtMs(undefined)).toBe("—");
    expect(fmtMs(NaN)).toBe("—");
  });
});

describe("fmtNum", () => {
  it.each([
    [0, "0"],
    [999, "999"],
    [1_250, "1.3k"],
    [2_500_000, "2.50M"],
    [Infinity, "—"],
  ])("%d → %s", (n, text) => {
    expect(fmtNum(n)).toBe(text);
  });
});

describe("fmtBytes", () => {
  it.each([
    [512, "512 B"],
    [2048, "2.0 KB"],
    [5 * 1024 * 1024, "5.0 MB"],
    [150 * 1024 * 1024, "150 MB"],
  ])("%d → %s", (bytes, text) => {
    expect(fmtBytes(bytes)).toBe(text);
  });

  it("shows unknown sizes as a dash", () => {
    expect(fmtBytes(null)).toBe("—");
  });
});

describe("fmtPct", () => {
  it("rounds to the given decimals", () => {
    expect(fmtPct(12.345)).toBe("12.3%");
    expect(fmtPct(12.345, 2)).toBe("12.35%");
    expect(fmtPct(NaN)).toBe("—");
  });
});

describe("timespanToMs", () => {
  it("reads .NET TimeSpan strings", () => {
    expect(timespanToMs("00:00:01.5000000")).toBe(1500);
    expect(timespanToMs(null)).toBeNull();
  });
});

describe("fmtUptime", () => {
  it.each([
    [59, "0m"],
    [12 * 60, "12m"],
    [5 * 3600 + 12 * 60, "5h 12m"],
    [3 * 86400 + 4 * 3600 + 59, "3d 4h"],
  ])("%d s → %s", (seconds, text) => {
    expect(fmtUptime(seconds)).toBe(text);
  });

  it("shows an unknown uptime as a dash", () => {
    expect(fmtUptime(null)).toBe("—");
  });
});

describe("userLabel", () => {
  it("joins what the app set", () => {
    expect(userLabel({ id: "u-7", email: "ada@example.com", name: "Ada" })).toBe("Ada <ada@example.com> (u-7)");
    expect(userLabel({ email: "ada@example.com" })).toBe("ada@example.com");
    expect(userLabel({ id: "u-7" })).toBe("(u-7)");
    expect(userLabel(null)).toBeNull();
    expect(userLabel({})).toBeNull();
  });
});

describe("daysUntil", () => {
  it("counts whole days to a time, negative once past", () => {
    const now = Date.UTC(2026, 11, 14, 12);
    expect(daysUntil("2026-12-24T13:00:00Z", now)).toBe(10);
    expect(daysUntil("2026-12-13T12:00:00Z", now)).toBe(-1);
    expect(daysUntil(null, now)).toBeNull();
  });
});
