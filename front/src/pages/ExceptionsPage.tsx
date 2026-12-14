import { useMemo, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { useApp } from "../lib/appContext";
import { useExceptions, useExportUrl } from "../lib/hooks";
import { ExportMenu } from "../components/ExportMenu";
import { rangePreset } from "../lib/time";
import { exceptionLevelColor, fmtNum, issueStatusMeta, relTime } from "../lib/format";
import type { ExceptionGroup } from "../lib/types";
import { Card, EmptyState, ProblemBanner, Skeleton } from "../components/ui";

const GRID = "1fr 104px 76px 116px 116px";
// unresolved = open + regressed; regressed = resolved issues that came back.
const STATUS_FILTERS = ["all", "unresolved", "open", "regressed", "resolved", "ignored"];

export function ExceptionsPage() {
  const { appId = "" } = useParams();
  const navigate = useNavigate();
  const { range } = useApp();
  const [status, setStatus] = useState("all");
  const filters = useMemo(() => ({ status: status === "all" ? undefined : status }), [status]);
  const query = useExceptions(appId, filters);
  const exportUrl = useExportUrl("exceptions", appId, filters);
  const rows = useMemo(() => query.data?.pages.flatMap((p) => p.items) ?? [], [query.data]);

  return (
    <div style={{ padding: "18px 22px 40px" }}>
      <div style={{ display: "flex", alignItems: "flex-start", justifyContent: "space-between", marginBottom: 14 }}>
        <div>
          <h1 style={{ margin: 0, fontSize: "var(--fs-subtitle)", fontWeight: "var(--fw-bold)" }}>Exceptions</h1>
          <p style={{ margin: "4px 0 0", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
            Grouped by type &amp; message · {rangePreset(range).longLabel}
          </p>
        </div>
        <ExportMenu url={exportUrl} />
      </div>

      {/* pill-tab group — the dark fill marks the active filter */}
      <div
        style={{
          display: "flex",
          alignItems: "center",
          gap: 2,
          background: "var(--surface-2)",
          border: "1px solid var(--border)",
          borderRadius: "var(--r-full)",
          padding: 3,
          marginBottom: 12,
          width: "fit-content",
        }}
      >
        {STATUS_FILTERS.map((s) => {
          const active = status === s;
          return (
            <button
              key={s}
              onClick={() => setStatus(s)}
              style={{
                padding: "5px 14px",
                border: "none",
                borderRadius: "var(--r-full)",
                cursor: "pointer",
                font: "inherit",
                fontSize: "var(--fs-caption)",
                fontWeight: active ? "var(--fw-bold)" : "var(--fw-regular)",
                textTransform: "capitalize",
                background: active ? "var(--mq-ink-deep)" : "transparent",
                color: active ? "var(--mq-canvas)" : "var(--text-3)",
              }}
            >
              {s}
            </button>
          );
        })}
      </div>

      <Card style={{ overflow: "hidden" }}>
        <div
          className="mono"
          style={{
            display: "grid",
            gridTemplateColumns: GRID,
            padding: "9px 16px",
            borderBottom: "1px solid var(--border)",
            background: "var(--surface-2)",
            fontSize: "var(--fs-caption)",
            fontWeight: "var(--fw-bold)",
            letterSpacing: ".04em",
            textTransform: "uppercase",
            color: "var(--text-3)",
          }}
        >
          <span>Exception</span>
          <span>Status</span>
          <span style={{ textAlign: "right" }}>Events</span>
          <span style={{ textAlign: "right" }}>First seen</span>
          <span style={{ textAlign: "right" }}>Last seen</span>
        </div>

        {query.isLoading ? (
          Array.from({ length: 7 }).map((_, i) => (
            <div key={i} style={{ padding: "12px 16px", borderBottom: "1px solid var(--border)" }}>
              <Skeleton height={32} />
            </div>
          ))
        ) : query.error ? (
          <div style={{ padding: 16 }}>
            <ProblemBanner error={query.error} onRetry={() => query.refetch()} />
          </div>
        ) : rows.length === 0 ? (
          <EmptyState
            title="No exceptions match"
            hint={
              status === "all"
                ? "Nothing thrown — or telemetry hasn't arrived yet."
                : `No ${status} issues in this range.`
            }
          />
        ) : (
          rows.map((e) => (
            <Row
              key={e.groupId}
              e={e}
              onOpen={() => navigate(`/apps/${appId}/exceptions/${encodeURIComponent(e.groupId)}`)}
            />
          ))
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

function endpointsLabel(e: ExceptionGroup): string {
  if (!e.affectedEndpoints.length) return "—";
  return e.affectedEndpoints
    .slice(0, 3)
    .map((ep) => `${ep.method ?? ""} ${ep.route ?? ""}`.trim())
    .join(", ");
}

export function StatusBadge({ status }: { status: string }) {
  const m = issueStatusMeta(status);
  return (
    <span
      style={{
        display: "inline-flex",
        alignItems: "center",
        gap: 5,
        fontSize: "var(--fs-caption)",
        fontWeight: "var(--fw-bold)",
        padding: "2px 8px",
        borderRadius: "var(--r-md)",
        background: m.soft,
        color: m.color,
        whiteSpace: "nowrap",
      }}
    >
      <span style={{ width: 6, height: 6, borderRadius: "50%", background: m.color, flex: "none" }} />
      {m.label}
    </span>
  );
}

function Row({ e, onOpen }: { e: ExceptionGroup; onOpen: () => void }) {
  return (
    <button
      onClick={onOpen}
      className="row-hover"
      style={{
        display: "grid",
        gridTemplateColumns: GRID,
        alignItems: "center",
        width: "100%",
        padding: "12px 16px",
        border: "none",
        borderBottom: "1px solid var(--border)",
        background: "none",
        color: "var(--text)",
        cursor: "pointer",
        textAlign: "left",
        font: "inherit",
      }}
    >
      <span style={{ display: "flex", alignItems: "flex-start", gap: 10, minWidth: 0 }}>
        <span
          style={{
            width: 8,
            height: 8,
            borderRadius: "var(--r-xs)",
            background: exceptionLevelColor(e.type),
            marginTop: 4,
            flex: "none",
          }}
        />
        <span style={{ minWidth: 0 }}>
          <span
            className="mono"
            style={{
              display: "block",
              fontSize: "var(--fs-sm)",
              fontWeight: "var(--fw-bold)",
              whiteSpace: "nowrap",
              overflow: "hidden",
              textOverflow: "ellipsis",
            }}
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
              maxWidth: 520,
              marginTop: 2,
            }}
          >
            {e.message}
          </span>
          <span
            className="mono"
            style={{ display: "block", fontSize: "var(--fs-caption)", color: "var(--text-3)", marginTop: 3 }}
          >
            {endpointsLabel(e)}
            {e.assigneeEmail ? ` · @${e.assigneeEmail}` : ""}
          </span>
        </span>
      </span>
      <span>
        <StatusBadge status={e.status} />
      </span>
      <span className="mono" style={{ textAlign: "right", fontSize: "var(--fs-sm)", fontWeight: "var(--fw-bold)" }}>
        {fmtNum(e.count)}
      </span>
      <span className="mono" style={{ textAlign: "right", fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
        {relTime(e.firstSeen)}
      </span>
      <span className="mono" style={{ textAlign: "right", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
        {relTime(e.lastSeen)}
      </span>
    </button>
  );
}
