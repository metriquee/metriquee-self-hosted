import { useEffect, useMemo, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { useApp } from "../lib/appContext";
import { useSearch, type SearchFilters } from "../lib/hooks";
import { rangePreset } from "../lib/time";
import { fmtClock, fmtMs, fmtNum, LOG_LEVELS, logLevelColor, methodColor, relTime, statusColor } from "../lib/format";
import type { SearchHit } from "../lib/types";
import { Badge, Card, EmptyState, PageHeader, ProblemBanner, Segmented, Skeleton } from "../components/ui";
import { SearchIcon } from "../components/Icon";
import { focusOnMount } from "../lib/focus";

const TYPES = [
  { key: "http", label: "HTTP" },
  { key: "exception", label: "Exceptions" },
  { key: "log", label: "Logs" },
  { key: "health", label: "Health changes" },
];
// What Search shows until the operator changes it: requests, exceptions and logs from Warning up.
const DEFAULT_TYPES = ["http", "exception", "log"];
const DEFAULT_LEVEL = "Warning";
const STATUSES = ["all", "2xx", "3xx", "4xx", "5xx"];

export function SearchPage() {
  const { appId = "" } = useParams();
  const navigate = useNavigate();
  const { range } = useApp();

  const [qInput, setQInput] = useState("");
  const [q, setQ] = useState("");
  const [pathInput, setPathInput] = useState("");
  const [path, setPath] = useState("");
  const [types, setTypes] = useState<string[]>(DEFAULT_TYPES);
  const [minLevel, setMinLevel] = useState(DEFAULT_LEVEL);
  const [status, setStatus] = useState("all");

  // Debounce the free-text inputs so we don't fire a query on every keystroke.
  useEffect(() => {
    const t = setTimeout(() => setQ(qInput.trim()), 300);
    return () => clearTimeout(t);
  }, [qInput]);
  useEffect(() => {
    const t = setTimeout(() => setPath(pathInput.trim()), 300);
    return () => clearTimeout(t);
  }, [pathInput]);

  const filters: SearchFilters = {
    q: q || undefined,
    types: types.length === TYPES.length ? undefined : types,
    minLevel: types.includes("log") && minLevel !== "Trace" ? minLevel : undefined,
    path: path || undefined,
    status: status === "all" ? undefined : status,
  };

  const query = useSearch(appId, filters, types.length > 0);
  const rows = useMemo(() => query.data?.pages.flatMap((p) => p.items) ?? [], [query.data]);

  const toggleType = (key: string) =>
    setTypes((t) =>
      t.includes(key) ? t.filter((x) => x !== key) : TYPES.map((x) => x.key).filter((x) => x === key || t.includes(x)),
    );
  const defaultTypes = types.length === DEFAULT_TYPES.length && DEFAULT_TYPES.every((t) => types.includes(t));
  const hasFilter = !!q || !!path || !defaultTypes || minLevel !== DEFAULT_LEVEL || status !== "all";
  const clear = () => {
    setQInput("");
    setPathInput("");
    setTypes(DEFAULT_TYPES);
    setMinLevel(DEFAULT_LEVEL);
    setStatus("all");
  };

  return (
    <div style={{ padding: "18px 22px 40px" }}>
      <PageHeader
        title="Search"
        subtitle={`Full-text across requests, exceptions, logs and health changes · ${rangePreset(range).longLabel}`}
      />

      <div style={{ display: "flex", alignItems: "center", gap: 8, flexWrap: "wrap", marginBottom: 12 }}>
        <div style={{ position: "relative", width: 320 }}>
          <SearchIcon style={{ position: "absolute", left: 11, top: "50%", transform: "translateY(-50%)" }} />
          <input
            value={qInput}
            onChange={(e) => setQInput(e.target.value)}
            placeholder="Search messages, bodies, headers…"
            ref={focusOnMount}
            style={{ width: "100%", padding: "8px 11px 8px 33px", fontSize: "var(--fs-caption)" }}
          />
        </div>
        <div role="group" aria-label="Kinds" style={{ display: "flex", gap: 4 }}>
          {TYPES.map((t) => {
            const on = types.includes(t.key);
            return (
              <button
                key={t.key}
                aria-pressed={on}
                onClick={() => toggleType(t.key)}
                className="btn"
                style={{
                  fontSize: "var(--fs-caption)",
                  padding: "6px 10px",
                  borderColor: on ? "var(--accent)" : "var(--border-2)",
                  background: on ? "var(--accent-soft)" : "var(--surface-2)",
                  color: on ? "var(--text)" : "var(--text-3)",
                }}
              >
                {t.label}
              </button>
            );
          })}
        </div>
        {types.includes("log") && (
          <Segmented
            options={LOG_LEVELS}
            value={minLevel}
            onChange={setMinLevel}
            colorFor={(l) => logLevelColor(l).color}
          />
        )}
        <div style={{ position: "relative", width: 200 }}>
          <input
            value={pathInput}
            onChange={(e) => setPathInput(e.target.value)}
            placeholder="Exact path…"
            className="mono"
            style={{ width: "100%", padding: "8px 11px", fontSize: "var(--fs-caption)" }}
          />
        </div>
        <Segmented options={STATUSES} value={status} onChange={setStatus} />
        {hasFilter && (
          <button onClick={clear} className="btn-ghost" style={{ fontSize: "var(--fs-caption)" }}>
            Clear
          </button>
        )}
      </div>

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
            {fmtNum(rows.length)} result{rows.length === 1 ? "" : "s"} loaded{query.hasNextPage ? "+" : ""}
          </span>
          {query.isFetching && !query.isFetchingNextPage && <span>Searching…</span>}
        </div>

        {types.length === 0 ? (
          <EmptyState title="Nothing to search" hint="Choose at least one kind of event above." />
        ) : query.isLoading ? (
          Array.from({ length: 8 }).map((_, i) => (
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
            title={hasFilter ? "No matches" : "No telemetry in this range"}
            hint={
              hasFilter
                ? "Try a broader query, a wider time range, or clear filters."
                : "Once your app reports events they’ll be searchable here."
            }
            action={
              hasFilter ? (
                <button onClick={clear} className="btn-ghost" style={{ fontSize: "var(--fs-caption)" }}>
                  Clear filters
                </button>
              ) : undefined
            }
          />
        ) : (
          rows.map((h) => (
            <Row
              key={h.id}
              h={h}
              onOpenTrace={
                h.traceId ? () => navigate(`/apps/${appId}/traces/${encodeURIComponent(h.traceId!)}`) : undefined
              }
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

interface TypeMeta {
  label: string;
  color: string;
  soft: string;
}

function typeMeta(t: string): TypeMeta {
  switch (t) {
    case "http":
      return { label: "HTTP", color: "var(--info-text)", soft: "var(--info-soft)" };
    case "exception":
      return { label: "EXC", color: "var(--err-text)", soft: "var(--err-soft)" };
    case "health":
      return { label: "HEALTH", color: "var(--ok-text)", soft: "var(--ok-soft)" };
    case "log":
      return { label: "LOG", color: "var(--text)", soft: "var(--surface-3)" };
    default:
      return { label: t.toUpperCase(), color: "var(--text-2)", soft: "var(--surface-3)" };
  }
}

// Headline for a hit, varying by event type.
function headline(h: SearchHit) {
  if (h.eventType === "http") {
    return (
      <>
        {h.method && (
          <span className="mono" style={{ fontWeight: "var(--fw-bold)", color: methodColor(h.method) }}>
            {h.method}{" "}
          </span>
        )}
        <span className="mono">{h.path ?? "—"}</span>
        {h.statusCode != null && (
          <span
            className="mono"
            style={{ marginLeft: 8, fontWeight: "var(--fw-bold)", color: statusColor(h.statusCode) }}
          >
            {h.statusCode}
          </span>
        )}
        {h.durationMs != null && (
          <span className="mono" style={{ marginLeft: 8, color: "var(--text-3)" }}>
            {fmtMs(h.durationMs)}
          </span>
        )}
      </>
    );
  }
  if (h.eventType === "exception") {
    return (
      <>
        <span className="mono" style={{ fontWeight: "var(--fw-bold)" }}>
          {h.exceptionType ?? "Exception"}
        </span>
        {h.exceptionMessage && <span style={{ color: "var(--text-2)" }}>: {h.exceptionMessage}</span>}
      </>
    );
  }
  if (h.eventType === "log") {
    return (
      <>
        <span className="mono" style={{ fontWeight: "var(--fw-bold)" }}>
          {h.level ?? "Log"}
        </span>
        {h.category && (
          <span className="mono" style={{ color: "var(--text-2)" }}>
            {" "}
            {h.category}
          </span>
        )}
      </>
    );
  }
  return (
    <span className="mono" style={{ color: "var(--text-2)" }}>
      {h.path ?? typeMeta(h.eventType).label}
    </span>
  );
}

function Row({ h, onOpenTrace }: { h: SearchHit; onOpenTrace?: () => void }) {
  const meta = typeMeta(h.eventType);
  // A hit with a trace is a button that opens it; one without is plain text.
  const Tag = onOpenTrace ? "button" : "div";
  return (
    <Tag
      {...(onOpenTrace ? { type: "button" as const, onClick: onOpenTrace } : {})}
      className={onOpenTrace ? "row-hover" : undefined}
      style={{
        width: "100%",
        border: "none",
        background: "none",
        color: "inherit",
        font: "inherit",
        textAlign: "left",
        display: "grid",
        gridTemplateColumns: "70px 1fr auto",
        gap: 12,
        alignItems: "start",
        padding: "11px 16px",
        borderBottom: "1px solid var(--border)",
        cursor: onOpenTrace ? "pointer" : "default",
      }}
    >
      <span style={{ display: "flex", flexDirection: "column", gap: 5, paddingTop: 1 }}>
        <Badge color={meta.color} soft={meta.soft} mono>
          {meta.label}
        </Badge>
        <span className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }} title={h.timestamp}>
          {fmtClock(h.timestamp)}
        </span>
      </span>

      <span style={{ minWidth: 0, display: "flex", flexDirection: "column", gap: 5 }}>
        <span
          style={{ fontSize: "var(--fs-caption)", whiteSpace: "nowrap", overflow: "hidden", textOverflow: "ellipsis" }}
        >
          {headline(h)}
        </span>
        {h.highlights.length > 0 && (
          <span style={{ display: "flex", flexDirection: "column", gap: 2 }}>
            {h.highlights.slice(0, 3).map((frag, i) => (
              <span
                key={i}
                className="mono"
                style={{
                  fontSize: "var(--fs-caption)",
                  color: "var(--text-3)",
                  whiteSpace: "nowrap",
                  overflow: "hidden",
                  textOverflow: "ellipsis",
                }}
                dangerouslySetInnerHTML={{ __html: renderHighlight(frag) }}
              />
            ))}
          </span>
        )}
      </span>

      <span style={{ display: "flex", alignItems: "center", gap: 6, flexWrap: "wrap", justifyContent: "flex-end" }}>
        {h.environment && <Badge mono>{h.environment}</Badge>}
        {h.release && (
          <Badge mono color="var(--accent-2)" soft="var(--accent-soft)">
            {h.release}
          </Badge>
        )}
        {h.traceId && (
          <span className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }} title={h.traceId}>
            {relTime(h.timestamp)}
          </span>
        )}
      </span>
    </Tag>
  );
}

// ES highlight fragments arrive as raw text with <em>…</em> around matches. The surrounding text can be
// arbitrary captured request/response content, so escape everything, then restore only the <em> markers
// as a themed bold span — never inject the fragment as-is (XSS).
function renderHighlight(fragment: string): string {
  const escaped = fragment.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");
  return escaped.replace(/&lt;em&gt;/g, '<b class="mq-hl">').replace(/&lt;\/em&gt;/g, "</b>");
}
