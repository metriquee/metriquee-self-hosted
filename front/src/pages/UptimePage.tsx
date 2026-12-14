import { useState } from "react";
import { useParams } from "react-router-dom";
import { usePalette } from "../lib/appContext";
import { useDeleteUptimeCheck, useRole, useSaveUptimeCheck, useUptimeChecks, useUptimeHistory } from "../lib/hooks";
import { daysUntil, fmtDateTime, fmtMs, plural, relTime } from "../lib/format";
import type { UptimeCheck, UptimeCheckInput } from "../lib/types";
import { TimeChart } from "../components/charts/TimeChart";
import { epochSeconds } from "../lib/series";
import { Badge, Card, EmptyState, ProblemBanner, Skeleton } from "../components/ui";

const EMPTY: UptimeCheckInput = {
  name: "",
  url: "https://",
  method: "GET",
  intervalSeconds: 60,
  timeoutSeconds: 10,
  expectedStatusMin: 200,
  expectedStatusMax: 399,
  keyword: null,
  maxLatencyMs: null,
  enabled: true,
};

function statusColor(status: string) {
  if (status === "up") return { color: "var(--ok-text)", soft: "var(--ok-soft)" };
  if (status === "down") return { color: "var(--err-text)", soft: "var(--err-soft)" };
  return { color: "var(--text-2)", soft: "var(--surface-2)" };
}

function pct(v: number | null) {
  return v == null ? "—" : `${v.toFixed(v >= 99.995 || v === 0 ? 0 : 2)}%`;
}

// An app's uptime checks: URLs Metriquee's server requests every 1–5 minutes.
export function UptimePage() {
  const { appId = "" } = useParams();
  const { canEdit } = useRole();
  const checks = useUptimeChecks(appId);
  const [editing, setEditing] = useState<UptimeCheck | "new" | null>(null);
  const [open, setOpen] = useState<string | null>(null);

  return (
    <div style={{ padding: "18px 22px 40px", maxWidth: 1100 }}>
      <div style={{ display: "flex", alignItems: "flex-start", justifyContent: "space-between", marginBottom: 14 }}>
        <div>
          <h1 style={{ margin: 0, fontSize: "var(--fs-subtitle)", fontWeight: "var(--fw-bold)" }}>Uptime</h1>
          <p style={{ margin: "4px 0 0", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
            URLs requested from the Metriquee server every 1–5 minutes. Runs and outages are kept as long as this app
            keeps health data; alert on them with the "Uptime check down" and "TLS certificate expiring" rules.
          </p>
        </div>
        {canEdit && editing === null && (
          <button
            className="btn btn-primary"
            style={{ fontSize: "var(--fs-caption)" }}
            onClick={() => setEditing("new")}
          >
            Add check
          </button>
        )}
      </div>

      {editing !== null && (
        <CheckForm appId={appId} check={editing === "new" ? null : editing} onDone={() => setEditing(null)} />
      )}

      {checks.isLoading ? (
        <Skeleton height={120} />
      ) : checks.error ? (
        <ProblemBanner error={checks.error} onRetry={() => checks.refetch()} />
      ) : checks.data!.length === 0 ? (
        <Card>
          <EmptyState title="No uptime checks yet" hint="Add a URL, such as your health endpoint or home page." />
        </Card>
      ) : (
        <Card style={{ overflow: "hidden" }}>
          {checks.data!.map((c) => (
            <CheckRow
              key={c.id}
              appId={appId}
              check={c}
              open={open === c.id}
              onToggle={() => setOpen((o) => (o === c.id ? null : c.id))}
              onEdit={canEdit ? () => setEditing(c) : undefined}
            />
          ))}
        </Card>
      )}
    </div>
  );
}

function CheckRow({
  appId,
  check: c,
  open,
  onToggle,
  onEdit,
}: {
  appId: string;
  check: UptimeCheck;
  open: boolean;
  onToggle: () => void;
  onEdit?: () => void;
}) {
  const sc = statusColor(c.enabled ? c.status : "paused");
  const certDays = daysUntil(c.certExpiresAt);
  return (
    <div style={{ borderBottom: "1px solid var(--border)" }}>
      <button
        onClick={onToggle}
        aria-expanded={open}
        className="row-hover"
        style={{
          display: "grid",
          gridTemplateColumns: "90px 1fr 90px 90px 90px 120px",
          gap: 10,
          alignItems: "center",
          width: "100%",
          padding: "10px 14px",
          border: "none",
          background: open ? "var(--surface-2)" : "none",
          color: "var(--text)",
          cursor: "pointer",
          textAlign: "left",
          font: "inherit",
          fontSize: "var(--fs-caption)",
        }}
      >
        <span>
          <Badge color={sc.color} soft={sc.soft}>
            {c.enabled ? c.status : "paused"}
          </Badge>
        </span>
        <span style={{ minWidth: 0 }}>
          <div style={{ fontWeight: "var(--fw-bold)" }}>{c.name}</div>
          <div className="mono" style={{ color: "var(--text-3)", overflow: "hidden", textOverflow: "ellipsis" }}>
            {c.method} {c.url}
          </div>
        </span>
        <span title="Last 24 hours">
          <div style={{ color: "var(--text-3)" }}>24h</div>
          {pct(c.uptime24h)}
        </span>
        <span title="Last 7 days">
          <div style={{ color: "var(--text-3)" }}>7d</div>
          {pct(c.uptime7d)}
        </span>
        <span title="Last 30 days (as far as retention allows)">
          <div style={{ color: "var(--text-3)" }}>30d</div>
          {pct(c.uptime30d)}
        </span>
        <span style={{ color: "var(--text-2)" }}>
          {c.lastLatencyMs != null ? fmtMs(c.lastLatencyMs) : "—"}
          <div style={{ color: certDays != null && certDays < 14 ? "var(--warn-text)" : "var(--text-3)" }}>
            {certDays != null
              ? `TLS ${plural(certDays, "day")}`
              : c.lastCheckedAt
                ? relTime(c.lastCheckedAt)
                : "not run yet"}
          </div>
        </span>
      </button>
      {open && <CheckDetail appId={appId} check={c} onEdit={onEdit} />}
    </div>
  );
}

function CheckDetail({ appId, check: c, onEdit }: { appId: string; check: UptimeCheck; onEdit?: () => void }) {
  const pal = usePalette();
  const [hours, setHours] = useState(24);
  const history = useUptimeHistory(appId, c.id, hours);
  const remove = useDeleteUptimeCheck(appId);
  const runs = [...(history.data?.runs ?? [])].reverse();

  return (
    <div style={{ padding: "12px 14px 16px", background: "var(--surface-2)", fontSize: "var(--fs-caption)" }}>
      <div style={{ display: "flex", gap: 14, flexWrap: "wrap", color: "var(--text-2)", marginBottom: 10 }}>
        <span>Every {c.intervalSeconds / 60} min</span>
        <span>
          Expects {c.expectedStatusMin}–{c.expectedStatusMax}
        </span>
        {c.keyword && <span>Keyword "{c.keyword}"</span>}
        {c.maxLatencyMs && <span>Under {c.maxLatencyMs} ms</span>}
        {c.statusSince && (
          <span>
            {c.status} since {fmtDateTime(c.statusSince)}
          </span>
        )}
        {c.lastError && <span style={{ color: "var(--err-text)" }}>Last error: {c.lastError}</span>}
        {c.certExpiresAt && <span>Certificate expires {fmtDateTime(c.certExpiresAt)}</span>}
      </div>
      <div style={{ display: "flex", gap: 6, marginBottom: 8 }}>
        {[24, 168, 720].map((h) => (
          <button
            key={h}
            className="btn"
            aria-pressed={hours === h}
            style={{ padding: "4px 9px", fontSize: "var(--fs-caption)", fontWeight: hours === h ? 700 : 400 }}
            onClick={() => setHours(h)}
          >
            {h === 24 ? "24h" : h === 168 ? "7d" : "30d"}
          </button>
        ))}
      </div>
      {history.isLoading ? (
        <Skeleton height={140} />
      ) : history.error ? (
        <ProblemBanner error={history.error} />
      ) : runs.length === 0 ? (
        <div style={{ color: "var(--text-3)", padding: "10px 0" }}>No runs yet.</div>
      ) : (
        <>
          <div style={{ color: "var(--text-3)", marginBottom: 4 }}>Response time (failed runs are gaps)</div>
          <TimeChart
            area
            height={140}
            title="Response time"
            unit=" ms"
            data={{
              t: epochSeconds(runs.map((r) => r.at)),
              lines: [{ name: "Response", color: pal.accent, values: runs.map((r) => (r.up ? r.latencyMs : null)) }],
            }}
          />
        </>
      )}

      <div style={{ fontWeight: "var(--fw-bold)", margin: "12px 0 6px" }}>Outages</div>
      {(history.data?.outages ?? []).length === 0 ? (
        <div style={{ color: "var(--text-3)" }}>None recorded.</div>
      ) : (
        history.data!.outages.map((o) => (
          <div key={o.startedAt} style={{ display: "flex", gap: 12, padding: "4px 0" }}>
            <span className="mono">{fmtDateTime(o.startedAt)}</span>
            <span style={{ color: o.endedAt ? "var(--text-2)" : "var(--err-text)" }}>
              {o.endedAt ? `lasted ${duration(o.startedAt, o.endedAt)}` : "ongoing"}
            </span>
            <span style={{ color: "var(--text-3)" }}>{o.reason}</span>
          </div>
        ))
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
              if (window.confirm(`Delete "${c.name}" with its runs and outages?`)) remove.mutate(c.id);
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

function duration(from: string, to: string) {
  const s = Math.max(0, (Date.parse(to) - Date.parse(from)) / 1000);
  if (s < 90) return `${Math.round(s)} s`;
  if (s < 5400) return `${Math.round(s / 60)} min`;
  return `${(s / 3600).toFixed(1)} h`;
}

function CheckForm({ appId, check, onDone }: { appId: string; check: UptimeCheck | null; onDone: () => void }) {
  const save = useSaveUptimeCheck(appId);
  const [form, setForm] = useState<UptimeCheckInput>(() =>
    check
      ? {
          name: check.name,
          url: check.url,
          method: check.method,
          intervalSeconds: check.intervalSeconds,
          timeoutSeconds: check.timeoutSeconds,
          expectedStatusMin: check.expectedStatusMin,
          expectedStatusMax: check.expectedStatusMax,
          keyword: check.keyword,
          maxLatencyMs: check.maxLatencyMs,
          enabled: check.enabled,
        }
      : EMPTY,
  );
  const set = <K extends keyof UptimeCheckInput>(k: K, v: UptimeCheckInput[K]) => setForm((f) => ({ ...f, [k]: v }));

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    save.mutate({ id: check?.id, body: form }, { onSuccess: onDone });
  };

  return (
    <Card style={{ padding: 16, marginBottom: 14 }}>
      <form onSubmit={submit} style={{ fontSize: "var(--fs-caption)" }}>
        <div style={{ display: "grid", gridTemplateColumns: "1fr 2fr 90px", gap: 10, marginBottom: 10 }}>
          <Field label="Name">
            <input value={form.name} maxLength={64} onChange={(e) => set("name", e.target.value)} style={input} />
          </Field>
          <Field label="URL">
            <input value={form.url} onChange={(e) => set("url", e.target.value)} style={input} />
          </Field>
          <Field label="Method">
            <select value={form.method} onChange={(e) => set("method", e.target.value)} style={input}>
              <option>GET</option>
              <option>HEAD</option>
            </select>
          </Field>
        </div>
        <div style={{ display: "grid", gridTemplateColumns: "repeat(5, 1fr)", gap: 10, marginBottom: 10 }}>
          <Field label="Every">
            <select
              value={form.intervalSeconds}
              onChange={(e) => set("intervalSeconds", Number(e.target.value))}
              style={input}
            >
              {[1, 2, 3, 4, 5].map((m) => (
                <option key={m} value={m * 60}>
                  {m} min
                </option>
              ))}
            </select>
          </Field>
          <Field label="Timeout (s)">
            <input
              type="number"
              min={1}
              max={30}
              value={form.timeoutSeconds}
              onChange={(e) => set("timeoutSeconds", Number(e.target.value))}
              style={input}
            />
          </Field>
          <Field label="Status from–to">
            <div style={{ display: "flex", gap: 4 }}>
              <input
                type="number"
                value={form.expectedStatusMin}
                onChange={(e) => set("expectedStatusMin", Number(e.target.value))}
                style={input}
                aria-label="Lowest expected status"
              />
              <input
                type="number"
                value={form.expectedStatusMax}
                onChange={(e) => set("expectedStatusMax", Number(e.target.value))}
                style={input}
                aria-label="Highest expected status"
              />
            </div>
          </Field>
          <Field label="Keyword in body">
            <input
              value={form.keyword ?? ""}
              maxLength={200}
              onChange={(e) => set("keyword", e.target.value || null)}
              placeholder="optional"
              style={input}
            />
          </Field>
          <Field label="Slower than (ms) fails">
            <input
              type="number"
              min={1}
              value={form.maxLatencyMs ?? ""}
              onChange={(e) => set("maxLatencyMs", e.target.value ? Number(e.target.value) : null)}
              placeholder="optional"
              style={input}
            />
          </Field>
        </div>
        <label style={{ display: "flex", alignItems: "center", gap: 8, marginBottom: 12 }}>
          <input type="checkbox" checked={form.enabled} onChange={(e) => set("enabled", e.target.checked)} />
          Enabled
        </label>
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
            {save.isPending ? "Saving…" : check ? "Save" : "Add check"}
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
