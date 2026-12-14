import { useParams, useNavigate } from "react-router-dom";
import { useApp, usePalette } from "../lib/appContext";
import { useApps, useExceptions, useHttpSeries, useMetrics, useOverview } from "../lib/hooks";
import { rangePreset, stepSeconds } from "../lib/time";
import { fmtNum, fmtPct, fmtMs, fmtRps, healthMeta, relTime, exceptionLevelColor, bytesToMb } from "../lib/format";
import { httpCounts, httpLatency, pointsToXY } from "../lib/series";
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
  const metrics = useMetrics(appId, ["cpu", "memory"]);
  const httpSeries = useHttpSeries(appId);
  const exceptions = useExceptions(appId);
  const { data: apps } = useApps();
  const app = apps?.find((a) => a.appId === appId);

  if (overview.isLoading) return <OverviewSkeleton />;
  if (overview.error)
    return (
      <div style={{ padding: 22 }}>
        <ProblemBanner error={overview.error} onRetry={() => overview.refetch()} />
      </div>
    );

  const o = overview.data!;
  const hm = healthMeta(o.health?.status);
  const sc = o.http.statusClasses;
  const recent = exceptions.data?.pages[0]?.items.slice(0, 4) ?? [];

  const requests = httpCounts(httpSeries.data?.points);
  // Requests per second in each step of the range: the throughput trend.
  const step = stepSeconds(httpSeries.data?.step);
  const rpsTrend = step ? requests.y?.map((n) => (n == null ? null : n / step)) : undefined;
  const latency = httpLatency(httpSeries.data?.points, { p50: pal.info, p95: pal.warn, p99: pal.err });
  const noRequests = o.http.count === 0;

  return (
    <div style={{ padding: "20px 22px 40px" }}>
      <div
        style={{ display: "flex", alignItems: "flex-end", justifyContent: "space-between", marginBottom: 18, gap: 12 }}
      >
        <div>
          <h1 style={{ margin: 0, fontSize: "var(--fs-subtitle)", fontWeight: "var(--fw-bold)" }}>
            {app?.name ?? appId}{" "}
            <span style={{ color: "var(--text-3)", fontWeight: "var(--fw-medium)" }}>overview</span>
          </h1>
          <p style={{ margin: "5px 0 0", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
            {rangePreset(range).longLabel} · last seen {relTime(app?.lastSeenAt)}
          </p>
        </div>
        <span
          style={{
            display: "inline-flex",
            alignItems: "center",
            gap: 7,
            padding: "6px 12px",
            borderRadius: "var(--r-lg)",
            background: hm.soft,
            color: hm.color,
            fontSize: "var(--fs-caption)",
            fontWeight: "var(--fw-bold)",
          }}
        >
          <Icon name="health" size={15} stroke={hm.color} strokeWidth={2} />
          {hm.label}
        </span>
      </div>

      {o.dropped && o.dropped.count > 0 && (
        <div
          role="status"
          style={{
            display: "flex",
            alignItems: "center",
            gap: 10,
            padding: "10px 14px",
            marginBottom: 14,
            borderRadius: "var(--r-lg)",
            background: "var(--warn-soft)",
            color: "var(--warn)",
            fontSize: "var(--fs-caption)",
          }}
        >
          <Icon name="exceptions" size={15} stroke="var(--warn)" strokeWidth={2} />
          <span>
            <b>
              {fmtNum(o.dropped.count)} event{o.dropped.count === 1 ? "" : "s"} dropped
            </b>{" "}
            by the SDK in this range: its queue filled up while Metriquee was unreachable. Last report{" "}
            {relTime(o.dropped.lastAt)}.
          </span>
        </div>
      )}

      <div style={{ display: "grid", gridTemplateColumns: "repeat(4,1fr)", gap: 12, marginBottom: 14 }}>
        <KpiTile
          label="Requests"
          value={fmtNum(o.http.count)}
          unit="total"
          spark={requests.y}
          sparkColor={pal.accent}
        />
        <KpiTile
          label="Throughput"
          value={fmtRps(o.http.rpsLastMinute)}
          unit="req/s · last min"
          sub={`peak ${fmtRps(o.http.rpsPeak)} req/s`}
          spark={rpsTrend}
          sparkColor={pal.info}
        />
        <KpiTile
          label="5xx error rate"
          value={fmtPct(o.http.errorRate5xx * 100, 2)}
          deltaColor={o.http.errorRate5xx > 0.01 ? "var(--err)" : "var(--ok)"}
          delta={`${fmtPct(o.http.errorRate4xx * 100, 2)} 4xx`}
        />
        <KpiTile
          label="Latency p95"
          value={noRequests ? "no data" : fmtMs(o.http.latencyMs.p95)}
          delta={noRequests ? undefined : `p99 ${fmtMs(o.http.latencyMs.p99)}`}
        />
      </div>

      <div style={{ display: "grid", gridTemplateColumns: "1.6fr 1fr", gap: 12, marginBottom: 14 }}>
        <Card style={{ padding: "14px 16px 8px" }}>
          <div style={{ display: "flex", justifyContent: "space-between", marginBottom: 6 }}>
            <span style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)" }}>Requests</span>
            <span className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
              per {httpSeries.data?.step ?? "—"}
            </span>
          </div>
          {httpSeries.isLoading ? (
            <Skeleton height={180} />
          ) : (
            <Chart kind="area" height={180} line={pal.accent} theme={theme} data={requests} />
          )}
        </Card>
        <Card style={{ padding: "14px 16px 8px" }}>
          <div style={{ display: "flex", justifyContent: "space-between", marginBottom: 6 }}>
            <span style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)" }}>Status classes</span>
            <span className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
              {rangePreset(range).label}
            </span>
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

      <div style={{ display: "grid", gridTemplateColumns: "1.2fr 1fr 1fr", gap: 12, marginBottom: 14 }}>
        <Card style={{ padding: "14px 16px 8px" }}>
          <div style={{ display: "flex", justifyContent: "space-between", marginBottom: 6 }}>
            <span style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)" }}>Latency</span>
            <div className="mono" style={{ display: "flex", gap: 12, fontSize: "var(--fs-caption)" }}>
              <span style={{ color: "var(--info)" }}>● p50</span>
              <span style={{ color: "var(--warn)" }}>● p95</span>
              <span style={{ color: "var(--err)" }}>● p99</span>
              <span style={{ color: "var(--text-3)" }}>ms · gaps: no requests</span>
            </div>
          </div>
          {httpSeries.isLoading ? (
            <Skeleton height={180} />
          ) : (
            <Chart kind="multiline" height={180} theme={theme} unit=" ms" data={latency} />
          )}
        </Card>
        <Card style={{ padding: "14px 16px 8px" }}>
          <div style={{ display: "flex", justifyContent: "space-between", marginBottom: 6 }}>
            <span style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)" }}>CPU</span>
            <span className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
              % of the machine
            </span>
          </div>
          {metrics.isLoading ? (
            <Skeleton height={180} />
          ) : (
            <Chart
              kind="area"
              height={180}
              line={pal.accent2}
              theme={theme}
              unit="%"
              data={pointsToXY(metrics.data?.series.cpu)}
            />
          )}
        </Card>
        <Card style={{ padding: "14px 16px 8px" }}>
          <div style={{ display: "flex", justifyContent: "space-between", marginBottom: 6 }}>
            <span style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)" }}>Memory</span>
            <span className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
              working set, MB
            </span>
          </div>
          {metrics.isLoading ? (
            <Skeleton height={180} />
          ) : (
            <Chart
              kind="area"
              height={180}
              line={pal.info}
              theme={theme}
              unit=" MB"
              data={pointsToXY(metrics.data?.series.memory, bytesToMb)}
            />
          )}
        </Card>
      </div>

      <Card style={{ overflow: "hidden" }}>
        <CardHeader
          title="Recent exceptions"
          right={
            <button
              className="btn btn-ghost"
              onClick={() => navigate(`/apps/${appId}/exceptions`)}
              style={{ fontSize: "var(--fs-caption)" }}
            >
              View all →
            </button>
          }
        />
        {recent.length === 0 ? (
          <div style={{ padding: "24px 16px", fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
            No exceptions in this range. 🎉
          </div>
        ) : (
          recent.map((e) => (
            <button
              key={e.groupId}
              onClick={() => navigate(`/apps/${appId}/exceptions/${encodeURIComponent(e.groupId)}`)}
              className="row-hover"
              style={{
                display: "flex",
                alignItems: "center",
                gap: 12,
                width: "100%",
                padding: "11px 16px",
                border: "none",
                borderBottom: "1px solid var(--border)",
                background: "none",
                color: "var(--text)",
                cursor: "pointer",
                textAlign: "left",
                font: "inherit",
              }}
            >
              <span
                style={{
                  width: 8,
                  height: 8,
                  borderRadius: "var(--r-xs)",
                  background: exceptionLevelColor(e.type),
                  flex: "none",
                }}
              />
              <span style={{ minWidth: 0, flex: 1 }}>
                <span
                  className="mono"
                  style={{ display: "block", fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)" }}
                >
                  {e.type}
                </span>
                <span
                  style={{
                    display: "block",
                    fontSize: "var(--fs-caption)",
                    color: "var(--text-2)",
                    whiteSpace: "nowrap",
                    overflow: "hidden",
                    textOverflow: "ellipsis",
                    maxWidth: 560,
                  }}
                >
                  {e.message}
                </span>
              </span>
              <span
                className="mono"
                style={{ fontSize: "var(--fs-caption)", color: "var(--text-2)", textAlign: "right" }}
              >
                {fmtNum(e.count)}×<br />
                <span style={{ color: "var(--text-3)", fontSize: "var(--fs-caption)" }}>{relTime(e.lastSeen)}</span>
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
        {Array.from({ length: 4 }).map((_, i) => (
          <Skeleton key={i} height={96} />
        ))}
      </div>
      <div style={{ display: "grid", gridTemplateColumns: "1.6fr 1fr", gap: 12, marginBottom: 14 }}>
        <Skeleton height={212} />
        <Skeleton height={212} />
      </div>
    </div>
  );
}
