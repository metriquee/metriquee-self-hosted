import type { ReactNode } from "react";
import { Link, Navigate } from "react-router-dom";
import { usePalette } from "../lib/appContext";
import { useRole, useSystemStatus } from "../lib/hooks";
import { fmtBytes, fmtMs, fmtNum, fmtUptime, relTime, systemLevelColor as levelColor } from "../lib/format";
import type { SystemHostPoint, SystemInstance, SystemLevel, SystemStatus } from "../lib/types";
import { TimeChart } from "../components/charts/TimeChart";
import { epochSeconds, type TimeSeries } from "../lib/series";
import { DeadLettersCard } from "../components/DeadLettersCard";
import { Badge, Card, CardHeader, ProblemBanner, Skeleton, StatusDot } from "../components/ui";
import css from "./SystemStatusPage.module.css";

const LEVEL_TEXT: Record<string, string> = {
  ok: "Operational",
  warning: "Degraded",
  critical: "Down",
  unknown: "Unknown",
};

// The platform services have System logs; the dashboard (nginx) does not.
const HAS_LOGS = new Set(["ingest-api", "query-api", "worker-service"]);

// Superadmins: every Metriquee service, its dependencies, background tasks and the host server.
export function SystemStatusPage() {
  const { role, isSuperAdmin } = useRole();
  const { data, isLoading, error, refetch } = useSystemStatus(isSuperAdmin);

  if (role && !isSuperAdmin) return <Navigate to="/" replace />;

  return (
    <div className={css.box}>
      <div className={css.row}>
        <div>
          <h1 className={css.systemStatus}>System status</h1>
          <p className={css.text}>
            Metriquee's services, dependencies and host · checked {data ? relTime(data.checkedAt) : "…"} · refreshes
            every 15 s
          </p>
        </div>
        {data && <LevelBadge level={data.status} large />}
      </div>

      {error ? (
        <ProblemBanner error={error} onRetry={() => refetch()} />
      ) : isLoading || !data ? (
        <Skeleton height={420} />
      ) : (
        <StatusBody s={data} />
      )}
    </div>
  );
}

function StatusBody({ s }: { s: SystemStatus }) {
  return (
    <>
      {s.problems.length > 0 && (
        <Card className={css.statusBodyBox} style={{ borderColor: levelColor(s.status) }}>
          {s.problems.map((p) => (
            <div key={p.key} className={css.statusBodyRow}>
              <StatusDot color={levelColor(p.status)} />
              <span className={css.statusBodyComponent}>{p.component}</span>
              <span className={css.statusBodyMessage}>{p.message}</span>
            </div>
          ))}
        </Card>
      )}

      <Services s={s} />

      <div className={css.statusBodyGrid}>
        <Dependency
          title="MongoDB"
          level={s.mongo.status}
          message={s.mongo.message}
          rows={[
            ["Ping", fmtMs(s.mongo.latencyMs)],
            ["Version", s.mongo.version ?? "—"],
            ["Data", fmtBytes(s.mongo.dataBytes)],
            ["On disk", fmtBytes(s.mongo.storageBytes)],
            ["Collections", s.mongo.collections == null ? "—" : fmtNum(s.mongo.collections)],
            [
              "Connections",
              s.mongo.connections == null
                ? "—"
                : `${fmtNum(s.mongo.connections)} (${fmtNum(s.mongo.connectionsAvailable ?? 0)} free)`,
            ],
          ]}
        />
        <Dependency
          title="Elasticsearch"
          level={s.elasticsearch.status}
          message={s.elasticsearch.message}
          rows={[
            ["Cluster", s.elasticsearch.clusterStatus ?? "—"],
            ["Nodes", s.elasticsearch.nodes == null ? "—" : String(s.elasticsearch.nodes)],
            [
              "Data disk",
              s.elasticsearch.diskPercent == null
                ? "—"
                : `${s.elasticsearch.diskPercent.toFixed(0)}% of ${fmtBytes(s.elasticsearch.diskTotalBytes)}`,
            ],
            ["Indices", s.elasticsearch.indices == null ? "—" : String(s.elasticsearch.indices)],
            ["Index size", fmtBytes(s.elasticsearch.indexBytes)],
            ["Documents", s.elasticsearch.documents == null ? "—" : fmtNum(s.elasticsearch.documents)],
          ]}
        />
        <Dependency
          title="RabbitMQ"
          level={s.rabbitMq.status}
          message={s.rabbitMq.message}
          rows={s.rabbitMq.queues.map((q) => [
            q.queue,
            q.deadLetter ? `${fmtNum(q.messages)} failed` : `${fmtNum(q.messages)} waiting · ${q.consumers} consumers`,
          ])}
        />
      </div>

      <DeadLettersCard />

      <Host s={s} />

      <Jobs s={s} />
    </>
  );
}

function LevelBadge({ level, large }: { level: SystemLevel | string; large?: boolean }) {
  return (
    <span
      className={css.levelBadgeRow}
      style={{
        padding: large ? "6px 12px" : "2px 8px",
        borderRadius: "var(--r-full)",
        border: `1px solid ${levelColor(level)}`,
        color: levelColor(level),
      }}
    >
      <StatusDot color={levelColor(level)} pulse={large && level === "critical"} />
      {LEVEL_TEXT[level] ?? level}
    </span>
  );
}

function Services({ s }: { s: SystemStatus }) {
  const head = ["Service", "Status", "Version", "Uptime", "CPU", "Memory", "Latency", "Details", ""];
  return (
    <Card className={css.table}>
      <CardHeader title="Services" />
      <div className={`mono ${css.servicesGrid} ${css.cols}`}>
        {head.map((h, i) => (
          <span key={i}>{h}</span>
        ))}
      </div>
      {s.services.map((svc) =>
        (svc.instances.length > 0 ? svc.instances : [null]).map((i, n) => (
          <InstanceRow
            key={`${svc.name}-${n}`}
            service={svc.name}
            level={i?.status ?? svc.status}
            i={i}
            message={svc.message}
          />
        )),
      )}
    </Card>
  );
}

function InstanceRow({
  service,
  level,
  i,
  message,
}: {
  service: string;
  level: SystemLevel;
  i: SystemInstance | null;
  message?: string | null;
}) {
  const details =
    i?.message ??
    (i && i.failingChecks.length > 0 ? `Not ready: ${i.failingChecks.join(", ")}` : null) ??
    (i?.lastProcessedAt ? `last batch ${relTime(i.lastProcessedAt)}` : null) ??
    message ??
    "";
  return (
    <div className={`${css.instanceRowGrid} ${css.cols}`}>
      <span className={css.instanceRowStack}>
        <span className={css.statusBodyComponent}>{service}</span>
        {i && <span className={`mono ${css.instanceRowInstance}`}>{i.instance}</span>}
      </span>
      <span>
        <LevelBadge level={level} />
      </span>
      <span className="mono">{i?.version ?? "—"}</span>
      <span className="mono">{fmtUptime(i?.uptimeSeconds)}</span>
      <span className="mono">{i?.cpuPercent == null ? "—" : `${i.cpuPercent.toFixed(1)}%`}</span>
      <span className="mono">{fmtBytes(i?.memoryBytes)}</span>
      <span className="mono">{fmtMs(i?.latencyMs)}</span>
      <span className={css.instanceRowDetails}>{details}</span>
      <span className={css.instanceRowBox}>
        {HAS_LOGS.has(service) && (
          <Link to={`/system/logs?service=${service}`} style={{ color: "var(--accent)" }}>
            Logs
          </Link>
        )}
      </span>
    </div>
  );
}

function Dependency({
  title,
  level,
  message,
  rows,
}: {
  title: string;
  level: SystemLevel;
  message?: string | null;
  rows: [string, ReactNode][];
}) {
  return (
    <Card className={css.dependencyBox}>
      <CardHeader title={title} right={<LevelBadge level={level} />} />
      <div className={css.dependencyBox2}>
        {message && (
          <p className={css.dependencyMessage} style={{ color: levelColor(level) }}>
            {message}
          </p>
        )}
        <dl className={css.dependencyGrid}>
          {rows.map(([k, v]) => (
            <Row key={k} k={k} v={v} />
          ))}
        </dl>
      </div>
    </Card>
  );
}

function Row({ k, v }: { k: string; v: ReactNode }) {
  return (
    <>
      <dt className={css.rowK}>{k}</dt>
      <dd className={`mono ${css.rowV}`}>{v}</dd>
    </>
  );
}

function diskColor(percent: number): string {
  if (percent >= 90) return "var(--err)";
  if (percent >= 80) return "var(--warn)";
  return "var(--ok)";
}

function series(
  history: SystemHostPoint[],
  name: string,
  color: string,
  pick: (p: SystemHostPoint) => number,
): TimeSeries {
  return { t: epochSeconds(history.map((p) => p.t)), lines: [{ name, color, values: history.map(pick) }] };
}

function Host({ s }: { s: SystemStatus }) {
  const pal = usePalette();
  const h = s.host;
  const now = h.now;
  const kpis = now
    ? [
        { label: "CPU", value: `${now.cpuPercent.toFixed(1)}%`, hint: `${now.cpuCount} cores` },
        {
          label: "Memory",
          value: `${((now.memoryUsedBytes / Math.max(1, now.memoryTotalBytes)) * 100).toFixed(0)}%`,
          hint: `${fmtBytes(now.memoryUsedBytes)} of ${fmtBytes(now.memoryTotalBytes)}`,
        },
        {
          label: "Disk",
          value: `${now.diskPercent.toFixed(0)}%`,
          hint: `${fmtBytes(now.diskUsedBytes)} of ${fmtBytes(now.diskTotalBytes)}`,
          color: diskColor(now.diskPercent),
        },
        {
          label: "Load",
          value: now.load1.toFixed(2),
          hint: `${now.load5.toFixed(2)} · ${now.load15.toFixed(2)} (5, 15 min)`,
        },
        { label: "Uptime", value: fmtUptime(now.uptimeSeconds), hint: `read ${relTime(now.sampledAt)}` },
      ]
    : [];

  return (
    <Card className={css.servicesBox}>
      <CardHeader title="Host server" right={<LevelBadge level={h.status} />} />
      <div className={css.hostBox}>
        {h.message && (
          <p className={css.hostMessage} style={{ color: levelColor(h.status) }}>
            {h.message}
          </p>
        )}
        {now && (
          <>
            <div className={css.hostGrid}>
              {kpis.map((k) => (
                <div key={k.label}>
                  <div className={css.hostLabel}>{k.label}</div>
                  <div className={`mono ${css.hostValue}`} style={{ color: k.color }}>
                    {k.value}
                  </div>
                  <div className={css.hostHint}>{k.hint}</div>
                </div>
              ))}
            </div>
            <div className={css.hostGrid2}>
              {[
                { title: "CPU %", data: series(h.history, "CPU", pal.accent, (p) => p.cpu), unit: "%" },
                { title: "Memory %", data: series(h.history, "Memory", pal.info, (p) => p.memory), unit: "%" },
                { title: "Disk %", data: series(h.history, "Disk", pal.warn, (p) => p.disk), unit: "%" },
                { title: "Load (1 min)", data: series(h.history, "Load", pal.ok, (p) => p.load1), unit: "" },
              ].map((c) => (
                <div key={c.title}>
                  <div className={css.hostText}>{c.title} · 24 h</div>
                  <TimeChart area height={110} title={`${c.title}, last 24 hours`} unit={c.unit} data={c.data} />
                </div>
              ))}
            </div>
          </>
        )}
      </div>
    </Card>
  );
}

function Jobs({ s }: { s: SystemStatus }) {
  const rows: [string, ReactNode, ReactNode][] = [
    ...s.jobs.scheduled.map((t): [string, ReactNode, ReactNode] => [
      t.name,
      t.finishedAt ? relTime(t.finishedAt) : t.startedAt ? `running since ${relTime(t.startedAt)}` : "never",
      t.succeeded == null ? "—" : t.succeeded ? <Badge>ok</Badge> : <span className={css.jobsFailed}>failed</span>,
    ]),
    ...s.jobs.jobs.map((j): [string, ReactNode, ReactNode] => [
      j.type,
      j.lastFinishedAt ? relTime(j.lastFinishedAt) : "never",
      j.lastStatus === "failed" ? (
        <span className={css.jobsFailed} title={j.lastError ?? undefined}>
          failed
        </span>
      ) : (
        (j.lastStatus ?? "—")
      ),
    ]),
  ];
  return (
    <Card className={css.dependencyBox}>
      <CardHeader
        title="Background tasks"
        right={
          <span className={css.hostHint}>
            {s.jobs.active} job{s.jobs.active === 1 ? "" : "s"} queued or running
          </span>
        }
      />
      {rows.length === 0 ? (
        <p className={css.jobsText}>No background task has run yet.</p>
      ) : (
        rows.map(([name, when, result]) => (
          <div key={name} className={css.jobsGrid}>
            <span className="mono">{name}</span>
            <span className={css.jobsText2}>last run {when}</span>
            <span className={css.instanceRowBox}>{result}</span>
          </div>
        ))
      )}
    </Card>
  );
}
