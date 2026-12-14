import { useEffect, useMemo, useState } from "react";
import { useParams, useSearchParams } from "react-router-dom";
import { useHttpList, type HttpFilters, useExportUrl } from "../lib/hooks";
import { ExportMenu } from "../components/ExportMenu";
import { durColor, fmtClock, fmtMs, fmtNum, methodColor, statusColor } from "../lib/format";
import type { HttpListItem } from "../lib/types";
import { RequestDrawer } from "../components/RequestDrawer";
import { Icon, SearchIcon } from "../components/Icon";
import { Card, EmptyState, ProblemBanner, Segmented, Skeleton } from "../components/ui";
import css from "./RequestsPage.module.css";

const METHODS = ["all", "GET", "POST", "PUT", "DELETE"];
const STATUSES = ["all", "2xx", "3xx", "4xx", "5xx"];

type SortCol = "time" | "dur";

export function RequestsPage() {
  const { appId = "" } = useParams();
  const [searchParams, setSearchParams] = useSearchParams();
  const drawerId = searchParams.get("req");

  const [pathInput, setPathInput] = useState(searchParams.get("path") ?? "");
  const [pathFilter, setPathFilter] = useState(searchParams.get("path") ?? "");
  const [userInput, setUserInput] = useState(searchParams.get("user") ?? "");
  const [userFilter, setUserFilter] = useState(searchParams.get("user") ?? "");
  const [tagInput, setTagInput] = useState(searchParams.get("tag") ?? "");
  const [tagFilter, setTagFilter] = useState(searchParams.get("tag") ?? "");
  const route = searchParams.get("route") ?? "";
  const [method, setMethod] = useState(searchParams.get("method") ?? "all");
  const [status, setStatus] = useState("all");
  const [slowOnly, setSlowOnly] = useState(false);
  const [sortCol, setSortCol] = useState<SortCol>("time");
  const [sortDir, setSortDir] = useState<"asc" | "desc">("desc");

  // Debounce the path filter input.
  useEffect(() => {
    const t = setTimeout(() => setPathFilter(pathInput.trim()), 350);
    return () => clearTimeout(t);
  }, [pathInput]);
  useEffect(() => {
    const t = setTimeout(() => setUserFilter(userInput.trim()), 350);
    return () => clearTimeout(t);
  }, [userInput]);
  // A tag filter is sent only once it looks like key:value.
  useEffect(() => {
    const t = setTimeout(() => {
      const v = tagInput.trim();
      setTagFilter(v === "" || v.indexOf(":") > 0 ? v : "");
    }, 350);
    return () => clearTimeout(t);
  }, [tagInput]);

  const filters: HttpFilters = {
    path: pathFilter || undefined,
    route: route || undefined,
    method: method === "all" ? undefined : method,
    status: status === "all" ? undefined : status,
    minDuration: slowOnly ? 1000 : undefined,
    user: userFilter || undefined,
    tag: tagFilter || undefined,
  };

  const query = useHttpList(appId, filters);
  const exportUrl = useExportUrl("http", appId, filters);
  const rows = useMemo(() => query.data?.pages.flatMap((p) => p.items) ?? [], [query.data]);

  const sorted = useMemo(() => {
    const arr = [...rows];
    arr.sort((a, b) => {
      const av = sortCol === "time" ? new Date(a.timestamp).getTime() : a.durationMs;
      const bv = sortCol === "time" ? new Date(b.timestamp).getTime() : b.durationMs;
      return sortDir === "desc" ? bv - av : av - bv;
    });
    return arr;
  }, [rows, sortCol, sortDir]);

  const toggleSort = (col: SortCol) => {
    if (sortCol === col) setSortDir((d) => (d === "desc" ? "asc" : "desc"));
    else {
      setSortCol(col);
      setSortDir("desc");
    }
  };
  const arrow = (col: SortCol) => (sortCol === col ? (sortDir === "desc" ? "↓" : "↑") : "");

  const openRow = (id: string) =>
    setSearchParams(
      (p) => {
        p.set("req", id);
        return p;
      },
      { replace: false },
    );
  const closeDrawer = () =>
    setSearchParams(
      (p) => {
        p.delete("req");
        return p;
      },
      { replace: false },
    );

  const clearRoute = () =>
    setSearchParams(
      (p) => {
        p.delete("route");
        return p;
      },
      { replace: true },
    );
  const clearFilters = () => {
    clearRoute();
    setPathInput("");
    setUserInput("");
    setTagInput("");
    setMethod("all");
    setStatus("all");
    setSlowOnly(false);
  };
  const hasFilter =
    !!pathFilter || !!route || !!userFilter || !!tagFilter || method !== "all" || status !== "all" || slowOnly;

  return (
    <div className={css.box}>
      <div className={css.box2}>
        <h1 className={css.httpRequests}>HTTP requests</h1>
        <p className={css.text}>
          {fmtNum(rows.length)} loaded{query.hasNextPage ? "+" : ""} · sorted by {sortCol} (loaded rows)
        </p>
      </div>

      <div className={css.row}>
        <div className={css.box3}>
          <SearchIcon style={{ position: "absolute", left: 10, top: "50%", transform: "translateY(-50%)" }} />
          <input
            value={pathInput}
            onChange={(e) => setPathInput(e.target.value)}
            placeholder="Filter by path…"
            className={`mono ${css.input}`}
          />
        </div>
        <input
          value={userInput}
          onChange={(e) => setUserInput(e.target.value)}
          placeholder="User id or email…"
          aria-label="Filter by user id or email"
          className={css.input2}
        />
        <input
          value={tagInput}
          onChange={(e) => setTagInput(e.target.value)}
          placeholder="Tag key:value…"
          aria-label="Filter by tag, as key:value"
          className={`mono ${css.input3}`}
        />
        {route && (
          <span className={`mono ${css.row2}`}>
            route {route}
            <button onClick={clearRoute} className={`btn-ghost ${css.button}`} aria-label="Remove the route filter">
              <Icon name="close" size={12} strokeWidth={2.2} />
            </button>
          </span>
        )}
        <Segmented
          options={METHODS}
          value={method}
          onChange={setMethod}
          colorFor={(m) => (m === "all" ? "var(--text)" : methodColor(m))}
        />
        <Segmented options={STATUSES} value={status} onChange={setStatus} />
        <button
          onClick={() => setSlowOnly((s) => !s)}
          className={`btn ${css.slowGt1s}`}
          style={{
            borderColor: slowOnly ? "var(--accent)" : "var(--border-2)",
            color: slowOnly ? "var(--accent-2)" : "var(--text-2)",
            background: slowOnly ? "var(--accent-soft)" : "var(--surface-2)",
          }}
        >
          Slow &gt; 1s
        </button>
        {hasFilter && (
          <button onClick={clearFilters} className={`btn-ghost ${css.clear}`}>
            Clear
          </button>
        )}
        <div className={css.box4}>
          <ExportMenu url={exportUrl} />
        </div>
      </div>

      <Card className={css.table}>
        <div className={`mono ${css.grid} ${css.cols}`}>
          <SortBtn onClick={() => toggleSort("time")}>Time {arrow("time")}</SortBtn>
          <span>Method</span>
          <span>Path</span>
          <span>Status</span>
          <SortBtn onClick={() => toggleSort("dur")}>Latency {arrow("dur")}</SortBtn>
          <span>Trace</span>
          <span />
        </div>

        {query.isLoading ? (
          Array.from({ length: 10 }).map((_, i) => (
            <div key={i} className={css.box6}>
              <Skeleton height={16} />
            </div>
          ))
        ) : query.error ? (
          <div className={css.box7}>
            <ProblemBanner error={query.error} onRetry={() => query.refetch()} />
          </div>
        ) : sorted.length === 0 ? (
          <EmptyState
            title="No requests match your filters"
            action={
              hasFilter ? (
                <button onClick={clearFilters} className={`btn-ghost ${css.clear}`}>
                  Clear filters
                </button>
              ) : undefined
            }
          />
        ) : (
          sorted.map((r) => <Row key={r.id} r={r} onOpen={() => openRow(r.id)} />)
        )}

        {query.hasNextPage && (
          <div className={css.box8}>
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

      {drawerId && <RequestDrawer appId={appId} eventId={drawerId} onClose={closeDrawer} />}
    </div>
  );
}

function Row({ r, onOpen }: { r: HttpListItem; onOpen: () => void }) {
  return (
    <button onClick={onOpen} className={`row-hover ${css.rowButton} ${css.cols}`}>
      <span className={`mono ${css.rowTimestamp}`}>{fmtClock(r.timestamp)}</span>
      <span className={`mono ${css.rowMethod}`} style={{ color: methodColor(r.method) }}>
        {r.method}
      </span>
      <span className={`mono ${css.rowPath}`}>{r.path}</span>
      <span className={`mono ${css.rowRow}`} style={{ color: statusColor(r.statusCode) }}>
        <span className={css.rowBox} style={{ background: statusColor(r.statusCode) }} />
        {r.statusCode}
      </span>
      <span className={`mono ${css.rowDurationMs}`} style={{ color: durColor(r.durationMs) }}>
        {fmtMs(r.durationMs)}
      </span>
      <span className={`mono ${css.rowTraceId}`}>{r.traceId}</span>
      <span className={css.rowBox2}>
        <Icon name="chevronRight" size={15} stroke="var(--text-3)" strokeWidth={2} />
      </span>
    </button>
  );
}

function SortBtn({ children, onClick }: { children: React.ReactNode; onClick: () => void }) {
  return (
    <button onClick={onClick} className={css.sortBtnButton}>
      {children}
    </button>
  );
}
