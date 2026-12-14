import { useParams, useNavigate } from "react-router-dom";
import { useApp, usePalette } from "../lib/appContext";
import { useApps, useExceptions, useHttpSeries, useMetrics, useOverview } from "../lib/hooks";
import { rangePreset, stepSeconds } from "../lib/time";
import { fmtNum, fmtPct, fmtMs, fmtRps, healthMeta, relTime, exceptionLevelColor, bytesToMb } from "../lib/format";
import { httpCounts, httpLatency, line } from "../lib/series";
import { StatusBars } from "../components/charts/StatusBars";
import { LegendItem } from "../components/charts/LegendItem";
import { TimeChart } from "../components/charts/TimeChart";
import { Icon } from "../components/Icon";
import { KpiTile } from "../components/KpiTile";
import { Card, CardHeader, ProblemBanner, Skeleton } from "../components/ui";
import css from "./OverviewPage.module.css";

export function OverviewPage() {
  const { appId = "" } = useParams();
  const navigate = useNavigate();
  const { range } = useApp();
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
      <div className={css.box}>
        <ProblemBanner error={overview.error} onRetry={() => overview.refetch()} />
      </div>
    );

  const o = overview.data!;
  const hm = healthMeta(o.health?.status);
  const sc = o.http.statusClasses;
  const recent = exceptions.data?.pages[0]?.items.slice(0, 4) ?? [];

  const requests = httpCounts(httpSeries.data?.points, pal.accent);
  const counts = requests.lines[0].values;
  // Requests per second in each step of the range: the throughput trend.
  const step = stepSeconds(httpSeries.data?.step);
  const rpsTrend = step ? counts.map((n) => (n == null ? null : n / step)) : undefined;
  const latency = httpLatency(httpSeries.data?.points, { p50: pal.info, p95: pal.warn, p99: pal.err });
  const noRequests = o.http.count === 0;

  return (
    <div className={css.box2}>
      <div className={css.row}>
        <div>
          <h1 className={css.title}>
            {app?.name ?? appId} <span className={css.overview}>overview</span>
          </h1>
          <p className={css.text}>
            {rangePreset(range).longLabel} · last seen {relTime(app?.lastSeenAt)}
          </p>
        </div>
        <span className={css.row2} style={{ background: hm.soft, color: hm.color }}>
          <Icon name="health" size={15} stroke={hm.color} strokeWidth={2} />
          {hm.label}
        </span>
      </div>

      {o.dropped && o.dropped.count > 0 && (
        <div role="status" className={css.row3}>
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

      <div className={css.grid}>
        <KpiTile label="Requests" value={fmtNum(o.http.count)} unit="total" spark={counts} sparkColor={pal.accent} />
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

      <div className={css.grid2}>
        <Card className={css.box3}>
          <div className={css.row4}>
            <span className={css.requests}>Requests</span>
            <span className={`mono ${css.text2}`}>per {httpSeries.data?.step ?? "—"}</span>
          </div>
          {httpSeries.isLoading ? (
            <Skeleton height={180} />
          ) : (
            <TimeChart area height={180} title={`Requests per ${httpSeries.data?.step ?? "step"}`} data={requests} />
          )}
        </Card>
        <Card className={css.box3}>
          <div className={css.row4}>
            <span className={css.requests}>Status classes</span>
            <span className={`mono ${css.text2}`}>{rangePreset(range).label}</span>
          </div>
          <StatusBars
            height={180}
            title="Requests by status class"
            bars={[
              { label: "1xx", value: sc["1xx"], color: "var(--text-3)" },
              { label: "2xx", value: sc["2xx"], color: "var(--ok-text)" },
              { label: "3xx", value: sc["3xx"], color: "var(--info-text)" },
              { label: "4xx", value: sc["4xx"], color: "var(--warn-text)" },
              { label: "5xx", value: sc["5xx"], color: "var(--err-text)" },
            ]}
          />
        </Card>
      </div>

      <div className={css.grid3}>
        <Card className={css.box3}>
          <div className={css.row4}>
            <span className={css.requests}>Latency</span>
            <div className={`mono ${css.row5}`}>
              <LegendItem color="var(--info)" label="p50" />
              <LegendItem color="var(--warn)" label="p95" />
              <LegendItem color="var(--err)" label="p99" />
              <span className={css.text3}>ms · gaps: no requests</span>
            </div>
          </div>
          {httpSeries.isLoading ? (
            <Skeleton height={180} />
          ) : (
            <TimeChart height={180} title="Latency" unit=" ms" data={latency} />
          )}
        </Card>
        <Card className={css.box3}>
          <div className={css.row4}>
            <span className={css.requests}>CPU</span>
            <span className={`mono ${css.text2}`}>% of the machine</span>
          </div>
          {metrics.isLoading ? (
            <Skeleton height={180} />
          ) : (
            <TimeChart
              area
              height={180}
              title="CPU, % of the machine"
              unit="%"
              data={line(metrics.data?.series.cpu, "CPU", pal.accent2)}
            />
          )}
        </Card>
        <Card className={css.box3}>
          <div className={css.row4}>
            <span className={css.requests}>Memory</span>
            <span className={`mono ${css.text2}`}>working set, MB</span>
          </div>
          {metrics.isLoading ? (
            <Skeleton height={180} />
          ) : (
            <TimeChart
              area
              height={180}
              title="Memory, working set"
              unit=" MB"
              data={line(metrics.data?.series.memory, "Memory", pal.info, bytesToMb)}
            />
          )}
        </Card>
      </div>

      <Card className={css.box4}>
        <CardHeader
          title="Recent exceptions"
          right={
            <button className={`btn btn-ghost ${css.viewAll}`} onClick={() => navigate(`/apps/${appId}/exceptions`)}>
              View all →
            </button>
          }
        />
        {recent.length === 0 ? (
          <div className={css.text4}>No exceptions in this range. 🎉</div>
        ) : (
          recent.map((e) => (
            <button
              key={e.groupId}
              onClick={() => navigate(`/apps/${appId}/exceptions/${encodeURIComponent(e.groupId)}`)}
              className={`row-hover ${css.button}`}
            >
              <span className={css.box5} style={{ background: exceptionLevelColor(e.type) }} />
              <span className={css.box6}>
                <span className={`mono ${css.type}`}>{e.type}</span>
                <span className={css.message}>{e.message}</span>
              </span>
              <span className={`mono ${css.text5}`}>
                {fmtNum(e.count)}×<br />
                <span className={css.lastSeen}>{relTime(e.lastSeen)}</span>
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
    <div className={css.box2}>
      <Skeleton height={28} width={280} style={{ marginBottom: 18 }} />
      <div className={css.grid}>
        {Array.from({ length: 4 }).map((_, i) => (
          <Skeleton key={i} height={96} />
        ))}
      </div>
      <div className={css.grid2}>
        <Skeleton height={212} />
        <Skeleton height={212} />
      </div>
    </div>
  );
}
