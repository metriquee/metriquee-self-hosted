import { useMemo, useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { useLogCategories, useLogs, type LogFilters, useExportUrl } from "../lib/hooks";
import { ExportMenu } from "../components/ExportMenu";
import { fmtDateTime, fmtNum, LOG_LEVELS, logLevelColor } from "../lib/format";
import { useDebounced } from "../lib/useDebounced";
import type { LogEntry } from "../lib/types";
import { Icon, SearchIcon } from "../components/Icon";
import { Card, EmptyState, ProblemBanner, Segmented, Skeleton, StatusDot } from "../components/ui";
import css from "./LogsPage.module.css";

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
  const exportUrl = useExportUrl("logs", appId, filters);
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
    <div className={css.box}>
      <div className={css.row}>
        <div>
          <h1 className={css.logs}>Logs</h1>
          <p className={css.text}>
            The app's own ILogger entries, newest first · {fmtNum(rows.length)} loaded{query.hasNextPage ? "+" : ""}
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

      {traceId && (
        <div className={css.row2}>
          <span>Showing logs of trace</span>
          <span className={`mono ${css.traceId}`}>{traceId}</span>
          <span className={css.box2} />
          <button onClick={clearTrace} className={`btn-ghost ${css.showAll}`}>
            Show all
          </button>
        </div>
      )}

      <div className={css.row3}>
        <Segmented
          options={LOG_LEVELS}
          value={minLevel}
          onChange={setMinLevel}
          colorFor={(l) => logLevelColor(l).color}
        />
        <div className={css.box3}>
          <SearchIcon style={{ position: "absolute", left: 10, top: "50%", transform: "translateY(-50%)" }} />
          <input
            value={textInput}
            onChange={(e) => setTextInput(e.target.value)}
            placeholder="Message or exception text…"
            aria-label="Text"
            className={css.input}
          />
        </div>
        <input
          value={categoryInput}
          onChange={(e) => setCategoryInput(e.target.value)}
          placeholder="Category prefix"
          aria-label="Category prefix"
          list="log-categories"
          className={`mono ${css.input2}`}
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
          className={`mono ${css.input3}`}
          style={{ borderColor: propValid ? undefined : "var(--err)" }}
        />
        {hasFilter && (
          <button onClick={clearFilters} className={`btn-ghost ${css.showAll}`}>
            Clear
          </button>
        )}
        <div className={css.box4}>
          <ExportMenu url={exportUrl} />
        </div>
      </div>

      <Card className={css.table}>
        <div className={`mono ${css.grid} ${css.cols}`}>
          <span>Time</span>
          <span>Level</span>
          <span>Category</span>
          <span>Message</span>
          <span />
        </div>

        {query.isLoading ? (
          Array.from({ length: 12 }).map((_, i) => (
            <div key={i} className={css.box6}>
              <Skeleton height={16} />
            </div>
          ))
        ) : query.error ? (
          <div className={css.box7}>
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
                <button onClick={clearFilters} className={`btn-ghost ${css.showAll}`}>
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
          <div className={css.box8}>
            <button
              onClick={() => query.fetchNextPage()}
              disabled={query.isFetchingNextPage}
              className={`btn ${css.showAll}`}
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
  const lc = logLevelColor(r.level);
  const props = Object.entries(r.properties ?? {});
  return (
    <div className={css.logRowBox}>
      <button
        onClick={onToggle}
        aria-expanded={open}
        className={`row-hover ${css.logRowButton} ${css.cols}`}
        style={{ background: open ? "var(--surface-2)" : "none" }}
      >
        <span className={`mono ${css.logRowTimestamp}`}>{fmtDateTime(r.timestamp)}</span>
        <span className={`mono ${css.logRowLevel}`} style={{ color: lc.color }}>
          {r.level}
        </span>
        <span className={`mono ${css.logRowCategory}`} title={r.category}>
          {r.category}
        </span>
        <span className={css.logRowText}>
          {r.message}
          {r.exceptionType && <span className={`mono ${css.logRowText2}`}> · {r.exceptionType}</span>}
        </span>
        <Icon name={open ? "chevronDown" : "chevronRight"} size={14} stroke="var(--text-3)" strokeWidth={2} />
      </button>

      {open && (
        <div className={css.logRowText3}>
          <pre className={`mono ${css.logRowMessage}`}>{r.message}</pre>
          <dl className={css.logRowGrid}>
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
            <div className={css.logRowRow}>
              <button onClick={() => navigate(`/apps/${appId}/traces/${r.traceId}`)} className={`btn ${css.showAll}`}>
                Open trace
              </button>
              <button
                onClick={() => navigate(`/apps/${appId}/logs?traceId=${encodeURIComponent(r.traceId!)}`)}
                className={`btn-ghost ${css.showAll}`}
              >
                All logs of this trace
              </button>
            </div>
          )}
          {r.exception && <pre className={`mono ${css.logRowException}`}>{r.exception}</pre>}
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
