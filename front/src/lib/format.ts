// Formatting + color helpers. Color helpers return CSS variable references
// (e.g. "var(--err-text)"), which resolve correctly in normal DOM styles. For SVG
// charts (which need a concrete color), use resolvePalette() / cssVar().

import type { HealthStatus } from "./types";

export function fmtNum(n: number): string {
  if (!isFinite(n)) return "—";
  if (Math.abs(n) >= 1e6) return (n / 1e6).toFixed(2) + "M";
  if (Math.abs(n) >= 1e3) return (n / 1e3).toFixed(1) + "k";
  return String(Math.round(n));
}

export function fmtPct(n: number, dp = 1): string {
  if (!isFinite(n)) return "—";
  return n.toFixed(dp) + "%";
}

// Requests per second: two decimals below 10 (0.05, 3.40), one below 100, whole numbers above.
export function fmtRps(n: number | null | undefined): string {
  if (n == null || !isFinite(n)) return "—";
  if (n < 10) return n.toFixed(2);
  if (n < 100) return n.toFixed(1);
  return fmtNum(Math.round(n));
}

// Durations arrive with 0.1 ms precision: "<0.1 ms", "0.4 ms", "12 ms", "1.20 s"; "—" when there is no value.
export function fmtMs(ms: number | null | undefined): string {
  if (ms == null || !isFinite(ms)) return "—";
  if (ms >= 1000) return (ms / 1000).toFixed(2) + " s";
  if (ms < 0.1) return "<0.1 ms";
  if (ms < 10) return ms.toFixed(1) + " ms";
  return Math.round(ms) + " ms";
}

export function fmtBytes(bytes: number | null | undefined): string {
  if (bytes == null) return "—";
  if (bytes < 1024) return bytes + " B";
  const units = ["KB", "MB", "GB", "TB"];
  let v = bytes / 1024;
  let i = 0;
  while (v >= 1024 && i < units.length - 1) {
    v /= 1024;
    i++;
  }
  return v.toFixed(v >= 100 ? 0 : 1) + " " + units[i];
}

export function bytesToMb(bytes: number | null | undefined): number {
  return bytes == null ? 0 : bytes / (1024 * 1024);
}

export function statusColor(code: number): string {
  if (code < 300) return "var(--ok-text)";
  if (code < 400) return "var(--info-text)";
  if (code < 500) return "var(--warn-text)";
  return "var(--err-text)";
}

export function methodColor(method: string): string {
  switch (method.toUpperCase()) {
    case "GET":
      return "var(--info-text)";
    case "POST":
      return "var(--ok-text)";
    case "PUT":
      return "var(--warn-text)";
    case "DELETE":
      return "var(--err-text)";
    case "PATCH":
      return "var(--accent)";
    default:
      return "var(--text-2)";
  }
}

export function durColor(ms: number): string {
  if (ms < 200) return "var(--text-2)";
  if (ms < 1000) return "var(--warn-text)";
  return "var(--err-text)";
}

export interface HealthMeta {
  color: string;
  soft: string;
  icon: string; // SVG path d
  label: string;
}

export function healthMeta(status: HealthStatus | null | undefined): HealthMeta {
  if (status === "Healthy")
    return { color: "var(--ok-text)", soft: "var(--ok-soft)", icon: "M20 6L9 17l-5-5", label: "Healthy" };
  if (status === "Degraded")
    return {
      color: "var(--warn-text)",
      soft: "var(--warn-soft)",
      icon: "M12 9v4M12 17h.01M10.3 3.9 1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0z",
      label: "Degraded",
    };
  if (status === "Unhealthy")
    return {
      color: "var(--err-text)",
      soft: "var(--err-soft)",
      icon: "M12 8v5M12 16h.01M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18z",
      label: "Unhealthy",
    };
  return {
    color: "var(--text-3)",
    soft: "var(--surface-3)",
    icon: "M12 8v5M12 16h.01M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18z",
    label: status || "Unknown",
  };
}

// Exceptions carry no severity in the API; classify heuristically so validation /
// cancellation noise reads as "warn" and everything else as "error".
export function exceptionLevelColor(type: string): string {
  const t = type.toLowerCase();
  if (t.includes("validation") || t.includes("taskcanceled") || t.includes("operationcanceled"))
    return "var(--warn-text)";
  return "var(--err-text)";
}

export interface IssueStatusMeta {
  color: string;
  soft: string;
  label: string;
}

// Visual treatment for an exception issue's workflow status (M2).
export function issueStatusMeta(status: string | null | undefined): IssueStatusMeta {
  switch ((status || "open").toLowerCase()) {
    case "resolved":
      return { color: "var(--ok-text)", soft: "var(--ok-soft)", label: "Resolved" };
    case "ignored":
      return { color: "var(--text-3)", soft: "var(--surface-3)", label: "Ignored" };
    case "regressed":
      return { color: "var(--err-text)", soft: "var(--err-soft)", label: "Regressed" };
    default:
      return { color: "var(--accent-2)", soft: "var(--accent-soft)", label: "Open" };
  }
}

// .NET TimeSpan string ("00:00:00.0050000") -> milliseconds.
export function timespanToMs(ts: string | null | undefined): number | null {
  if (!ts) return null;
  const m = /^(?:(\d+)\.)?(\d{2}):(\d{2}):(\d{2}(?:\.\d+)?)$/.exec(ts.trim());
  if (!m) return null;
  const days = m[1] ? parseInt(m[1], 10) : 0;
  const h = parseInt(m[2], 10);
  const min = parseInt(m[3], 10);
  const sec = parseFloat(m[4]);
  return (((days * 24 + h) * 60 + min) * 60 + sec) * 1000;
}

// "1 app", "3 apps", "1,204 messages": the count with the noun that fits it.
export function plural(n: number, one: string, many = one + "s"): string {
  return `${n.toLocaleString("en-US")} ${n === 1 ? one : many}`;
}

const rtf = new Intl.RelativeTimeFormat("en", { numeric: "auto" });
export function relTime(iso: string | null | undefined): string {
  if (!iso) return "never";
  const then = new Date(iso).getTime();
  if (isNaN(then)) return "—";
  const diffSec = Math.round((then - Date.now()) / 1000);
  const abs = Math.abs(diffSec);
  if (abs < 60) return rtf.format(Math.round(diffSec), "second");
  if (abs < 3600) return rtf.format(Math.round(diffSec / 60), "minute");
  if (abs < 86400) return rtf.format(Math.round(diffSec / 3600), "hour");
  return rtf.format(Math.round(diffSec / 86400), "day");
}

export function fmtClock(iso: string | null | undefined): string {
  if (!iso) return "—";
  const d = new Date(iso);
  if (isNaN(d.getTime())) return "—";
  const p = (n: number, w = 2) => String(n).padStart(w, "0");
  return `${p(d.getHours())}:${p(d.getMinutes())}:${p(d.getSeconds())}.${p(d.getMilliseconds(), 3)}`;
}

export function fmtDateTime(iso: string | null | undefined): string {
  if (!iso) return "—";
  const d = new Date(iso);
  if (isNaN(d.getTime())) return "—";
  return d.toLocaleString();
}

// ---- chart color resolution (SVG needs concrete colors, not var(--x)) ----
export function cssVar(name: string): string {
  return getComputedStyle(document.documentElement).getPropertyValue(name).trim();
}

export interface Palette {
  accent: string;
  accent2: string;
  ok: string;
  info: string;
  warn: string;
  err: string;
  text2: string;
  text3: string;
}

export function resolvePalette(): Palette {
  return {
    accent: cssVar("--accent"),
    accent2: cssVar("--accent-2"),
    ok: cssVar("--ok"),
    info: cssVar("--info"),
    warn: cssVar("--warn"),
    err: cssVar("--err"),
    text2: cssVar("--text-2"),
    text3: cssVar("--text-3"),
  };
}

// .NET log levels, lowest first.
export const LOG_LEVELS = ["Trace", "Debug", "Information", "Warning", "Error", "Critical"];

export function logLevelColor(level: string): { color: string; soft: string } {
  switch (level) {
    case "Critical":
    case "Error":
      return { color: "var(--err-text)", soft: "var(--err-soft)" };
    case "Warning":
      return { color: "var(--warn-text)", soft: "var(--warn-soft)" };
    case "Information":
      return { color: "var(--info-text)", soft: "var(--info-soft)" };
    default:
      return { color: "var(--text-3)", soft: "var(--surface-3)" };
  }
}

// System status levels: ok, warning (degraded), critical (down), unknown.
export function systemLevelColor(level: string): string {
  switch (level) {
    case "ok":
      return "var(--ok-text)";
    case "warning":
      return "var(--warn-text)";
    case "critical":
      return "var(--err-text)";
    default:
      return "var(--text-3)";
  }
}

// "3d 4h", "5h 12m", "12m"; "—" when unknown.
export function fmtUptime(seconds: number | null | undefined): string {
  if (seconds == null) return "—";
  const d = Math.floor(seconds / 86400);
  const h = Math.floor((seconds % 86400) / 3600);
  const m = Math.floor((seconds % 3600) / 60);
  if (d > 0) return `${d}d ${h}h`;
  if (h > 0) return `${h}h ${m}m`;
  return `${m}m`;
}

/** "Ada <ada@example.com> (u-7)" from whatever the app set with IMetriquee.SetUser; null when nothing. */
export function userLabel(
  user: { id?: string | null; email?: string | null; name?: string | null } | null | undefined,
) {
  if (!user) return null;
  const parts = [user.name, user.email && user.name ? `<${user.email}>` : user.email, user.id && `(${user.id})`];
  const label = parts.filter(Boolean).join(" ");
  return label || null;
}

// Whole days from now until an ISO time (negative once past); null without a time.
export function daysUntil(iso: string | null | undefined, nowMs: number = Date.now()): number | null {
  if (!iso) return null;
  const t = Date.parse(iso);
  return Number.isNaN(t) ? null : Math.floor((t - nowMs) / 86_400_000);
}
