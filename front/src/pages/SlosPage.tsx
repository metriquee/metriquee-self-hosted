import { useState } from "react";
import { useParams } from "react-router-dom";
import { usePalette } from "../lib/appContext";
import { useDeleteSlo, useRole, useSaveSlo, useSlo, useSlos } from "../lib/hooks";
import { fmtNum, plural } from "../lib/format";
import type { Slo, SloInput } from "../lib/types";
import { TimeChart } from "../components/charts/TimeChart";
import { epochSeconds } from "../lib/series";
import { Card, EmptyState, ProblemBanner, Skeleton } from "../components/ui";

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
    <div style={{ padding: "18px 22px 40px", maxWidth: 1100 }}>
      <div style={{ display: "flex", alignItems: "flex-start", justifyContent: "space-between", marginBottom: 14 }}>
        <div>
          <h1 style={{ margin: 0, fontSize: "var(--fs-subtitle)", fontWeight: "var(--fw-bold)" }}>SLOs</h1>
          <p style={{ margin: "4px 0 0", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
            Objectives over this app's own requests (sampled ones count by their weight). Alert on a fast burn with the
            "SLO fast burn" rule.
          </p>
        </div>
        {canEdit && editing === null && (
          <button
            className="btn btn-primary"
            style={{ fontSize: "var(--fs-caption)" }}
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
        <Card style={{ overflow: "hidden" }}>
          {slos.data!.map((s) => (
            <div key={s.id} style={{ borderBottom: "1px solid var(--border)" }}>
              <button
                onClick={() => setOpen((o) => (o === s.id ? null : s.id))}
                aria-expanded={open === s.id}
                className="row-hover"
                style={{
                  display: "grid",
                  gridTemplateColumns: "1fr 110px 130px 110px 110px",
                  gap: 10,
                  alignItems: "center",
                  width: "100%",
                  padding: "10px 14px",
                  border: "none",
                  background: open === s.id ? "var(--surface-2)" : "none",
                  color: "var(--text)",
                  cursor: "pointer",
                  textAlign: "left",
                  font: "inherit",
                  fontSize: "var(--fs-caption)",
                }}
              >
                <span style={{ minWidth: 0 }}>
                  <div style={{ fontWeight: "var(--fw-bold)" }}>{s.name}</div>
                  <div style={{ color: "var(--text-3)" }}>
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
      <div style={{ color: "var(--text-3)" }}>{label}</div>
      <span style={{ color: color ?? "var(--text)", fontWeight: "var(--fw-bold)" }}>{value}</span>
    </span>
  );
}

function SloDetail({ appId, id, onEdit }: { appId: string; id: string; onEdit?: () => void }) {
  const pal = usePalette();
  const slo = useSlo(appId, id);
  const remove = useDeleteSlo(appId);
  const points = slo.data?.series ?? [];

  return (
    <div style={{ padding: "12px 14px 16px", background: "var(--surface-2)", fontSize: "var(--fs-caption)" }}>
      {slo.isLoading ? (
        <Skeleton height={160} />
      ) : slo.error ? (
        <ProblemBanner error={slo.error} />
      ) : points.length === 0 ? (
        <div style={{ color: "var(--text-3)" }}>No requests in the window yet.</div>
      ) : (
        <>
          <div style={{ color: "var(--text-3)", marginBottom: 4 }}>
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
          <div style={{ color: "var(--text-3)", margin: "10px 0 4px" }}>Good requests per hour</div>
          <TimeChart
            min0={false}
            height={110}
            title="Good requests per hour"
            unit="%"
            data={{
              t: epochSeconds(points.map((p) => p.t)),
              lines: [{ name: "Good", color: pal.accent, values: points.map((p) => p.compliancePercent) }],
            }}
          />
        </>
      )}
      {onEdit && (
        <div style={{ display: "flex", gap: 8, marginTop: 12 }}>
          <button className="btn" style={{ fontSize: "var(--fs-caption)" }} onClick={onEdit}>
            Edit
          </button>
          <button
            className="btn"
            style={{ fontSize: "var(--fs-caption)", color: "var(--err-text)" }}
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
    <Card style={{ padding: 16, marginBottom: 14 }}>
      <form onSubmit={submit} style={{ fontSize: "var(--fs-caption)" }}>
        <div style={{ display: "grid", gridTemplateColumns: "2fr 1fr 1fr 1fr 1fr", gap: 10, marginBottom: 10 }}>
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
        <div style={{ display: "grid", gridTemplateColumns: "2fr 1fr 1fr", gap: 10, marginBottom: 12 }}>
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
          <div style={{ marginBottom: 10 }}>
            <ProblemBanner error={save.error} />
          </div>
        )}
        <div style={{ display: "flex", gap: 8 }}>
          <button
            type="submit"
            className="btn btn-primary"
            disabled={save.isPending}
            style={{ fontSize: "var(--fs-caption)" }}
          >
            {save.isPending ? "Saving…" : slo ? "Save" : "Add SLO"}
          </button>
          <button type="button" className="btn" onClick={onDone} style={{ fontSize: "var(--fs-caption)" }}>
            Cancel
          </button>
        </div>
      </form>
    </Card>
  );
}

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <label style={{ display: "block" }}>
      <span style={{ display: "block", color: "var(--text-3)", marginBottom: 4 }}>{label}</span>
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
