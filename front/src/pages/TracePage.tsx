import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { useTrace } from "../lib/hooks";
import { durColor, exceptionLevelColor, fmtClock, fmtMs, methodColor, statusColor } from "../lib/format";
import { RequestDrawer } from "../components/RequestDrawer";
import { Icon } from "../components/Icon";
import { Card, CardHeader, EmptyState, ProblemBanner, Skeleton } from "../components/ui";

export function TracePage() {
  const { appId = "", traceId = "" } = useParams();
  const navigate = useNavigate();
  const decoded = decodeURIComponent(traceId);
  const { data, isLoading, error, refetch } = useTrace(appId, decoded);
  const [openId, setOpenId] = useState<string | null>(null);

  return (
    <div style={{ padding: "18px 22px 40px", maxWidth: 980 }}>
      <button onClick={() => navigate(`/apps/${appId}/requests`)} className="btn-ghost" style={{ display: "inline-flex", alignItems: "center", gap: 6, fontSize: 12, color: "var(--text-2)", marginBottom: 14 }}>
        <Icon name="chevronLeft" size={14} strokeWidth={2} /> Requests
      </button>

      <div style={{ marginBottom: 16 }}>
        <h1 style={{ margin: 0, fontSize: 18, fontWeight: 700 }}>Trace</h1>
        <p className="mono" style={{ margin: "5px 0 0", fontSize: 12.5, color: "var(--accent-2)" }}>{decoded}</p>
      </div>

      {isLoading ? (
        <Skeleton height={140} />
      ) : error ? (
        <ProblemBanner error={error} onRetry={() => refetch()} />
      ) : !data || (data.httpEvents.length === 0 && data.exceptions.length === 0) ? (
        <Card><EmptyState title="No events for this trace" hint="The traceId did not match any HTTP or exception events in range." /></Card>
      ) : (
        <>
          <Card style={{ overflow: "hidden", marginBottom: 14 }}>
            <CardHeader title={`HTTP events · ${data.httpEvents.length}`} />
            {data.httpEvents.length === 0 ? (
              <div style={{ padding: "16px", fontSize: 12, color: "var(--text-3)" }}>No HTTP events on this trace.</div>
            ) : (
              data.httpEvents.map((h) => (
                <button key={h.id} onClick={() => setOpenId(h.id)} className="row-hover" style={{ display: "flex", alignItems: "center", gap: 12, width: "100%", padding: "10px 16px", border: "none", borderBottom: "1px solid var(--border)", background: "none", color: "var(--text)", cursor: "pointer", textAlign: "left", font: "inherit" }}>
                  <span className="mono" style={{ fontSize: 11, fontWeight: 600, color: methodColor(h.method), width: 52 }}>{h.method}</span>
                  <span className="mono" style={{ flex: 1, fontSize: 12.5, whiteSpace: "nowrap", overflow: "hidden", textOverflow: "ellipsis" }}>{h.path}</span>
                  <span className="mono" style={{ fontSize: 12, color: durColor(h.durationMs) }}>{fmtMs(h.durationMs)}</span>
                  <span className="mono" style={{ fontSize: 11.5, fontWeight: 600, color: statusColor(h.statusCode), width: 40, textAlign: "right" }}>{h.statusCode}</span>
                  <span className="mono" style={{ fontSize: 11, color: "var(--text-3)", width: 96, textAlign: "right" }}>{fmtClock(h.timestamp)}</span>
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
                    <span style={{ width: 8, height: 8, borderRadius: 2, background: exceptionLevelColor(e.type), flex: "none" }} />
                    <span className="mono" style={{ fontSize: 13, fontWeight: 600 }}>{e.type}</span>
                    <span style={{ flex: 1 }} />
                    <span className="mono" style={{ fontSize: 11, color: "var(--text-3)" }}>{fmtClock(e.timestamp)}</span>
                  </div>
                  <div className="mono" style={{ fontSize: 12, color: "var(--text-2)", marginTop: 4, paddingLeft: 18 }}>{e.message}</div>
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
