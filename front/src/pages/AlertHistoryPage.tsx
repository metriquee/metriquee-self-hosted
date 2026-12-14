import { useMemo } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { useApp } from "../lib/appContext";
import { useAlertHistory } from "../lib/hooks";
import { rangePreset } from "../lib/time";
import { fmtClock, fmtNum, relTime } from "../lib/format";
import type { AlertHistoryEntry } from "../lib/types";
import { Badge, Card, EmptyState, PageHeader, ProblemBanner, Skeleton } from "../components/ui";

const CONDITION_LABELS: Record<string, string> = {
  "new-exception-issue": "New exception",
  "exception-regression": "Regression",
  "health-degraded": "Health",
  "uptime-down": "Uptime",
  "tls-expiring": "TLS",
  "slo-burn": "SLO burn",
  platform: "Metriquee",
  "error-rate": "5xx error rate",
  "latency-p95": "Latency p95",
  "no-data": "No data",
  cpu: "CPU",
  memory: "Memory",
};

function severityColor(s: string): { color: string; soft: string } {
  if (s === "critical") return { color: "var(--err-text)", soft: "var(--err-soft)" };
  if (s === "warning") return { color: "var(--warn-text)", soft: "var(--warn-soft)" };
  return { color: "var(--info-text)", soft: "var(--info-soft)" };
}

export function AlertHistoryPage() {
  const { appId = "" } = useParams();
  const navigate = useNavigate();
  const { range } = useApp();

  const query = useAlertHistory(appId);
  const rows = useMemo(() => query.data?.pages.flatMap((p) => p.items) ?? [], [query.data]);

  return (
    <div style={{ padding: "18px 22px 40px" }}>
      <PageHeader title="Alert history" subtitle={`Fired & recovered alerts · ${rangePreset(range).longLabel}`} />

      <Card style={{ overflow: "hidden" }}>
        <div
          style={{
            display: "flex",
            alignItems: "center",
            justifyContent: "space-between",
            padding: "9px 16px",
            borderBottom: "1px solid var(--border)",
            background: "var(--surface-2)",
            fontSize: "var(--fs-caption)",
            color: "var(--text-3)",
          }}
        >
          <span>
            {fmtNum(rows.length)} alert{rows.length === 1 ? "" : "s"} loaded{query.hasNextPage ? "+" : ""}
          </span>
          {query.isFetching && !query.isFetchingNextPage && <span>Loading…</span>}
        </div>

        {query.isLoading ? (
          Array.from({ length: 6 }).map((_, i) => (
            <div key={i} style={{ padding: "12px 16px", borderBottom: "1px solid var(--border)" }}>
              <Skeleton height={28} />
            </div>
          ))
        ) : query.error ? (
          <div style={{ padding: 16 }}>
            <ProblemBanner error={query.error} onRetry={() => query.refetch()} />
          </div>
        ) : rows.length === 0 ? (
          <EmptyState
            title="No alerts in this range"
            hint="When a rule fires (or recovers) it’ll be recorded here. Configure rules under Alerts."
            action={
              <button
                onClick={() => navigate("/alerts")}
                className="btn-ghost"
                style={{ fontSize: "var(--fs-caption)" }}
              >
                Go to Alerts
              </button>
            }
          />
        ) : (
          rows.map((a) => <Row key={a.id} a={a} />)
        )}

        {query.hasNextPage && (
          <div style={{ padding: 12, textAlign: "center" }}>
            <button
              onClick={() => query.fetchNextPage()}
              disabled={query.isFetchingNextPage}
              className="btn"
              style={{ fontSize: "var(--fs-caption)" }}
            >
              {query.isFetchingNextPage ? "Loading…" : "Load more"}
            </button>
          </div>
        )}
      </Card>
    </div>
  );
}

function Row({ a }: { a: AlertHistoryEntry }) {
  const sev = severityColor(a.severity);
  const condition = CONDITION_LABELS[a.conditionType] ?? a.conditionType;
  const failed = a.deliveries.filter((d) => !d.success);

  return (
    <div
      style={{
        display: "grid",
        gridTemplateColumns: "82px 1fr auto",
        gap: 12,
        alignItems: "start",
        padding: "11px 16px",
        borderBottom: "1px solid var(--border)",
      }}
    >
      <span style={{ display: "flex", flexDirection: "column", gap: 5, paddingTop: 1 }}>
        {a.isRecovery ? (
          <Badge color="var(--ok-text)" soft="var(--ok-soft)" mono>
            RESOLVED
          </Badge>
        ) : (
          <Badge color={sev.color} soft={sev.soft} mono>
            {a.severity.toUpperCase()}
          </Badge>
        )}
        <span className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }} title={a.firedAt}>
          {fmtClock(a.firedAt)}
        </span>
      </span>

      <span style={{ minWidth: 0, display: "flex", flexDirection: "column", gap: 5 }}>
        <span
          style={{ fontSize: "var(--fs-caption)", whiteSpace: "nowrap", overflow: "hidden", textOverflow: "ellipsis" }}
        >
          {a.isRecovery && <span style={{ color: "var(--ok-text)", fontWeight: "var(--fw-bold)" }}>↩ </span>}
          {a.summary}
        </span>
        <span
          style={{
            display: "flex",
            alignItems: "center",
            gap: 8,
            flexWrap: "wrap",
            fontSize: "var(--fs-caption)",
            color: "var(--text-3)",
          }}
        >
          <Badge mono>{condition}</Badge>
          <span style={{ color: "var(--text-2)" }}>{a.ruleName}</span>
          {a.observed && <span className="mono">· {a.observed}</span>}
        </span>
      </span>

      <span style={{ display: "flex", alignItems: "center", gap: 6, flexWrap: "wrap", justifyContent: "flex-end" }}>
        {a.environment && <Badge mono>{a.environment}</Badge>}
        <DeliveryBadge total={a.deliveries.length} failed={failed.length} />
        <span className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }} title={a.firedAt}>
          {relTime(a.firedAt)}
        </span>
      </span>
    </div>
  );
}

// Compact per-alert delivery summary: how many channels it reached, and whether any failed.
function DeliveryBadge({ total, failed }: { total: number; failed: number }) {
  if (total === 0)
    return (
      <Badge color="var(--text-3)" soft="var(--surface-3)" mono>
        no channels
      </Badge>
    );
  if (failed === 0)
    return (
      <Badge color="var(--ok-text)" soft="var(--ok-soft)" mono>
        ✓ {total} sent
      </Badge>
    );
  if (failed === total)
    return (
      <Badge color="var(--err-text)" soft="var(--err-soft)" mono>
        ✗ {failed} failed
      </Badge>
    );
  return (
    <Badge color="var(--warn-text)" soft="var(--warn-soft)" mono>
      {total - failed}✓ {failed}✗
    </Badge>
  );
}
