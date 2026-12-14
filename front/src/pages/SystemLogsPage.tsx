import { useMemo, useState } from "react";
import { Navigate, useSearchParams } from "react-router-dom";
import { useRole, useSystemLogs, type SystemLogFilters } from "../lib/hooks";
import { fmtDateTime, fmtNum, LOG_LEVELS, logLevelColor } from "../lib/format";
import { useDebounced } from "../lib/useDebounced";
import type { SystemLogEntry } from "../lib/types";
import { Icon, SearchIcon } from "../components/Icon";
import { Card, EmptyState, ProblemBanner, Segmented, Skeleton, StatusDot } from "../components/ui";
import css from "./SystemLogsPage.module.css";

// "dashboard" is errors the dashboard caught in operators' browsers.
const SERVICES = ["All", "ingest-api", "query-api", "worker-service", "dashboard"];
const LEVELS = LOG_LEVELS.slice(2); // the services keep Information and up

// The platform's own logs (superadmins): ingest API, Query API and workers, kept 7 days.
export function SystemLogsPage() {
  const { role, isSuperAdmin } = useRole();
  const [searchParams] = useSearchParams();
  const [service, setService] = useState(searchParams.get("service") ?? "All");
  const [minLevel, setMinLevel] = useState(searchParams.get("minLevel") ?? "Information");
  const [textInput, setTextInput] = useState(searchParams.get("q") ?? "");
  const [live, setLive] = useState(false);
  const [open, setOpen] = useState<string | null>(null);
  const q = useDebounced(textInput);

  const filters: SystemLogFilters = {
    service: service === "All" ? undefined : service,
    minLevel: minLevel === "Information" ? undefined : minLevel,
    q: q || undefined,
  };
  const query = useSystemLogs(filters, live, isSuperAdmin);
  const rows = useMemo(() => query.data?.pages.flatMap((p) => p.items) ?? [], [query.data]);

  if (role && !isSuperAdmin) return <Navigate to="/" replace />;

  const clearFilters = () => {
    setService("All");
    setMinLevel("Information");
    setTextInput("");
  };
  const hasFilter = service !== "All" || minLevel !== "Information" || !!q;

  return (
    <div className={css.box}>
      <div className={css.row}>
        <div>
          <h1 className={css.systemLogs}>System logs</h1>
          <p className={css.text}>
            Metriquee's own services, newest first, kept 7 days · {fmtNum(rows.length)} loaded
            {query.hasNextPage ? "+" : ""}
          </p>
        </div>
        <button
          onClick={() => setLive((l) => !l)}
          className={`btn ${css.button}`}
          aria-pressed={live}
          style={{
            borderColor: live ? "var(--ok)" : "var(--border-2)",
            color: live ? "var(--ok-text)" : "var(--text-2)",
            background: live ? "var(--ok-soft)" : "var(--surface-2)",
          }}
        >
          <StatusDot color={live ? "var(--ok-text)" : "var(--text-3)"} pulse={live} />
          {live ? "Live" : "Paused"}
        </button>
      </div>

      <div className={css.row2}>
        <Segmented options={SERVICES} value={service} onChange={setService} />
        <Segmented options={LEVELS} value={minLevel} onChange={setMinLevel} colorFor={(l) => logLevelColor(l).color} />
        <div className={css.box2}>
          <SearchIcon style={{ position: "absolute", left: 10, top: "50%", transform: "translateY(-50%)" }} />
          <input
            value={textInput}
            onChange={(e) => setTextInput(e.target.value)}
            placeholder="Message, category or exception…"
            aria-label="Text"
            className={css.input}
          />
        </div>
        {hasFilter && (
          <button onClick={clearFilters} className={`btn-ghost ${css.clear}`}>
            Clear
          </button>
        )}
      </div>

      <Card className={css.table}>
        <div className={`mono ${css.grid} ${css.cols}`}>
          <span>Time</span>
          <span>Service</span>
          <span>Level</span>
          <span>Category</span>
          <span>Message</span>
          <span />
        </div>

        {query.isLoading ? (
          Array.from({ length: 12 }).map((_, i) => (
            <div key={i} className={css.box4}>
              <Skeleton height={16} />
            </div>
          ))
        ) : query.error ? (
          <div className={css.box5}>
            <ProblemBanner error={query.error} onRetry={() => query.refetch()} />
          </div>
        ) : rows.length === 0 ? (
          <EmptyState
            title={hasFilter ? "No entries match your filters" : "No entries in this time range"}
            action={
              hasFilter ? (
                <button onClick={clearFilters} className={`btn-ghost ${css.clear}`}>
                  Clear filters
                </button>
              ) : undefined
            }
          />
        ) : (
          rows.map((r) => (
            <SystemLogRow
              key={r.id}
              r={r}
              open={open === r.id}
              onToggle={() => setOpen((o) => (o === r.id ? null : r.id))}
            />
          ))
        )}

        {query.hasNextPage && (
          <div className={css.box6}>
            <button
              onClick={() => query.fetchNextPage()}
              disabled={query.isFetchingNextPage}
              className={`btn ${css.clear}`}
            >
              {query.isFetchingNextPage ? "Loading…" : "Load more"}
            </button>
          </div>
        )}
      </Card>
    </div>
  );
}

const cell = {
  fontSize: "var(--fs-caption)",
  whiteSpace: "nowrap",
  overflow: "hidden",
  textOverflow: "ellipsis",
  paddingRight: 10,
} as const;

function SystemLogRow({ r, open, onToggle }: { r: SystemLogEntry; open: boolean; onToggle: () => void }) {
  const lc = logLevelColor(r.level);
  return (
    <div className={css.systemLogRowBox}>
      <button
        onClick={onToggle}
        aria-expanded={open}
        className={`row-hover ${css.systemLogRowButton} ${css.cols}`}
        style={{ background: open ? "var(--surface-2)" : "none" }}
      >
        <span className={`mono ${css.systemLogRowTimestamp}`}>{fmtDateTime(r.timestamp)}</span>
        <span className={`mono ${css.systemLogRowService}`} style={{ ...cell }}>
          {r.service}
        </span>
        <span className={`mono ${css.systemLogRowLevel}`} style={{ color: lc.color }}>
          {r.level}
        </span>
        <span className={`mono ${css.systemLogRowService}`} title={r.category} style={{ ...cell }}>
          {r.category}
        </span>
        <span style={cell}>
          {r.message}
          {r.exceptionType && <span className={`mono ${css.systemLogRowText}`}> · {r.exceptionType}</span>}
        </span>
        <Icon name={open ? "chevronDown" : "chevronRight"} size={14} stroke="var(--text-3)" strokeWidth={2} />
      </button>

      {open && (
        <div className={css.systemLogRowText2}>
          <pre className={`mono ${css.systemLogRowMessage}`}>{r.message}</pre>
          <dl className={css.systemLogRowGrid}>
            <Meta k="Service" v={r.service} />
            {/* A dashboard error names the operator who saw it and the page it happened on. */}
            <Meta k={r.service === "dashboard" ? "Operator" : "Container"} v={r.instance} />
            <Meta k={r.service === "dashboard" ? "Page" : "Category"} v={r.category} />
            {r.eventId != null && <Meta k="Event" v={String(r.eventId)} />}
            {r.traceId && <Meta k="Trace" v={r.traceId} />}
          </dl>
          {r.exception && <pre className={`mono ${css.systemLogRowException}`}>{r.exception}</pre>}
        </div>
      )}
    </div>
  );
}

function Meta({ k, v }: { k: string; v: string }) {
  return (
    <>
      <dt className={`mono ${css.metaK}`}>{k}</dt>
      <dd className={`mono ${css.metaV}`}>{v}</dd>
    </>
  );
}
