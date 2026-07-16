import { useParams } from "react-router-dom";
import { useHealth } from "../lib/hooks";
import { fmtMs, healthMeta, relTime, timespanToMs } from "../lib/format";
import type { HealthEntryView, HealthStatus, HealthTimelinePoint } from "../lib/types";
import { Icon } from "../components/Icon";
import { Card, EmptyState, ProblemBanner, Skeleton } from "../components/ui";

export function HealthPage() {
  const { appId = "" } = useParams();
  const { data, isLoading, error, refetch } = useHealth(appId);

  if (isLoading) return <div style={{ padding: "18px 22px", maxWidth: 1000 }}><Skeleton height={28} width={300} style={{ marginBottom: 16 }} /><Skeleton height={120} /></div>;
  if (error) return <div style={{ padding: 22 }}><ProblemBanner error={error} onRetry={() => refetch()} /></div>;

  const current = data!.current;
  const timeline = data!.timeline;
  const hm = healthMeta(current?.status);
  const entries = current ? Object.entries(current.entries) : [];
  const currentFailing = entries.filter(([, c]) => c.status !== "Healthy").map(([n, c]) => `${n} (${c.status})`);

  if (!current) {
    return (
      <div style={{ padding: "18px 22px 40px", maxWidth: 1000 }}>
        <h1 style={{ margin: "0 0 14px", fontSize: 18, fontWeight: 700 }}>Health checks</h1>
        <Card><EmptyState title="No health reports in this range" hint="The app hasn't sent health-check telemetry yet." /></Card>
      </div>
    );
  }

  return (
    <div style={{ padding: "18px 22px 40px", maxWidth: 1000 }}>
      <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", marginBottom: 16 }}>
        <div>
          <h1 style={{ margin: 0, fontSize: 18, fontWeight: 700 }}>Health checks</h1>
          <p style={{ margin: "4px 0 0", fontSize: 12, color: "var(--text-2)" }}>Custom health checks · updated {relTime(current.asOf)}</p>
        </div>
        <div style={{ display: "flex", flexDirection: "column", alignItems: "flex-end", gap: 6 }}>
          <span style={{ display: "inline-flex", alignItems: "center", gap: 8, padding: "8px 14px", borderRadius: 10, background: hm.soft, color: hm.color, fontSize: 13, fontWeight: 600 }}>
            <Icon name="health" size={16} stroke={hm.color} strokeWidth={2} />
            Overall: {hm.label}
          </span>
          {currentFailing.length > 0 && (
            <span style={{ fontSize: 11, color: "var(--text-3)", textAlign: "right", maxWidth: 360 }}>
              Caused by: <span style={{ color: hm.color, fontWeight: 600 }}>{currentFailing.join(", ")}</span>
            </span>
          )}
        </div>
      </div>

      <Card style={{ padding: "14px 16px", marginBottom: 14 }}>
        <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", marginBottom: 10 }}>
          <span style={{ fontSize: 12, fontWeight: 600 }}>Status history</span>
          <span className="mono" style={{ fontSize: 10.5, color: "var(--text-3)" }}>{timeline.length} samples</span>
        </div>
        {timeline.length === 0 ? (
          <div style={{ fontSize: 12, color: "var(--text-3)" }}>No timeline samples in range.</div>
        ) : (
          <>
            <div style={{ display: "flex", gap: 2, alignItems: "flex-end" }}>
              {timeline.map((h: HealthTimelinePoint, i) => (
                <span key={i} title={barTitle(h)} style={{ flex: 1, height: 34, borderRadius: 2, background: healthMeta(h.status).color, opacity: 0.9 }} />
              ))}
            </div>
            <div className="mono" style={{ display: "flex", justifyContent: "space-between", marginTop: 7, fontSize: 10, color: "var(--text-3)" }}>
              <span>{relTime(timeline[0]?.timestamp)}</span>
              <span>now</span>
            </div>
          </>
        )}
      </Card>

      <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", margin: "2px 2px 10px" }}>
        <span style={{ fontSize: 12, fontWeight: 600 }}>Checks</span>
        <span className="mono" style={{ fontSize: 10.5, color: "var(--text-3)" }}>{entries.length} registered</span>
      </div>

      {entries.length === 0 ? (
        <Card style={{ padding: "14px 16px" }}>
          <div style={{ fontSize: 12.5, color: "var(--text-3)" }}>
            No individual checks reported. Register one with <span className="mono" style={{ color: "var(--text-2)" }}>opts.Health.AddChecker&lt;T&gt;(name, intervalSeconds)</span> in your app.
          </div>
        </Card>
      ) : (
        <div style={{ display: "grid", gap: 10 }}>
          {entries.map(([name, c]) => (
            <CheckCard key={name} name={name} c={c} timeline={timeline} />
          ))}
        </div>
      )}
    </div>
  );
}

function CheckCard({ name, c, timeline }: { name: string; c: HealthEntryView; timeline: HealthTimelinePoint[] }) {
  const hm = healthMeta(c.status);
  const ms = timespanToMs(c.duration);
  const meta: string[] = [];
  if (c.intervalSeconds != null) meta.push(`every ${c.intervalSeconds}s`);
  if (c.lastCheckedAt) meta.push(`checked ${relTime(c.lastCheckedAt)}`);
  if (ms != null) meta.push(`took ${fmtMs(ms)}`);
  // Most recent ~60 samples, this check's status at each (grey = not reported then).
  const strip = timeline.slice(0, 60);
  return (
    <div className="card" style={{ borderLeft: `3px solid ${hm.color}`, padding: "13px 16px" }}>
      <div style={{ display: "flex", alignItems: "center", gap: 11 }}>
        <Icon name="health" size={17} stroke={hm.color} strokeWidth={2} style={{ flex: "none" }} />
        <span className="mono" style={{ fontSize: 13.5, fontWeight: 600 }}>{name}</span>
        <span style={{ flex: 1 }} />
        <span style={{ fontSize: 11.5, fontWeight: 600, color: hm.color }}>{hm.label}</span>
      </div>
      {meta.length > 0 && (
        <div className="mono" style={{ fontSize: 11, color: "var(--text-3)", marginTop: 6, paddingLeft: 28 }}>{meta.join(" · ")}</div>
      )}
      {strip.length > 0 && (
        <div style={{ display: "flex", gap: 1.5, alignItems: "flex-end", marginTop: 9, marginLeft: 28 }}>
          {strip.map((p, i) => {
            const s = p.entries?.[name];
            return (
              <span
                key={i}
                title={s ? `${s} · ${relTime(p.timestamp)}` : `not reported · ${relTime(p.timestamp)}`}
                style={{ flex: 1, height: 14, borderRadius: 1.5, background: s ? healthMeta(s).color : "var(--surface-3)", opacity: s ? 0.9 : 0.5 }}
              />
            );
          })}
        </div>
      )}
      {c.description && <div style={{ fontSize: 12.5, color: "var(--text-2)", marginTop: 7, paddingLeft: 28 }}>{c.description}</div>}
      {c.exceptionMessage && (
        <div className="mono" style={{ fontSize: 11.5, color: "var(--err)", marginTop: 7, padding: "8px 11px", marginLeft: 28, background: "var(--err-soft)", borderRadius: 7, wordBreak: "break-word" }}>{c.exceptionMessage}</div>
      )}
    </div>
  );
}

// Names of checks that were not Healthy in a timeline sample (e.g. ["test-db: Unhealthy"]).
function failingChecks(entries: Record<string, HealthStatus> | null): string[] {
  if (!entries) return [];
  return Object.entries(entries)
    .filter(([, s]) => s !== "Healthy")
    .map(([n, s]) => `${n}: ${s}`);
}

// Tooltip for an overall status-history bar: status + time, plus what failed when not Healthy.
function barTitle(h: HealthTimelinePoint): string {
  const when = new Date(h.timestamp).toLocaleString();
  if (h.status === "Healthy") return `${h.status} · ${when}`;
  const failing = failingChecks(h.entries);
  return failing.length > 0 ? `${h.status} — ${failing.join(", ")} · ${when}` : `${h.status} · ${when}`;
}
