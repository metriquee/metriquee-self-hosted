import { useEffect, useMemo, useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { useLogCategories, useLogs, type LogFilters } from "../lib/hooks";
import { fmtDateTime, fmtNum } from "../lib/format";
import type { LogEntry } from "../lib/types";
import { Icon, SearchIcon } from "../components/Icon";
import { Card, EmptyState, ProblemBanner, Segmented, Skeleton, StatusDot } from "../components/ui";

const LEVELS = ["Trace", "Debug", "Information", "Warning", "Error", "Critical"];
const GRID = "150px 92px 220px 1fr 22px";

function levelColor(level: string): { color: string; soft: string } {
  switch (level) {
    case "Critical":
    case "Error":
      return { color: "var(--err)", soft: "var(--err-soft)" };
    case "Warning":
      return { color: "var(--warn)", soft: "var(--warn-soft)" };
    case "Information":
      return { color: "var(--info)", soft: "var(--info-soft)" };
    default:
      return { color: "var(--text-3)", soft: "var(--surface-3)" };
  }
}

// Debounced text input value: the query only changes once typing pauses.
function useDebounced(value: string, ms = 350): string {
  const [v, setV] = useState(value);
  useEffect(() => {
    const t = setTimeout(() => setV(value.trim()), ms);
    return () => clearTimeout(t);
  }, [value, ms]);
  return v;
}

export function LogsPage() {
  const { appId = "" } = useParams();
  const [searchParams, setSearchParams] = useSearchParams();
  const traceId = searchParams.get("traceId") ?? "";

  const [minLevel, setMinLevel] = useState(searchParams.get("minLevel") ?? "Trace");
  const [categoryInput, setCategoryInput] = useState(searchParams.get("category") ?? "");
  const [textInput, setTextInput] = useState(searchParams.get("q") ?? "");
  const [propInput, setPropInput] = useState(searchParams.get("prop") ?? "");
  const [live, setLive] = useState(false);
  const [open, setOpen] = useState<string | null>(null);

  const category = useDebounced(categoryInput);
  const q = useDebounced(textInput);
  const prop = useDebounced(propInput);
  const propValid = !prop || /^[A-Za-z0-9_-]+=.*$/.test(prop);

  const filters: LogFilters = {
    minLevel: minLevel === "Trace" ? undefined : minLevel,
    category: category || undefined,
    q: q || undefined,
    traceId: traceId || undefined,
    prop: prop && propValid ? prop : undefined,
  };

  const query = useLogs(appId, filters, live);
  const categories = useLogCategories(appId);
  const rows = useMemo(() => query.data?.pages.flatMap((p) => p.items) ?? [], [query.data]);

  const clearTrace = () =>
    setSearchParams((p) => {
      p.delete("traceId");
      return p;
    });
  const clearFilters = () => {
    setMinLevel("Trace");
    setCategoryInput("");
    setTextInput("");
    setPropInput("");
    clearTrace();
  };
  const hasFilter = minLevel !== "Trace" || !!category || !!q || !!prop || !!traceId;

  return (
    <div style={{ padding: "18px 22px 40px" }}>
      <div style={{ display: "flex", alignItems: "flex-start", justifyContent: "space-between", marginBottom: 14 }}>
        <div>
          <h1 style={{ margin: 0, fontSize: "var(--fs-subtitle)", fontWeight: "var(--fw-bold)" }}>Logs</h1>
          <p style={{ margin: "4px 0 0", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
            The app's own ILogger entries, newest first · {fmtNum(rows.length)} loaded{query.hasNextPage ? "+" : ""}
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
            color: live ? "var(--ok)" : "var(--text-2)",
            background: live ? "var(--ok-soft)" : "var(--surface-2)",
          }}
        >
          <StatusDot color={live ? "var(--ok)" : "var(--text-3)"} pulse={live} />
          {live ? "Live" : "Paused"}
        </button>
      </div>

      {traceId && (
        <div
          style={{
            display: "flex",
            alignItems: "center",
            gap: 8,
            marginBottom: 10,
            padding: "8px 12px",
            background: "var(--accent-soft)",
            border: "1px solid var(--accent)",
            borderRadius: "var(--r-lg)",
            fontSize: "var(--fs-caption)",
          }}
        >
          <span>Showing logs of trace</span>
          <span className="mono" style={{ fontWeight: "var(--fw-bold)" }}>
            {traceId}
          </span>
          <span style={{ flex: 1 }} />
          <button onClick={clearTrace} className="btn-ghost" style={{ fontSize: "var(--fs-caption)" }}>
            Show all
          </button>
        </div>
      )}

      <div style={{ display: "flex", alignItems: "center", gap: 8, flexWrap: "wrap", marginBottom: 12 }}>
        <Segmented options={LEVELS} value={minLevel} onChange={setMinLevel} colorFor={(l) => levelColor(l).color} />
        <div style={{ position: "relative", width: 240 }}>
          <SearchIcon style={{ position: "absolute", left: 10, top: "50%", transform: "translateY(-50%)" }} />
          <input
            value={textInput}
            onChange={(e) => setTextInput(e.target.value)}
            placeholder="Message or exception text…"
            aria-label="Text"
            style={{ width: "100%", padding: "7px 10px 7px 31px", fontSize: "var(--fs-caption)" }}
          />
        </div>
        <input
          value={categoryInput}
          onChange={(e) => setCategoryInput(e.target.value)}
          placeholder="Category prefix"
          aria-label="Category prefix"
          list="log-categories"
          className="mono"
          style={{ width: 220, padding: "7px 10px", fontSize: "var(--fs-caption)" }}
        />
        <datalist id="log-categories">
          {(categories.data ?? []).map((c) => (
            <option key={c} value={c} />
          ))}
        </datalist>
        <input
          value={propInput}
          onChange={(e) => setPropInput(e.target.value)}
          placeholder="Property name=value"
          aria-label="Property filter"
          aria-invalid={!propValid}
          className="mono"
          style={{
            width: 200,
            padding: "7px 10px",
            fontSize: "var(--fs-caption)",
            borderColor: propValid ? undefined : "var(--err)",
          }}
        />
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
            title={hasFilter ? "No logs match your filters" : "No logs in this time range"}
            hint={
              hasFilter ? undefined : "Logs appear once the app runs Metriquee.NetCore with Logs enabled (the default)."
            }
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
            <LogRow
              key={r.id}
              r={r}
              appId={appId}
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

function LogRow({ r, appId, open, onToggle }: { r: LogEntry; appId: string; open: boolean; onToggle: () => void }) {
  const navigate = useNavigate();
  const lc = levelColor(r.level);
  const props = Object.entries(r.properties ?? {});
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
        <span className="mono" style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)", color: lc.color }}>
          {r.level}
        </span>
        <span
          className="mono"
          title={r.category}
          style={{
            fontSize: "var(--fs-caption)",
            color: "var(--text-2)",
            whiteSpace: "nowrap",
            overflow: "hidden",
            textOverflow: "ellipsis",
            paddingRight: 10,
          }}
        >
          {r.category}
        </span>
        <span
          style={{
            fontSize: "var(--fs-caption)",
            whiteSpace: "nowrap",
            overflow: "hidden",
            textOverflow: "ellipsis",
            paddingRight: 10,
          }}
        >
          {r.message}
          {r.exceptionType && (
            <span className="mono" style={{ color: "var(--err)" }}>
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
            <Meta k="Category" v={r.category} />
            {r.messageTemplate && <Meta k="Template" v={r.messageTemplate} />}
            {(r.eventId || r.eventName) && <Meta k="Event" v={[r.eventId, r.eventName].filter(Boolean).join(" · ")} />}
            {r.environment && <Meta k="Environment" v={r.environment} />}
            {r.release && <Meta k="Release" v={r.release} />}
            {r.host && <Meta k="Host" v={r.host} />}
            {r.spanId && <Meta k="Span" v={r.spanId} />}
            {props.map(([k, v]) => (
              <Meta key={k} k={k} v={v ?? "null"} />
            ))}
          </dl>
          {r.traceId && (
            <div style={{ display: "flex", gap: 8, marginTop: 10 }}>
              <button
                onClick={() => navigate(`/apps/${appId}/traces/${r.traceId}`)}
                className="btn"
                style={{ fontSize: "var(--fs-caption)" }}
              >
                Open trace
              </button>
              <button
                onClick={() => navigate(`/apps/${appId}/logs?traceId=${encodeURIComponent(r.traceId!)}`)}
                className="btn-ghost"
                style={{ fontSize: "var(--fs-caption)" }}
              >
                All logs of this trace
              </button>
            </div>
          )}
          {r.exception && (
            <pre
              className="mono"
              style={{
                margin: "10px 0 0",
                padding: 10,
                maxHeight: 360,
                overflow: "auto",
                background: "var(--surface)",
                border: "1px solid var(--border)",
                borderRadius: "var(--r-md)",
                color: "var(--err)",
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
