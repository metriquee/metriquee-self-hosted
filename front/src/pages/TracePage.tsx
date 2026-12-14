import { useState } from "react";
import { useLocation, useNavigate, useParams } from "react-router-dom";
import { useTrace } from "../lib/hooks";
import { durColor, exceptionLevelColor, fmtClock, fmtMs, methodColor, statusColor } from "../lib/format";
import { RequestDrawer } from "../components/RequestDrawer";
import { TraceWaterfall } from "../components/TraceWaterfall";
import { Icon } from "../components/Icon";
import { Card, CardHeader, EmptyState, ProblemBanner, Skeleton } from "../components/ui";
import css from "./TracePage.module.css";

export function TracePage() {
  const { appId = "", traceId = "" } = useParams();
  const navigate = useNavigate();
  // Back to where the trace was opened from (a request, an exception, a log line, search); a trace
  // opened directly by its link has no such page in the dashboard, so it goes to Requests.
  const cameFromDashboard = useLocation().key !== "default";
  const back = () => (cameFromDashboard ? navigate(-1) : navigate(`/apps/${appId}/requests`));
  const decoded = decodeURIComponent(traceId);
  const { data, isLoading, error, refetch } = useTrace(appId, decoded);
  const [openId, setOpenId] = useState<string | null>(null);

  return (
    <div className={css.box}>
      <button onClick={back} className={`btn-ghost ${css.button}`}>
        <Icon name="chevronLeft" size={14} strokeWidth={2} /> {cameFromDashboard ? "Back" : "Requests"}
      </button>

      <div className={css.box2}>
        <h1 className={css.trace}>Trace</h1>
        <p className={`mono ${css.decoded}`}>{decoded}</p>
      </div>

      {isLoading ? (
        <Skeleton height={140} />
      ) : error ? (
        <ProblemBanner error={error} onRetry={() => refetch()} />
      ) : !data || (data.httpEvents.length === 0 && data.exceptions.length === 0 && data.spans.length === 0) ? (
        <Card>
          <EmptyState
            title="No events for this trace"
            hint="The traceId did not match any request, exception or span of this app."
          />
        </Card>
      ) : (
        <>
          {data.spans.length > 0 && <TraceWaterfall spans={data.spans} />}
          <Card className={css.box3}>
            <CardHeader title={`HTTP events · ${data.httpEvents.length}`} />
            {data.httpEvents.length === 0 ? (
              <div className={css.text}>No HTTP events on this trace.</div>
            ) : (
              data.httpEvents.map((h) => (
                <button key={h.id} onClick={() => setOpenId(h.id)} className={`row-hover ${css.button2}`}>
                  <span className={`mono ${css.method}`} style={{ color: methodColor(h.method) }}>
                    {h.method}
                  </span>
                  <span className={`mono ${css.path}`}>{h.path}</span>
                  <span className={`mono ${css.durationMs}`} style={{ color: durColor(h.durationMs) }}>
                    {fmtMs(h.durationMs)}
                  </span>
                  <span className={`mono ${css.statusCode}`} style={{ color: statusColor(h.statusCode) }}>
                    {h.statusCode}
                  </span>
                  <span className={`mono ${css.timestamp}`}>{fmtClock(h.timestamp)}</span>
                </button>
              ))
            )}
          </Card>

          {data.exceptions.length > 0 && (
            <Card className={css.box4}>
              <CardHeader title={`Exceptions · ${data.exceptions.length}`} />
              {data.exceptions.map((e) => (
                <div key={e.id} className={css.box5}>
                  <div className={css.row}>
                    <span className={css.box6} style={{ background: exceptionLevelColor(e.type) }} />
                    <span className={`mono ${css.type}`}>{e.type}</span>
                    <span className={css.box7} />
                    <span className={`mono ${css.timestamp2}`}>{fmtClock(e.timestamp)}</span>
                  </div>
                  <div className={`mono ${css.message}`}>{e.message}</div>
                </div>
              ))}
            </Card>
          )}
        </>
      )}

      {openId && <RequestDrawer appId={appId} eventId={openId} onClose={() => setOpenId(null)} />}
    </div>
  );
}
