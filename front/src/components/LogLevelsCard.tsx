import { useState } from "react";
import { useLogLevels, useRole, useSaveLogLevels } from "../lib/hooks";
import type { LogLevelRule } from "../lib/types";
import { Card, ProblemBanner, Skeleton } from "./ui";
import css from "./LogLevelsCard.module.css";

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
    <Card className={css.box}>
      <div className={css.row}>
        <span className={css.logLevels}>Log levels</span>
        {data && <span className={css.text}>{data.isDefault ? "defaults" : `version ${data.version}`}</span>}
      </div>
      <p className={css.text2}>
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
          <div className={css.grid}>
            <span className={`mono ${css.everyOtherCategory}`}>Every other category</span>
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
            <div className={css.row2}>
              <button onClick={add} className={`btn-ghost ${css.addRule}`}>
                + Add rule
              </button>
              <span className={css.box2} />
              {!data!.isDefault && (
                <button
                  onClick={() => save.mutate(null)}
                  disabled={save.isPending}
                  className={`btn-ghost ${css.addRule}`}
                >
                  Reset to defaults
                </button>
              )}
              <button
                onClick={() => setRules(null)}
                disabled={!dirty || save.isPending}
                className={`btn-ghost ${css.addRule}`}
              >
                Discard
              </button>
              <button
                onClick={() => save.mutate(rules, { onSuccess: () => setRules(null) })}
                disabled={!dirty || invalid || save.isPending}
                className={`btn btn-primary ${css.addRule}`}
              >
                {save.isPending ? "Saving…" : "Save"}
              </button>
            </div>
          )}
          {save.error && (
            <div className={css.box3}>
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
        className={`mono ${css.ruleRowInput}`}
        style={{ borderColor: invalid && rule.category ? "var(--err)" : undefined }}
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
          className={`btn-ghost ${css.ruleRowButton}`}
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
      className={css.levelSelectInput}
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
