import type { Retention } from "../lib/types";

export const RETENTION_KINDS: { key: keyof Retention; label: string; hint: string }[] = [
  { key: "http", label: "HTTP requests", hint: "Requests and their bodies" },
  { key: "exceptions", label: "Exceptions", hint: "Occurrences; an issue lives as long as its latest one" },
  { key: "metrics", label: "Runtime metrics", hint: "CPU, memory, GC, thread pool" },
  { key: "health", label: "Health", hint: "Health check results" },
  { key: "logs", label: "Logs", hint: "The app's ILogger entries" },
];

export const MAX_DAYS = 3650;

export function retentionValid(r: Retention): boolean {
  return RETENTION_KINDS.every(
    ({ key }) => r[key] === null || (Number.isInteger(r[key]) && r[key]! >= 1 && r[key]! <= MAX_DAYS),
  );
}

export function sameRetention(a: Retention, b: Retention): boolean {
  return RETENTION_KINDS.every(({ key }) => a[key] === b[key]);
}

export function fmtRetention(days: number | null): string {
  return days === null ? "Unlimited" : `${days} day${days === 1 ? "" : "s"}`;
}

// One row per kind of telemetry: a number of days, or "Unlimited".
export function RetentionFields({
  value,
  onChange,
  disabled,
}: {
  value: Retention;
  onChange: (r: Retention) => void;
  disabled?: boolean;
}) {
  const unlimited = RETENTION_KINDS.some(({ key }) => value[key] === null);
  return (
    <div>
      <div style={{ display: "grid", gridTemplateColumns: "1fr 92px 110px", gap: "8px 10px", alignItems: "center" }}>
        {RETENTION_KINDS.map(({ key, label, hint }) => {
          const days = value[key];
          const bad = days !== null && !(Number.isInteger(days) && days >= 1 && days <= MAX_DAYS);
          return (
            <div key={key} style={{ display: "contents" }}>
              <div>
                <div style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)" }}>{label}</div>
                <div style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>{hint}</div>
              </div>
              <div style={{ display: "flex", alignItems: "center", gap: 5 }}>
                <input
                  type="number"
                  min={1}
                  max={MAX_DAYS}
                  value={days ?? ""}
                  disabled={disabled || days === null}
                  aria-label={`${label} retention in days`}
                  aria-invalid={bad}
                  onChange={(e) =>
                    onChange({ ...value, [key]: e.target.value === "" ? 0 : Math.floor(Number(e.target.value)) })
                  }
                  style={{
                    width: 64,
                    padding: "6px 8px",
                    fontSize: "var(--fs-caption)",
                    borderColor: bad ? "var(--err)" : undefined,
                  }}
                />
                <span style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>d</span>
              </div>
              <label
                style={{
                  display: "flex",
                  alignItems: "center",
                  gap: 6,
                  fontSize: "var(--fs-caption)",
                  color: "var(--text-2)",
                  cursor: disabled ? "default" : "pointer",
                }}
              >
                <input
                  type="checkbox"
                  checked={days === null}
                  disabled={disabled}
                  onChange={(e) => onChange({ ...value, [key]: e.target.checked ? null : 7 })}
                />
                Unlimited
              </label>
            </div>
          );
        })}
      </div>
      {unlimited && (
        <div
          role="note"
          style={{
            marginTop: 12,
            padding: "9px 12px",
            background: "var(--warn-soft)",
            border: "1px solid var(--warn)",
            borderRadius: "var(--r-lg)",
            fontSize: "var(--fs-caption)",
            lineHeight: 1.5,
          }}
        >
          Data kept without limit is never deleted, so the disk keeps filling. Watch free space (Settings → Storage) and
          plan for it.
        </div>
      )}
    </div>
  );
}
