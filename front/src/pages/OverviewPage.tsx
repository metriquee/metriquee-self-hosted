import { useParams, useNavigate } from "react-router-dom";
import { useApp, usePalette } from "../lib/appContext";
import { useApps, useExceptions, useMetrics, useOverview } from "../lib/hooks";
import { rangePreset } from "../lib/time";
import { fmtNum, fmtPct, fmtMs, healthMeta, relTime, exceptionLevelColor, bytesToMb } from "../lib/format";
import { multiSeries, pointsToXY, sparkY } from "../lib/series";
import { Chart } from "../components/Chart";
import { Icon } from "../components/Icon";
import { KpiTile } from "../components/KpiTile";
import { Card, CardHeader, ProblemBanner, Skeleton } from "../components/ui";

export function OverviewPage() {
  const { appId = "" } = useParams();
  const navigate = useNavigate();
  const { theme, range } = useApp();
  const pal = usePalette();

  const overview = useOverview(appId);
  const metrics = useMetrics(appId, ["rps", "cpu", "memory"]);
  const exceptions = useExceptions(appId);
  const { data: apps } = useApps();
  const app = apps?.find((a) => a.appId === appId);

  if (overview.isLoading) return <OverviewSkeleton />;
  if (overview.error) return <div style={{ padding: 22 }}><ProblemBanner error={overview.error} onRetry={() => overview.refetch()} /></div>;

  const o = overview.data!;
  const hm = healthMeta(o.health?.status);
  const sc = o.http.statusClasses;
  const recent = exceptions.data?.pages[0]?.items.slice(0, 4) ?? [];

  const rpsData = pointsToXY(metrics.data?.series.rps);
  const cpuMem = multiSeries(metrics.data?.series.cpu, [
    { points: metrics.data?.series.cpu, name: "CPU %", color: pal.accent2 },
    { points: metrics.data?.series.memory, name: "WS MB", color: pal.info, transform: bytesToMb },
  ]);

  return (
    <div style={{ padding: "20px 22px 40px" }}>
      <div style={{ display: "flex", alignItems: "flex-end", justifyContent: "space-between", marginBottom: 18, gap: 12 }}>
        <div>
          <h1 style={{ margin: 0, fontSize: 20, fontWeight: 700 }}>
            {app?.name ?? appId} <span style={{ color: "var(--text-3)", fontWeight: 500 }}>overview</span>
          </h1>
          <p style={{ margin: "5px 0 0", fontSize: 12.5, color: "var(--text-2)" }}>
            {rangePreset(range).longLabel} · last seen {relTime(app?.lastSeenAt)}
          </p>
        </div>
        <span style={{ display: "inline-flex", alignItems: "center", gap: 7, padding: "6px 12px", borderRadius: 9, background: hm.soft, color: hm.color, fontSize: 12.5, fontWeight: 600 }}>
          <Icon name="health" size={15} stroke={hm.color} strokeWidth={2} />
          {hm.label}
        </span>
      </div>

      <div style={{ display: "grid", gridTemplateColumns: "repeat(4,1fr)", gap: 12, marginBottom: 14 }}>
        <KpiTile label="Requests" value={fmtNum(o.http.count)} unit="total" spark={sparkY(metrics.data?.series.rps)} sparkColor={pal.accent} />
        <KpiTile label="Throughput" value={o.http.rps.toFixed(2)} unit="req/s" spark={sparkY(metrics.data?.series.rps)} sparkColor={pal.info} />
        <KpiTile label="5xx error rate" value={fmtPct(o.http.errorRate5xx * 100, 2)} deltaColor={o.http.errorRate5xx > 0.01 ? "var(--err)" : "var(--ok)"} delta={`${fmtPct(o.http.errorRate4xx * 100, 2)} 4xx`} />
        <KpiTile label="Latency p95" value={fmtMs(o.http.latencyMs.p95)} delta={`p99 ${fmtMs(o.http.latencyMs.p99)}`} />
      </div>

      <div style={{ display: "grid", gridTemplateColumns: "1.6fr 1fr", gap: 12, marginBottom: 14 }}>
        <Card style={{ padding: "14px 16px 8px" }}>
          <div style={{ display: "flex", justifyContent: "space-between", marginBottom: 6 }}>
            <span style={{ fontSize: 12.5, fontWeight: 600 }}>Requests / second</span>
            <span className="mono" style={{ fontSize: 11, color: "var(--text-3)" }}>step {metrics.data?.step ?? "—"}</span>
          </div>
          {metrics.isLoading ? <Skeleton height={180} /> : <Chart kind="area" height={180} line={pal.accent} theme={theme} data={rpsData} />}
        </Card>
        <Card style={{ padding: "14px 16px 8px" }}>
          <div style={{ display: "flex", justifyContent: "space-between", marginBottom: 6 }}>
            <span style={{ fontSize: 12.5, fontWeight: 600 }}>Status classes</span>
            <span className="mono" style={{ fontSize: 11, color: "var(--text-3)" }}>{rangePreset(range).label}</span>
          </div>
          <Chart
            kind="bar"
            height={180}
            theme={theme}
            data={{
              labels: ["1xx", "2xx", "3xx", "4xx", "5xx"],
              values: [sc["1xx"], sc["2xx"], sc["3xx"], sc["4xx"], sc["5xx"]],
              colors: [pal.text3, pal.ok, pal.info, pal.warn, pal.err],
            }}
          />
        </Card>
      </div>

      <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr", gap: 12, marginBottom: 14 }}>
        <Card style={{ padding: "14px 16px 8px" }}>
          <div style={{ display: "flex", justifyContent: "space-between", marginBottom: 6 }}>
            <span style={{ fontSize: 12.5, fontWeight: 600 }}>Latency percentiles</span>
            <span className="mono" style={{ fontSize: 11, color: "var(--text-3)" }}>current · ms</span>
          </div>
          <Chart
            kind="bar"
            height={180}
            theme={theme}
            data={{
              labels: ["p50", "p95", "p99"],
              values: [o.http.latencyMs.p50, o.http.latencyMs.p95, o.http.latencyMs.p99],
              colors: [pal.info, pal.warn, pal.err],
            }}
          />
        </Card>
        <Card style={{ padding: "14px 16px 8px" }}>
          <div style={{ display: "flex", justifyContent: "space-between", marginBottom: 6 }}>
            <span style={{ fontSize: 12.5, fontWeight: 600 }}>CPU &amp; memory</span>
            <div className="mono" style={{ display: "flex", gap: 12, fontSize: 11 }}>
              <span style={{ color: "var(--accent-2)" }}>● CPU %</span>
              <span style={{ color: "var(--info)" }}>● WS MB</span>
            </div>
          </div>
          {metrics.isLoading ? <Skeleton height={180} /> : <Chart kind="multiline" height={180} theme={theme} data={cpuMem} />}
        </Card>
      </div>

      <Card style={{ overflow: "hidden" }}>
        <CardHeader
          title="Recent exceptions"
          right={
            <button className="btn btn-ghost" onClick={() => navigate(`/apps/${appId}/exceptions`)} style={{ fontSize: 12 }}>
              View all →
            </button>
          }
        />
        {recent.length === 0 ? (
          <div style={{ padding: "24px 16px", fontSize: 12.5, color: "var(--text-3)" }}>No exceptions in this range. 🎉</div>
        ) : (
          recent.map((e) => (
            <button
              key={e.groupId}
              onClick={() => navigate(`/apps/${appId}/exceptions/${encodeURIComponent(e.groupId)}`)}
              className="row-hover"
              style={{ display: "flex", alignItems: "center", gap: 12, width: "100%", padding: "11px 16px", border: "none", borderBottom: "1px solid var(--border)", background: "none", color: "var(--text)", cursor: "pointer", textAlign: "left", font: "inherit" }}
            >
              <span style={{ width: 8, height: 8, borderRadius: 2, background: exceptionLevelColor(e.type), flex: "none" }} />
              <span style={{ minWidth: 0, flex: 1 }}>
                <span className="mono" style={{ display: "block", fontSize: 12.5, fontWeight: 600 }}>{e.type}</span>
                <span style={{ display: "block", fontSize: 12, color: "var(--text-2)", whiteSpace: "nowrap", overflow: "hidden", textOverflow: "ellipsis", maxWidth: 560 }}>{e.message}</span>
              </span>
              <span className="mono" style={{ fontSize: 12, color: "var(--text-2)", textAlign: "right" }}>
                {fmtNum(e.count)}×<br />
                <span style={{ color: "var(--text-3)", fontSize: 10.5 }}>{relTime(e.lastSeen)}</span>
              </span>
            </button>
          ))
        )}
      </Card>
    </div>
  );
}

function OverviewSkeleton() {
  return (
    <div style={{ padding: "20px 22px 40px" }}>
      <Skeleton height={28} width={280} style={{ marginBottom: 18 }} />
      <div style={{ display: "grid", gridTemplateColumns: "repeat(4,1fr)", gap: 12, marginBottom: 14 }}>
        {Array.from({ length: 4 }).map((_, i) => <Skeleton key={i} height={96} />)}
      </div>
      <div style={{ display: "grid", gridTemplateColumns: "1.6fr 1fr", gap: 12, marginBottom: 14 }}>
        <Skeleton height={212} />
        <Skeleton height={212} />
      </div>
    </div>
  );
}
