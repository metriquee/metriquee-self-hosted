import { useState } from "react";
import { useLogLevels, useRole, useSaveLogLevels } from "../lib/hooks";
import type { LogLevelRule } from "../lib/types";
import { Card, ProblemBanner, Skeleton } from "./ui";

const LEVELS = ["Trace", "Debug", "Information", "Warning", "Error", "Critical", "None"];
const CATEGORY = /^[A-Za-z0-9_.-]*$/;

// Which of the app's ILogger entries its SDK sends to Metriquee: category prefix → minimum level.
// The SDK reads these at start and every 60 s, so a change applies without restarting the app.
export function LogLevelsCard({ appId }: { appId: string }) {
  const { data, isLoading, error, refetch } = useLogLevels(appId);
  const save = useSaveLogLevels(appId);
  const { canEdit } = useRole();
  // Unsaved edits; null shows the saved rules.
  const [edited, setRules] = useState<LogLevelRule[] | null>(null);
  const rules = edited ?? data?.rules ?? [];

  const others = rules.filter((r) => r.category !== "");
  const fallback = rules.find((r) => r.category === "")?.level ?? "Information";
  const dirty = !!data && JSON.stringify(normalize(rules)) !== JSON.stringify(normalize(data.rules));
  const categories = others.map((r) => r.category.trim().replace(/\.?\*$/, ""));
  const invalid = others.some(
    (r, i) => !r.category.trim() || !CATEGORY.test(categories[i]) || categories.indexOf(categories[i]) !== i,
  );

  const setFallback = (level: string) => setRules([{ category: "", level }, ...others]);
  const update = (i: number, patch: Partial<LogLevelRule>) =>
    setRules([{ category: "", level: fallback }, ...others.map((r, j) => (j === i ? { ...r, ...patch } : r))]);
  const remove = (i: number) => setRules([{ category: "", level: fallback }, ...others.filter((_, j) => j !== i)]);
  const add = () => setRules([{ category: "", level: fallback }, ...others, { category: "", level: "Debug" }]);

  return (
    <Card style={{ padding: "6px 18px 16px", marginBottom: 14 }}>
      <div
        style={{
          padding: "14px 0",
          borderBottom: "1px solid var(--border)",
          display: "flex",
          alignItems: "baseline",
          gap: 10,
        }}
      >
        <span style={{ fontSize: "var(--fs-sm)", fontWeight: "var(--fw-bold)" }}>Log levels</span>
        {data && (
          <span style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
            {data.isDefault ? "defaults" : `version ${data.version}`}
          </span>
        )}
      </div>
      <p style={{ margin: "12px 0", fontSize: "var(--fs-caption)", color: "var(--text-2)", lineHeight: 1.5 }}>
        Which of the app's log entries are sent to Metriquee. The longest matching category prefix wins. The app picks
        up a change within a minute, without a restart. The app's console output keeps its own{" "}
        <span className="mono">Logging:LogLevel</span> settings.
      </p>

      {isLoading ? (
        <Skeleton height={90} />
      ) : error ? (
        <ProblemBanner error={error} onRetry={() => refetch()} />
      ) : (
        <>
          <div style={{ display: "grid", gridTemplateColumns: "1fr 160px 32px", gap: 8, alignItems: "center" }}>
            <span className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
              Every other category
            </span>
            <LevelSelect value={fallback} onChange={setFallback} disabled={!canEdit} label="Default level" />
            <span />
            {others.map((r, i) => (
              <RuleRow
                key={i}
                rule={r}
                invalid={!r.category.trim() || !CATEGORY.test(categories[i]) || categories.indexOf(categories[i]) !== i}
                disabled={!canEdit}
                onChange={(p) => update(i, p)}
                onRemove={() => remove(i)}
              />
            ))}
          </div>

          {canEdit && (
            <div style={{ display: "flex", gap: 8, marginTop: 14, alignItems: "center" }}>
              <button onClick={add} className="btn-ghost" style={{ fontSize: "var(--fs-caption)" }}>
                + Add rule
              </button>
              <span style={{ flex: 1 }} />
              {!data!.isDefault && (
                <button
                  onClick={() => save.mutate(null)}
                  disabled={save.isPending}
                  className="btn-ghost"
                  style={{ fontSize: "var(--fs-caption)" }}
                >
                  Reset to defaults
                </button>
              )}
              <button
                onClick={() => setRules(null)}
                disabled={!dirty || save.isPending}
                className="btn-ghost"
                style={{ fontSize: "var(--fs-caption)" }}
              >
                Discard
              </button>
              <button
                onClick={() => save.mutate(rules, { onSuccess: () => setRules(null) })}
                disabled={!dirty || invalid || save.isPending}
                className="btn btn-primary"
                style={{ fontSize: "var(--fs-caption)" }}
              >
                {save.isPending ? "Saving…" : "Save"}
              </button>
            </div>
          )}
          {save.error && (
            <div style={{ marginTop: 10 }}>
              <ProblemBanner error={save.error} />
            </div>
          )}
        </>
      )}
    </Card>
  );
}

function RuleRow({
  rule,
  invalid,
  disabled,
  onChange,
  onRemove,
}: {
  rule: LogLevelRule;
  invalid: boolean;
  disabled: boolean;
  onChange: (p: Partial<LogLevelRule>) => void;
  onRemove: () => void;
}) {
  return (
    <>
      <input
        value={rule.category}
        onChange={(e) => onChange({ category: e.target.value })}
        placeholder="Category prefix, e.g. MyApp.Orders"
        aria-label="Category prefix"
        aria-invalid={invalid}
        disabled={disabled}
        className="mono"
        style={{
          padding: "7px 10px",
          fontSize: "var(--fs-caption)",
          borderColor: invalid && rule.category ? "var(--err)" : undefined,
        }}
      />
      <LevelSelect
        value={rule.level}
        onChange={(level) => onChange({ level })}
        disabled={disabled}
        label={`Level for ${rule.category || "new rule"}`}
      />
      {disabled ? (
        <span />
      ) : (
        <button
          onClick={onRemove}
          aria-label={`Remove rule ${rule.category}`}
          className="btn-ghost"
          style={{ padding: "4px 8px", fontSize: "var(--fs-caption)" }}
        >
          ✕
        </button>
      )}
    </>
  );
}

function LevelSelect({
  value,
  onChange,
  disabled,
  label,
}: {
  value: string;
  onChange: (v: string) => void;
  disabled: boolean;
  label: string;
}) {
  return (
    <select
      value={value}
      onChange={(e) => onChange(e.target.value)}
      disabled={disabled}
      aria-label={label}
      style={{ padding: "7px 8px", fontSize: "var(--fs-caption)" }}
    >
      {LEVELS.map((l) => (
        <option key={l} value={l}>
          {l === "None" ? "None (send nothing)" : l}
        </option>
      ))}
    </select>
  );
}

function normalize(rules: LogLevelRule[]) {
  return [...rules].map((r) => `${r.category}=${r.level}`).sort();
}
