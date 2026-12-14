import { useParams } from "react-router-dom";
import { useHealth } from "../lib/hooks";
import { fmtMs, healthMeta, relTime, timespanToMs } from "../lib/format";
import type { HealthEntryView, HealthStatus, HealthTimelinePoint } from "../lib/types";
import { Icon } from "../components/Icon";
import { Card, EmptyState, ProblemBanner, Skeleton } from "../components/ui";
import css from "./HealthPage.module.css";

export function HealthPage() {
  const { appId = "" } = useParams();
  const { data, isLoading, error, refetch } = useHealth(appId);

  if (isLoading)
    return (
      <div className={css.box}>
        <Skeleton height={28} width={300} style={{ marginBottom: 16 }} />
        <Skeleton height={120} />
      </div>
    );
  if (error)
    return (
      <div className={css.box2}>
        <ProblemBanner error={error} onRetry={() => refetch()} />
      </div>
    );

  const current = data!.current;
  const timeline = data!.timeline;
  const hm = healthMeta(current?.status);
  const entries = current ? Object.entries(current.entries) : [];
  const currentFailing = entries.filter(([, c]) => c.status !== "Healthy").map(([n, c]) => `${n} (${c.status})`);

  if (!current) {
    return (
      <div className={css.box3}>
        <h1 className={css.healthChecks}>Health checks</h1>
        <Card>
          <EmptyState title="No health reports in this range" hint="The app hasn't sent health-check telemetry yet." />
        </Card>
      </div>
    );
  }

  return (
    <div className={css.box3}>
      <div className={css.row}>
        <div>
          <h1 className={css.healthChecks2}>Health checks</h1>
          <p className={css.text}>Custom health checks · updated {relTime(current.asOf)}</p>
        </div>
        <div className={css.stack}>
          <span className={css.row2} style={{ background: hm.soft, color: hm.color }}>
            <Icon name="health" size={16} stroke={hm.color} strokeWidth={2} />
            Overall: {hm.label}
          </span>
          {currentFailing.length > 0 && (
            <span className={css.text2}>
              Caused by:{" "}
              <span className={css.text3} style={{ color: hm.color }}>
                {currentFailing.join(", ")}
              </span>
            </span>
          )}
        </div>
      </div>

      <Card className={css.box4}>
        <div className={css.row3}>
          <span className={css.statusHistory}>Status history</span>
          <span className={`mono ${css.text4}`}>{timeline.length} samples</span>
        </div>
        {timeline.length === 0 ? (
          <div className={css.text4}>No timeline samples in range.</div>
        ) : (
          <>
            {/* The API returns the timeline newest-first, so it is reversed for
                display — time has to read left-to-right, oldest to now. */}
            <div className={css.row4}>
              {[...timeline].reverse().map((h: HealthTimelinePoint, i) => (
                <span
                  key={i}
                  title={barTitle(h)}
                  className={css.box5}
                  style={{ background: healthMeta(h.status).color }}
                />
              ))}
            </div>
            <div className={`mono ${css.row5}`}>
              <span>{relTime(timeline[timeline.length - 1]?.timestamp)}</span>
              <span>now</span>
            </div>
          </>
        )}
      </Card>

      <div className={css.row6}>
        <span className={css.statusHistory}>Checks</span>
        <span className={`mono ${css.text4}`}>{entries.length} registered</span>
      </div>

      {entries.length === 0 ? (
        <Card className={css.box6}>
          <div className={css.text4}>
            No individual checks reported. Register one with{" "}
            <span className={`mono ${css.text5}`}>opts.Health.AddChecker&lt;T&gt;(name, intervalSeconds)</span> in your
            app.
          </div>
        </Card>
      ) : (
        <div className={css.grid}>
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
  // Most recent ~60 samples, this check's status at each (grey = not reported
  // then). Reversed because the API pages newest-first but the strip reads
  // left-to-right, oldest to now.
  const strip = timeline.slice(0, 60).reverse();
  return (
    <div className={`card ${css.checkCardBox}`} style={{ borderLeft: `3px solid ${hm.color}` }}>
      <div className={css.checkCardRow}>
        <Icon name="health" size={17} stroke={hm.color} strokeWidth={2} style={{ flex: "none" }} />
        <span className={`mono ${css.checkCardName}`}>{name}</span>
        <span className={css.checkCardBox2} />
        <span className={css.statusHistory} style={{ color: hm.color }}>
          {hm.label}
        </span>
      </div>
      {meta.length > 0 && <div className={`mono ${css.checkCardText}`}>{meta.join(" · ")}</div>}
      {strip.length > 0 && (
        <div className={css.checkCardRow2}>
          {strip.map((p, i) => {
            const s = p.entries?.[name];
            return (
              <span
                key={i}
                title={s ? `${s} · ${relTime(p.timestamp)}` : `not reported · ${relTime(p.timestamp)}`}
                className={css.checkCardBox3}
                style={{ background: s ? healthMeta(s).color : "var(--surface-3)", opacity: s ? 0.9 : 0.5 }}
              />
            );
          })}
        </div>
      )}
      {c.description && <div className={css.checkCardDescription}>{c.description}</div>}
      {c.exceptionMessage && <div className={`mono ${css.checkCardExceptionMessage}`}>{c.exceptionMessage}</div>}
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
