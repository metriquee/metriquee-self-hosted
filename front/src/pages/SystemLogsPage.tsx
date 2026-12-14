import { useMemo, useState } from "react";
import { Navigate, useSearchParams } from "react-router-dom";
import { useRole, useSystemLogs, type SystemLogFilters } from "../lib/hooks";
import { fmtDateTime, fmtNum, LOG_LEVELS, logLevelColor } from "../lib/format";
import { useDebounced } from "../lib/useDebounced";
import type { SystemLogEntry } from "../lib/types";
import { Icon, SearchIcon } from "../components/Icon";
import { Card, EmptyState, ProblemBanner, Segmented, Skeleton, StatusDot } from "../components/ui";

// "dashboard" is errors the dashboard caught in operators' browsers.
const SERVICES = ["All", "ingest-api", "query-api", "worker-service", "dashboard"];
const LEVELS = LOG_LEVELS.slice(2); // the services keep Information and up
const GRID = "150px 120px 92px 220px 1fr 22px";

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
    <div style={{ padding: "18px 22px 40px" }}>
      <div style={{ display: "flex", alignItems: "flex-start", justifyContent: "space-between", marginBottom: 14 }}>
        <div>
          <h1 style={{ margin: 0, fontSize: "var(--fs-subtitle)", fontWeight: "var(--fw-bold)" }}>System logs</h1>
          <p style={{ margin: "4px 0 0", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
            Metriquee's own services, newest first, kept 7 days · {fmtNum(rows.length)} loaded
            {query.hasNextPage ? "+" : ""}
          </p>
        </div>
        <button
          onClick={() => setLive((l) => !l)}
          className="btn"
          aria-pressed={live}
          style={{
            display: "inline-flex",
            alignItems: "center",
            gap: 7,
            fontSize: "var(--fs-caption)",
            padding: "6px 11px",
            borderColor: live ? "var(--ok)" : "var(--border-2)",
            color: live ? "var(--ok-text)" : "var(--text-2)",
            background: live ? "var(--ok-soft)" : "var(--surface-2)",
          }}
        >
          <StatusDot color={live ? "var(--ok-text)" : "var(--text-3)"} pulse={live} />
          {live ? "Live" : "Paused"}
        </button>
      </div>

      <div style={{ display: "flex", alignItems: "center", gap: 8, flexWrap: "wrap", marginBottom: 12 }}>
        <Segmented options={SERVICES} value={service} onChange={setService} />
        <Segmented options={LEVELS} value={minLevel} onChange={setMinLevel} colorFor={(l) => logLevelColor(l).color} />
        <div style={{ position: "relative", width: 260 }}>
          <SearchIcon style={{ position: "absolute", left: 10, top: "50%", transform: "translateY(-50%)" }} />
          <input
            value={textInput}
            onChange={(e) => setTextInput(e.target.value)}
            placeholder="Message, category or exception…"
            aria-label="Text"
            style={{ width: "100%", padding: "7px 10px 7px 31px", fontSize: "var(--fs-caption)" }}
          />
        </div>
        {hasFilter && (
          <button onClick={clearFilters} className="btn-ghost" style={{ fontSize: "var(--fs-caption)" }}>
            Clear
          </button>
        )}
      </div>

      <Card style={{ overflow: "hidden" }}>
        <div
          className="mono"
          style={{
            display: "grid",
            gridTemplateColumns: GRID,
            padding: "9px 14px",
            borderBottom: "1px solid var(--border)",
            background: "var(--surface-2)",
            fontSize: "var(--fs-caption)",
            fontWeight: "var(--fw-bold)",
            letterSpacing: ".04em",
            textTransform: "uppercase",
            color: "var(--text-3)",
          }}
        >
          <span>Time</span>
          <span>Service</span>
          <span>Level</span>
          <span>Category</span>
          <span>Message</span>
          <span />
        </div>

        {query.isLoading ? (
          Array.from({ length: 12 }).map((_, i) => (
            <div key={i} style={{ padding: "10px 14px", borderBottom: "1px solid var(--border)" }}>
              <Skeleton height={16} />
            </div>
          ))
        ) : query.error ? (
          <div style={{ padding: 16 }}>
            <ProblemBanner error={query.error} onRetry={() => query.refetch()} />
          </div>
        ) : rows.length === 0 ? (
          <EmptyState
            title={hasFilter ? "No entries match your filters" : "No entries in this time range"}
            action={
              hasFilter ? (
                <button onClick={clearFilters} className="btn-ghost" style={{ fontSize: "var(--fs-caption)" }}>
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
    <div style={{ borderBottom: "1px solid var(--border)" }}>
      <button
        onClick={onToggle}
        aria-expanded={open}
        className="row-hover"
        style={{
          display: "grid",
          gridTemplateColumns: GRID,
          alignItems: "center",
          width: "100%",
          padding: "7px 14px",
          border: "none",
          background: open ? "var(--surface-2)" : "none",
          color: "var(--text)",
          cursor: "pointer",
          textAlign: "left",
          font: "inherit",
        }}
      >
        <span className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
          {fmtDateTime(r.timestamp)}
        </span>
        <span className="mono" style={{ ...cell, color: "var(--text-2)" }}>
          {r.service}
        </span>
        <span className="mono" style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)", color: lc.color }}>
          {r.level}
        </span>
        <span className="mono" title={r.category} style={{ ...cell, color: "var(--text-2)" }}>
          {r.category}
        </span>
        <span style={cell}>
          {r.message}
          {r.exceptionType && (
            <span className="mono" style={{ color: "var(--err-text)" }}>
              {" "}
              · {r.exceptionType}
            </span>
          )}
        </span>
        <Icon name={open ? "chevronDown" : "chevronRight"} size={14} stroke="var(--text-3)" strokeWidth={2} />
      </button>

      {open && (
        <div style={{ padding: "10px 14px 14px", background: "var(--surface-2)", fontSize: "var(--fs-caption)" }}>
          <pre className="mono" style={{ margin: "0 0 10px", whiteSpace: "pre-wrap", wordBreak: "break-word" }}>
            {r.message}
          </pre>
          <dl style={{ display: "grid", gridTemplateColumns: "140px 1fr", gap: "4px 12px", margin: 0 }}>
            <Meta k="Service" v={r.service} />
            {/* A dashboard error names the operator who saw it and the page it happened on. */}
            <Meta k={r.service === "dashboard" ? "Operator" : "Container"} v={r.instance} />
            <Meta k={r.service === "dashboard" ? "Page" : "Category"} v={r.category} />
            {r.eventId != null && <Meta k="Event" v={String(r.eventId)} />}
            {r.traceId && <Meta k="Trace" v={r.traceId} />}
          </dl>
          {r.exception && (
            <pre
              className="mono"
              style={{
                margin: "10px 0 0",
                padding: 10,
                maxHeight: 420,
                overflow: "auto",
                background: "var(--surface)",
                border: "1px solid var(--border)",
                borderRadius: "var(--r-md)",
                color: "var(--err-text)",
                whiteSpace: "pre-wrap",
                wordBreak: "break-word",
              }}
            >
              {r.exception}
            </pre>
          )}
        </div>
      )}
    </div>
  );
}

function Meta({ k, v }: { k: string; v: string }) {
  return (
    <>
      <dt className="mono" style={{ color: "var(--text-3)" }}>
        {k}
      </dt>
      <dd className="mono" style={{ margin: 0, wordBreak: "break-word" }}>
        {v}
      </dd>
    </>
  );
}
