import { useEffect, useMemo, useState } from "react";
import { useParams, useSearchParams } from "react-router-dom";
import { useHttpList, type HttpFilters, useExportUrl } from "../lib/hooks";
import { ExportMenu } from "../components/ExportMenu";
import { durColor, fmtClock, fmtMs, fmtNum, methodColor, statusColor } from "../lib/format";
import type { HttpListItem } from "../lib/types";
import { RequestDrawer } from "../components/RequestDrawer";
import { Icon, SearchIcon } from "../components/Icon";
import { Card, EmptyState, ProblemBanner, Segmented, Skeleton } from "../components/ui";

const METHODS = ["all", "GET", "POST", "PUT", "DELETE"];
const STATUSES = ["all", "2xx", "3xx", "4xx", "5xx"];
const GRID = "118px 64px 1fr 78px 96px 1fr 38px";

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
    <div style={{ padding: "18px 22px 40px" }}>
      <div style={{ marginBottom: 14 }}>
        <h1 style={{ margin: 0, fontSize: "var(--fs-subtitle)", fontWeight: "var(--fw-bold)" }}>HTTP requests</h1>
        <p style={{ margin: "4px 0 0", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
          {fmtNum(rows.length)} loaded{query.hasNextPage ? "+" : ""} · sorted by {sortCol} (loaded rows)
        </p>
      </div>

      <div style={{ display: "flex", alignItems: "center", gap: 8, flexWrap: "wrap", marginBottom: 12 }}>
        <div style={{ position: "relative", width: 260 }}>
          <SearchIcon style={{ position: "absolute", left: 10, top: "50%", transform: "translateY(-50%)" }} />
          <input
            value={pathInput}
            onChange={(e) => setPathInput(e.target.value)}
            placeholder="Filter by path…"
            className="mono"
            style={{ width: "100%", padding: "7px 10px 7px 31px", fontSize: "var(--fs-caption)" }}
          />
        </div>
        <input
          value={userInput}
          onChange={(e) => setUserInput(e.target.value)}
          placeholder="User id or email…"
          aria-label="Filter by user id or email"
          style={{ width: 170, padding: "7px 10px", fontSize: "var(--fs-caption)" }}
        />
        <input
          value={tagInput}
          onChange={(e) => setTagInput(e.target.value)}
          placeholder="Tag key:value…"
          aria-label="Filter by tag, as key:value"
          className="mono"
          style={{ width: 150, padding: "7px 10px", fontSize: "var(--fs-caption)" }}
        />
        {route && (
          <span
            className="mono"
            style={{
              display: "inline-flex",
              alignItems: "center",
              gap: 6,
              padding: "5px 6px 5px 10px",
              fontSize: "var(--fs-caption)",
              borderRadius: "var(--r-sm)",
              background: "var(--accent-soft)",
              color: "var(--accent-2)",
            }}
          >
            route {route}
            <button
              onClick={clearRoute}
              className="btn-ghost"
              aria-label="Remove the route filter"
              style={{ display: "inline-flex", padding: 2, color: "var(--accent-2)" }}
            >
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
          className="btn"
          style={{
            fontSize: "var(--fs-caption)",
            padding: "6px 10px",
            borderColor: slowOnly ? "var(--accent)" : "var(--border-2)",
            color: slowOnly ? "var(--accent-2)" : "var(--text-2)",
            background: slowOnly ? "var(--accent-soft)" : "var(--surface-2)",
          }}
        >
          Slow &gt; 1s
        </button>
        {hasFilter && (
          <button onClick={clearFilters} className="btn-ghost" style={{ fontSize: "var(--fs-caption)" }}>
            Clear
          </button>
        )}
        <div style={{ marginLeft: "auto" }}>
          <ExportMenu url={exportUrl} />
        </div>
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
            <div key={i} style={{ padding: "10px 14px", borderBottom: "1px solid var(--border)" }}>
              <Skeleton height={16} />
            </div>
          ))
        ) : query.error ? (
          <div style={{ padding: 16 }}>
            <ProblemBanner error={query.error} onRetry={() => query.refetch()} />
          </div>
        ) : sorted.length === 0 ? (
          <EmptyState
            title="No requests match your filters"
            action={
              hasFilter ? (
                <button onClick={clearFilters} className="btn-ghost" style={{ fontSize: "var(--fs-caption)" }}>
                  Clear filters
                </button>
              ) : undefined
            }
          />
        ) : (
          sorted.map((r) => <Row key={r.id} r={r} onOpen={() => openRow(r.id)} />)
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

      {drawerId && <RequestDrawer appId={appId} eventId={drawerId} onClose={closeDrawer} />}
    </div>
  );
}

function Row({ r, onOpen }: { r: HttpListItem; onOpen: () => void }) {
  return (
    <button
      onClick={onOpen}
      className="row-hover"
      style={{
        display: "grid",
        gridTemplateColumns: GRID,
        alignItems: "center",
        width: "100%",
        padding: "8px 14px",
        border: "none",
        borderBottom: "1px solid var(--border)",
        background: "none",
        color: "var(--text)",
        cursor: "pointer",
        textAlign: "left",
        font: "inherit",
      }}
    >
      <span className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
        {fmtClock(r.timestamp)}
      </span>
      <span
        className="mono"
        style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)", color: methodColor(r.method) }}
      >
        {r.method}
      </span>
      <span
        className="mono"
        style={{
          fontSize: "var(--fs-caption)",
          whiteSpace: "nowrap",
          overflow: "hidden",
          textOverflow: "ellipsis",
          paddingRight: 10,
        }}
      >
        {r.path}
      </span>
      <span
        className="mono"
        style={{
          display: "inline-flex",
          alignItems: "center",
          gap: 5,
          fontSize: "var(--fs-caption)",
          fontWeight: "var(--fw-bold)",
          color: statusColor(r.statusCode),
        }}
      >
        <span style={{ width: 6, height: 6, borderRadius: "50%", background: statusColor(r.statusCode) }} />
        {r.statusCode}
      </span>
      <span
        className="mono"
        style={{ fontSize: "var(--fs-caption)", color: durColor(r.durationMs), fontWeight: "var(--fw-medium)" }}
      >
        {fmtMs(r.durationMs)}
      </span>
      <span
        className="mono"
        style={{
          fontSize: "var(--fs-caption)",
          color: "var(--text-3)",
          whiteSpace: "nowrap",
          overflow: "hidden",
          textOverflow: "ellipsis",
        }}
      >
        {r.traceId}
      </span>
      <span style={{ textAlign: "right" }}>
        <Icon name="chevronRight" size={15} stroke="var(--text-3)" strokeWidth={2} />
      </span>
    </button>
  );
}

function SortBtn({ children, onClick }: { children: React.ReactNode; onClick: () => void }) {
  return (
    <button
      onClick={onClick}
      style={{
        textAlign: "left",
        background: "none",
        border: "none",
        color: "inherit",
        font: "inherit",
        fontSize: "var(--fs-caption)",
        fontWeight: "var(--fw-bold)",
        textTransform: "uppercase",
        letterSpacing: ".04em",
        cursor: "pointer",
        display: "flex",
        alignItems: "center",
        gap: 4,
      }}
    >
      {children}
    </button>
  );
}
