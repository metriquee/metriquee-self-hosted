import { useMemo, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { useApp } from "../lib/appContext";
import { useExceptions, useExportUrl } from "../lib/hooks";
import { ExportMenu } from "../components/ExportMenu";
import { rangePreset } from "../lib/time";
import { exceptionLevelColor, fmtNum, issueStatusMeta, relTime } from "../lib/format";
import type { ExceptionGroup } from "../lib/types";
import { Card, EmptyState, ProblemBanner, Skeleton } from "../components/ui";
import css from "./ExceptionsPage.module.css";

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
    <div className={css.box}>
      <div className={css.row}>
        <div>
          <h1 className={css.exceptions}>Exceptions</h1>
          <p className={css.text}>
            Grouped by type and the app&apos;s own stack frames · {rangePreset(range).longLabel}
          </p>
        </div>
        <ExportMenu url={exportUrl} />
      </div>

      {/* pill-tab group — the dark fill marks the active filter */}
      <div className={css.row2}>
        {STATUS_FILTERS.map((s) => {
          const active = status === s;
          return (
            <button
              key={s}
              onClick={() => setStatus(s)}
              className={css.s}
              style={{
                fontWeight: active ? "var(--fw-bold)" : "var(--fw-regular)",
                background: active ? "var(--mq-ink-deep)" : "transparent",
                color: active ? "var(--mq-canvas)" : "var(--text-3)",
              }}
            >
              {s}
            </button>
          );
        })}
      </div>

      <Card className={css.table}>
        <div className={`mono ${css.grid} ${css.cols}`}>
          <span>Exception</span>
          <span>Status</span>
          <span className={css.events}>Events</span>
          <span className={css.events}>First seen</span>
          <span className={css.events}>Last seen</span>
        </div>

        {query.isLoading ? (
          Array.from({ length: 7 }).map((_, i) => (
            <div key={i} className={css.box3}>
              <Skeleton height={32} />
            </div>
          ))
        ) : query.error ? (
          <div className={css.box4}>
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
          <div className={css.box5}>
            <button
              onClick={() => query.fetchNextPage()}
              disabled={query.isFetchingNextPage}
              className={`btn ${css.button}`}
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
    <span className={css.statusBadgeRow} style={{ background: m.soft, color: m.color }}>
      <span className={css.statusBadgeBox} style={{ background: m.color }} />
      {m.label}
    </span>
  );
}

function Row({ e, onOpen }: { e: ExceptionGroup; onOpen: () => void }) {
  return (
    <button onClick={onOpen} className={`row-hover ${css.rowButton} ${css.cols}`}>
      <span className={css.rowRow}>
        <span className={css.rowBox} style={{ background: exceptionLevelColor(e.type) }} />
        <span className={css.rowBox2}>
          <span className={`mono ${css.rowType}`}>{e.type}</span>
          <span className={css.rowMessage}>{e.message}</span>
          <span className={`mono ${css.rowText}`}>
            {endpointsLabel(e)}
            {e.assigneeEmail ? ` · @${e.assigneeEmail}` : ""}
          </span>
        </span>
      </span>
      <span>
        <StatusBadge status={e.status} />
      </span>
      <span className={`mono ${css.rowCount}`}>{fmtNum(e.count)}</span>
      <span className={`mono ${css.rowFirstSeen}`}>{relTime(e.firstSeen)}</span>
      <span className={`mono ${css.rowLastSeen}`}>{relTime(e.lastSeen)}</span>
    </button>
  );
}
