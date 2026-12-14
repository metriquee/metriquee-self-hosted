// Time-range presets shared by the topbar and every data hook. The Query API
// takes `from`/`to` as ISO-8601 UTC and infers a sensible `step` when omitted.

export type RangeKey = "15m" | "1h" | "6h" | "24h" | "7d";

export interface RangePreset {
  key: RangeKey;
  label: string; // short button label
  longLabel: string; // descriptive label for headings
  seconds: number;
}

export const RANGES: RangePreset[] = [
  { key: "15m", label: "15m", longLabel: "Last 15 minutes", seconds: 15 * 60 },
  { key: "1h", label: "1h", longLabel: "Last 1 hour", seconds: 60 * 60 },
  { key: "6h", label: "6h", longLabel: "Last 6 hours", seconds: 6 * 60 * 60 },
  { key: "24h", label: "24h", longLabel: "Last 24 hours", seconds: 24 * 60 * 60 },
  { key: "7d", label: "7d", longLabel: "Last 7 days", seconds: 7 * 24 * 60 * 60 },
];

export const DEFAULT_RANGE: RangeKey = "24h";

export function rangePreset(key: RangeKey): RangePreset {
  return RANGES.find((r) => r.key === key) ?? RANGES[3];
}

export interface FromTo {
  from: string;
  to: string;
}

// Resolves a range key to an ISO from/to window ending "now". Anchored to the
// given epoch (default Date.now()) so a single render uses one consistent window.
export function rangeToFromTo(key: RangeKey, nowMs: number = Date.now()): FromTo {
  const to = new Date(nowMs);
  const from = new Date(nowMs - rangePreset(key).seconds * 1000);
  return { from: from.toISOString(), to: to.toISOString() };
}

// The length of a step such as "30s", "5m", "1h" or "1d" in seconds; null when it is not one.
export function stepSeconds(step: string | undefined): number | null {
  const m = /^(\d+)([smhd])$/.exec(step ?? "");
  if (!m) return null;
  return Number(m[1]) * { s: 1, m: 60, h: 3600, d: 86400 }[m[2] as "s" | "m" | "h" | "d"];
}

// Suggest a bucket step for /metrics so a chart has ~40-80 points across the range.
export function suggestStep(key: RangeKey): string {
  switch (key) {
    case "15m":
      return "30s";
    case "1h":
      return "1m";
    case "6h":
      return "5m";
    case "24h":
      return "30m";
    case "7d":
      return "1h";
  }
}
