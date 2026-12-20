import { useState } from "react";
import { useParams } from "react-router-dom";
import { usePalette } from "../lib/appContext";
import { useDeleteSlo, useRole, useSaveSlo, useSlo, useSlos } from "../lib/hooks";
import { fmtNum, plural } from "../lib/format";
import type { Slo, SloInput } from "../lib/types";
import { TimeChart } from "../components/charts/TimeChart";
import { epochSeconds } from "../lib/series";
import { Card, EmptyState, ProblemBanner, Skeleton } from "../components/ui";
import css from "./SlosPage.module.css";

const EMPTY: SloInput = {
  name: "",
  kind: "availability",
  objectivePercent: 99.9,
  latencyMs: null,
  windowDays: 30,
  route: null,
  method: null,
  environment: null,
};

function fmt(v: number | null, dp = 2) {
  return v == null ? "—" : `${v.toFixed(dp)}%`;
}

function budgetColor(v: number | null) {
  if (v == null) return "var(--text-2)";
  if (v < 0) return "var(--err)";
  if (v < 25) return "var(--warn)";
  return "var(--ok)";
}

export function describeSlo(s: Pick<Slo, "kind" | "objectivePercent" | "latencyMs" | "windowDays">): string {
  const what = s.kind === "latency" ? `faster than ${s.latencyMs} ms` : "without a 5xx";
  return `${s.objectivePercent}% of requests ${what}, over ${plural(s.windowDays, "day")}`;
}

// An app's service level objectives over its own requests, with the error budget left.
export function SlosPage() {
  const { appId = "" } = useParams();
  const { canEdit } = useRole();
  const slos = useSlos(appId);
  const [editing, setEditing] = useState<Slo | "new" | null>(null);
  const [open, setOpen] = useState<string | null>(null);

  return (
    <div className={css.box}>
      <div className={css.row}>
        <div>
          <h1 className={css.slos}>SLOs</h1>
          <p className={css.text}>
            Objectives over this app's own requests (sampled ones count by their weight). Alert on a fast burn with the
            "SLO fast burn" rule.
          </p>
        </div>
        {canEdit && editing === null && (
          <button
            className={`btn btn-primary ${css.addSlo}`}

            onClick={() => setEditing("new")}
          >
            Add SLO
          </button>
        )}
      </div>

      {editing !== null && (
        <SloForm appId={appId} slo={editing === "new" ? null : editing} onDone={() => setEditing(null)} />
      )}

      {slos.isLoading ? (
        <Skeleton height={120} />
      ) : slos.error ? (
        <ProblemBanner error={slos.error} onRetry={() => slos.refetch()} />
      ) : slos.data!.length === 0 ? (
        <Card>
          <EmptyState title="No SLOs yet" hint="For example: 99.9% of requests without a 5xx over 30 days." />
        </Card>
      ) : (
        <Card className={css.box2}>
          {slos.data!.map((s) => (
            <div key={s.id} className={css.box3}>
              <button
                onClick={() => setOpen((o) => (o === s.id ? null : s.id))}
                aria-expanded={open === s.id}
                className={`row-hover ${css.button}`}
                style={{ background: open === s.id ? "var(--surface-2)" : "none" }}
              >
                <span className={css.box4}>
                  <div className={css.name}>{s.name}</div>
                  <div className={css.text2}>
                    {describeSlo(s)}
                    {s.route ? ` · ${s.method ?? ""} ${s.route}` : ""}
                    {s.environment ? ` · ${s.environment}` : ""}
                  </div>
                </span>
                <Stat label="Now" value={fmt(s.compliancePercent, 3)} />
                <Stat
                  label="Budget left"
                  value={fmt(s.budgetRemainingPercent, 1)}
                  color={budgetColor(s.budgetRemainingPercent)}
                />
                <Stat
                  label="Burn (1h)"
                  value={s.burnRate1h == null ? "—" : `${s.burnRate1h.toFixed(1)}×`}
                  color={s.burnRate1h != null && s.burnRate1h >= 1 ? "var(--warn-text)" : undefined}
                />
                <Stat label="Requests" value={fmtNum(s.requests)} />
              </button>
              {open === s.id && (
                <SloDetail appId={appId} id={s.id} onEdit={canEdit ? () => setEditing(s) : undefined} />
              )}
            </div>
          ))}
        </Card>
      )}
    </div>
  );
}

function Stat({ label, value, color }: { label: string; value: string; color?: string }) {
  return (
    <span>
      <div className={css.text2}>{label}</div>
      <span className={css.name} style={{ color: color ?? "var(--text)" }}>
        {value}
      </span>
    </span>
  );
}

function SloDetail({ appId, id, onEdit }: { appId: string; id: string; onEdit?: () => void }) {
  const pal = usePalette();
  const slo = useSlo(appId, id);
  const remove = useDeleteSlo(appId);
  const points = slo.data?.series ?? [];

  return (
    <div className={css.sloDetailText}>
      {slo.isLoading ? (
        <Skeleton height={160} />
      ) : slo.error ? (
        <ProblemBanner error={slo.error} />
      ) : points.length === 0 ? (
        <div className={css.text2}>No requests in the window yet.</div>
      ) : (
        <>
          <div className={css.sloDetailText2}>
            Error budget left over the window (100% = untouched, below 0 = objective missed)
          </div>
          <TimeChart
            area
            min0={false}
            height={160}
            title="Error budget left"
            unit="%"
            data={{
              t: epochSeconds(points.map((p) => p.t)),
              lines: [{ name: "Budget left", color: pal.accent, values: points.map((p) => p.budgetRemainingPercent) }],
            }}
          />
          <div className={css.sloDetailText3}>Share of good requests, hour by hour (%)</div>
          <TimeChart
            min0={false}
            height={110}
            title="Share of good requests per hour"
            unit="%"
            data={{
              t: epochSeconds(points.map((p) => p.t)),
              lines: [{ name: "Good", color: pal.accent, values: points.map((p) => p.compliancePercent) }],
            }}
          />
        </>
      )}
      {onEdit && (
        <div className={css.sloDetailRow}>
          <button className={`btn ${css.addSlo}`} onClick={onEdit}>
            Edit
          </button>
          <button
            className={`btn ${css.sloDetailDelete}`}

            disabled={remove.isPending}
            onClick={() => {
              if (window.confirm("Delete this SLO?")) remove.mutate(id);
            }}
          >
            Delete
          </button>
        </div>
      )}
      {remove.error && <ProblemBanner error={remove.error} />}
    </div>
  );
}

function SloForm({ appId, slo, onDone }: { appId: string; slo: Slo | null; onDone: () => void }) {
  const save = useSaveSlo(appId);
  const [form, setForm] = useState<SloInput>(() =>
    slo
      ? {
          name: slo.name,
          kind: slo.kind,
          objectivePercent: slo.objectivePercent,
          latencyMs: slo.latencyMs,
          windowDays: slo.windowDays,
          route: slo.route,
          method: slo.method,
          environment: slo.environment,
        }
      : EMPTY,
  );
  const set = <K extends keyof SloInput>(k: K, v: SloInput[K]) => setForm((f) => ({ ...f, [k]: v }));

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    save.mutate({ id: slo?.id, body: form }, { onSuccess: onDone });
  };

  return (
    <Card className={css.sloFormBox}>
      <form onSubmit={submit} className={css.addSlo}>
        <div className={css.sloFormGrid}>
          <Field label="Name">
            <input value={form.name} maxLength={64} onChange={(e) => set("name", e.target.value)} style={input} />
          </Field>
          <Field label="Kind">
            <select value={form.kind} onChange={(e) => set("kind", e.target.value)} style={input}>
              <option value="availability">Availability (no 5xx)</option>
              <option value="latency">Latency</option>
            </select>
          </Field>
          <Field label="Objective (%)">
            <input
              type="number"
              step="0.01"
              min={1}
              max={99.999}
              value={form.objectivePercent}
              onChange={(e) => set("objectivePercent", Number(e.target.value))}
              style={input}
            />
          </Field>
          <Field label="Faster than (ms)">
            <input
              type="number"
              min={1}
              disabled={form.kind !== "latency"}
              value={form.latencyMs ?? ""}
              onChange={(e) => set("latencyMs", e.target.value ? Number(e.target.value) : null)}
              style={input}
            />
          </Field>
          <Field label="Window">
            <select value={form.windowDays} onChange={(e) => set("windowDays", Number(e.target.value))} style={input}>
              {[7, 14, 28, 30].map((d) => (
                <option key={d} value={d}>
                  {d} days
                </option>
              ))}
            </select>
          </Field>
        </div>
        <div className={css.sloFormGrid2}>
          <Field label="Only this route (optional)">
            <input
              value={form.route ?? ""}
              onChange={(e) => set("route", e.target.value || null)}
              placeholder="/orders/{id}"
              style={input}
            />
          </Field>
          <Field label="Method (optional)">
            <input
              value={form.method ?? ""}
              onChange={(e) => set("method", e.target.value || null)}
              placeholder="GET"
              style={input}
            />
          </Field>
          <Field label="Environment (optional)">
            <input
              value={form.environment ?? ""}
              onChange={(e) => set("environment", e.target.value || null)}
              placeholder="prod"
              style={input}
            />
          </Field>
        </div>
        {save.error && (
          <div className={css.sloFormBox2}>
            <ProblemBanner error={save.error} />
          </div>
        )}
        <div className={css.sloFormRow}>
          <button type="submit" className={`btn btn-primary ${css.addSlo}`} disabled={save.isPending}>
            {save.isPending ? "Saving…" : slo ? "Save" : "Add SLO"}
          </button>
          <button type="button" className={`btn ${css.addSlo}`} onClick={onDone}>
            Cancel
          </button>
        </div>
      </form>
    </Card>
  );
}

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <label className={css.fieldLabel}>
      <span className={css.fieldLabel2}>{label}</span>
      {children}
    </label>
  );
}

const input: React.CSSProperties = {
  width: "100%",
  padding: "7px 9px",
  fontSize: "var(--fs-caption)",
  boxSizing: "border-box",
};
