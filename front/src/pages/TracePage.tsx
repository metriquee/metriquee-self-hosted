import { useState } from "react";
import { useLocation, useNavigate, useParams } from "react-router-dom";
import { useTrace } from "../lib/hooks";
import { durColor, exceptionLevelColor, fmtClock, fmtMs, methodColor, statusColor } from "../lib/format";
import { RequestDrawer } from "../components/RequestDrawer";
import { TraceWaterfall } from "../components/TraceWaterfall";
import { Icon } from "../components/Icon";
import { Card, CardHeader, EmptyState, ProblemBanner, Skeleton } from "../components/ui";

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
    <div style={{ padding: "18px 22px 40px", maxWidth: 1180 }}>
      <button
        onClick={back}
        className="btn-ghost"
        style={{
          display: "inline-flex",
          alignItems: "center",
          gap: 6,
          fontSize: "var(--fs-caption)",
          color: "var(--text-2)",
          marginBottom: 14,
        }}
      >
        <Icon name="chevronLeft" size={14} strokeWidth={2} /> {cameFromDashboard ? "Back" : "Requests"}
      </button>

      <div style={{ marginBottom: 16 }}>
        <h1 style={{ margin: 0, fontSize: "var(--fs-subtitle)", fontWeight: "var(--fw-bold)" }}>Trace</h1>
        <p className="mono" style={{ margin: "5px 0 0", fontSize: "var(--fs-caption)", color: "var(--accent-2)" }}>
          {decoded}
        </p>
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
          <Card style={{ overflow: "hidden", marginBottom: 14 }}>
            <CardHeader title={`HTTP events · ${data.httpEvents.length}`} />
            {data.httpEvents.length === 0 ? (
              <div style={{ padding: "16px", fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
                No HTTP events on this trace.
              </div>
            ) : (
              data.httpEvents.map((h) => (
                <button
                  key={h.id}
                  onClick={() => setOpenId(h.id)}
                  className="row-hover"
                  style={{
                    display: "flex",
                    alignItems: "center",
                    gap: 12,
                    width: "100%",
                    padding: "10px 16px",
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
                    className="mono"
                    style={{
                      fontSize: "var(--fs-caption)",
                      fontWeight: "var(--fw-bold)",
                      color: methodColor(h.method),
                      width: 52,
                    }}
                  >
                    {h.method}
                  </span>
                  <span
                    className="mono"
                    style={{
                      flex: 1,
                      fontSize: "var(--fs-caption)",
                      whiteSpace: "nowrap",
                      overflow: "hidden",
                      textOverflow: "ellipsis",
                    }}
                  >
                    {h.path}
                  </span>
                  <span className="mono" style={{ fontSize: "var(--fs-caption)", color: durColor(h.durationMs) }}>
                    {fmtMs(h.durationMs)}
                  </span>
                  <span
                    className="mono"
                    style={{
                      fontSize: "var(--fs-caption)",
                      fontWeight: "var(--fw-bold)",
                      color: statusColor(h.statusCode),
                      width: 40,
                      textAlign: "right",
                    }}
                  >
                    {h.statusCode}
                  </span>
                  <span
                    className="mono"
                    style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)", width: 96, textAlign: "right" }}
                  >
                    {fmtClock(h.timestamp)}
                  </span>
                </button>
              ))
            )}
          </Card>

          {data.exceptions.length > 0 && (
            <Card style={{ overflow: "hidden" }}>
              <CardHeader title={`Exceptions · ${data.exceptions.length}`} />
              {data.exceptions.map((e) => (
                <div key={e.id} style={{ padding: "12px 16px", borderBottom: "1px solid var(--border)" }}>
                  <div style={{ display: "flex", alignItems: "center", gap: 10 }}>
                    <span
                      style={{
                        width: 8,
                        height: 8,
                        borderRadius: "var(--r-xs)",
                        background: exceptionLevelColor(e.type),
                        flex: "none",
                      }}
                    />
                    <span className="mono" style={{ fontSize: "var(--fs-sm)", fontWeight: "var(--fw-bold)" }}>
                      {e.type}
                    </span>
                    <span style={{ flex: 1 }} />
                    <span className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
                      {fmtClock(e.timestamp)}
                    </span>
                  </div>
                  <div
                    className="mono"
                    style={{ fontSize: "var(--fs-caption)", color: "var(--text-2)", marginTop: 4, paddingLeft: 18 }}
                  >
                    {e.message}
                  </div>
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
