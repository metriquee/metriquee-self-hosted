import type { Retention } from "../lib/types";
import css from "./RetentionFields.module.css";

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
      <div className={css.grid}>
        {RETENTION_KINDS.map(({ key, label, hint }) => {
          const days = value[key];
          const bad = days !== null && !(Number.isInteger(days) && days >= 1 && days <= MAX_DAYS);
          return (
            <div key={key} className={css.box}>
              <div>
                <div className={css.label}>{label}</div>
                <div className={css.hint}>{hint}</div>
              </div>
              <div className={css.row}>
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
                  className={css.input}
                  style={{ borderColor: bad ? "var(--err)" : undefined }}
                />
                <span className={css.hint}>d</span>
              </div>
              <label className={css.label2} style={{ cursor: disabled ? "default" : "pointer" }}>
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
        <div role="note" className={css.text}>
          Data kept without limit is never deleted, so the disk keeps filling. Watch free space (Settings → Storage) and
          plan for it.
        </div>
      )}
    </div>
  );
}
