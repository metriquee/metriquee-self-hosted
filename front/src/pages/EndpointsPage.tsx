import { useMemo, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { useApp } from "../lib/appContext";
import { useEndpoints } from "../lib/hooks";
import { rangePreset } from "../lib/time";
import { fmtBytes, fmtMs, fmtNum, fmtPct, fmtRps, methodColor } from "../lib/format";
import type { EndpointAggregate } from "../lib/types";
import { Icon } from "../components/Icon";
import { Card, EmptyState, ProblemBanner, Skeleton } from "../components/ui";

const GRID = "minmax(180px,1fr) 84px 70px 64px 64px 60px 60px 66px 80px 90px";
type SortCol = "count" | "rps" | "pct4xx" | "pct5xx" | "p50" | "p95" | "p99" | "size";

export function EndpointsPage() {
  const { appId = "" } = useParams();
  const navigate = useNavigate();
  const { range } = useApp();
  const { data, isLoading, error, refetch } = useEndpoints(appId);

  const [sortCol, setSortCol] = useState<SortCol>("count");
  const [dir, setDir] = useState<"asc" | "desc">("desc");

  const sorted = useMemo(() => {
    const arr = [...(data ?? [])];
    const val = (e: EndpointAggregate) =>
      sortCol === "count"
        ? e.count
        : sortCol === "rps"
          ? (e.activeRps ?? -1)
          : sortCol === "pct4xx"
            ? e.clientErrorPct
            : sortCol === "pct5xx"
              ? e.serverErrorPct
              : sortCol === "size"
                ? (e.avgResponseBytes ?? -1)
                : e.latencyMs[sortCol];
    arr.sort((a, b) => (dir === "desc" ? val(b) - val(a) : val(a) - val(b)));
    return arr;
  }, [data, sortCol, dir]);

  const maxCount = Math.max(1, ...(data ?? []).map((e) => e.count));

  const toggle = (c: SortCol) => {
    if (sortCol === c) setDir((d) => (d === "desc" ? "asc" : "desc"));
    else {
      setSortCol(c);
      setDir("desc");
    }
  };
  const arrow = (c: SortCol) => (sortCol === c ? (dir === "desc" ? "↓" : "↑") : "");

  const drill = (e: EndpointAggregate) => {
    navigate(`/apps/${appId}/requests?route=${encodeURIComponent(e.route)}&method=${e.method}`);
  };

  return (
    <div style={{ padding: "18px 22px 40px" }}>
      <div style={{ marginBottom: 14 }}>
        <h1 style={{ margin: 0, fontSize: "var(--fs-subtitle)", fontWeight: "var(--fw-bold)" }}>Endpoints</h1>
        <p style={{ margin: "4px 0 0", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
          Aggregated by route template · {rangePreset(range).longLabel}
        </p>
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
          <span>Route</span>
          <HeadSort align="right" onClick={() => toggle("count")}>
            Requests {arrow("count")}
          </HeadSort>
          <HeadSort align="right" onClick={() => toggle("rps")}>
            Avg RPS {arrow("rps")}
          </HeadSort>
          <HeadSort align="right" onClick={() => toggle("pct4xx")}>
            4xx % {arrow("pct4xx")}
          </HeadSort>
          <HeadSort align="right" onClick={() => toggle("pct5xx")}>
            5xx % {arrow("pct5xx")}
          </HeadSort>
          <HeadSort align="right" onClick={() => toggle("p50")}>
            p50 {arrow("p50")}
          </HeadSort>
          <HeadSort align="right" onClick={() => toggle("p95")}>
            p95 {arrow("p95")}
          </HeadSort>
          <HeadSort align="right" onClick={() => toggle("p99")}>
            p99 {arrow("p99")}
          </HeadSort>
          <HeadSort align="right" onClick={() => toggle("size")}>
            Avg size {arrow("size")}
          </HeadSort>
          <span style={{ textAlign: "right" }}>Volume</span>
        </div>

        {isLoading ? (
          Array.from({ length: 8 }).map((_, i) => (
            <div key={i} style={{ padding: "11px 16px", borderBottom: "1px solid var(--border)" }}>
              <Skeleton height={16} />
            </div>
          ))
        ) : error ? (
          <div style={{ padding: 16 }}>
            <ProblemBanner error={error} onRetry={() => refetch()} />
          </div>
        ) : sorted.length === 0 ? (
          <EmptyState title="No endpoint activity in this range" />
        ) : (
          sorted.map((e) => (
            <button
              key={`${e.method} ${e.route}`}
              onClick={() => drill(e)}
              className="row-hover"
              style={{
                display: "grid",
                gridTemplateColumns: GRID,
                alignItems: "center",
                width: "100%",
                padding: "11px 16px",
                border: "none",
                borderBottom: "1px solid var(--border)",
                background: "none",
                color: "var(--text)",
                cursor: "pointer",
                textAlign: "left",
                font: "inherit",
              }}
            >
              <span style={{ display: "flex", alignItems: "center", gap: 9, minWidth: 0 }}>
                <span
                  className="mono"
                  style={{
                    fontSize: "var(--fs-caption)",
                    fontWeight: "var(--fw-bold)",
                    padding: "2px 6px",
                    borderRadius: "var(--r-sm)",
                    background: "var(--surface-3)",
                    color: methodColor(e.method),
                    flex: "none",
                  }}
                >
                  {e.method}
                </span>
                <span
                  className="mono"
                  style={{
                    fontSize: "var(--fs-caption)",
                    whiteSpace: "nowrap",
                    overflow: "hidden",
                    textOverflow: "ellipsis",
                  }}
                >
                  {e.route}
                </span>
              </span>
              <span
                className="mono"
                style={{ textAlign: "right", fontSize: "var(--fs-caption)", fontWeight: "var(--fw-medium)" }}
              >
                {fmtNum(e.count)}
              </span>
              <span
                className="mono"
                title="Requests per second, averaged over the minutes that had requests"
                style={{ textAlign: "right", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}
              >
                {fmtRps(e.activeRps)}
              </span>
              <span
                className="mono"
                title="Share of requests answered with 4xx"
                style={{
                  textAlign: "right",
                  fontSize: "var(--fs-caption)",
                  fontWeight: "var(--fw-bold)",
                  color: e.clientErrorPct > 0 ? "var(--warn-text)" : "var(--text-3)",
                }}
              >
                {fmtPct(e.clientErrorPct)}
              </span>
              <span
                className="mono"
                title="Share of requests answered with 5xx"
                style={{
                  textAlign: "right",
                  fontSize: "var(--fs-caption)",
                  fontWeight: "var(--fw-bold)",
                  color: e.serverErrorPct > 0 ? "var(--err-text)" : "var(--text-3)",
                }}
              >
                {fmtPct(e.serverErrorPct)}
              </span>
              <span
                className="mono"
                style={{ textAlign: "right", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}
              >
                {fmtMs(e.latencyMs.p50)}
              </span>
              <span
                className="mono"
                style={{
                  textAlign: "right",
                  fontSize: "var(--fs-caption)",
                  color: e.latencyMs.p95 > 500 ? "var(--warn-text)" : "var(--text-2)",
                }}
              >
                {fmtMs(e.latencyMs.p95)}
              </span>
              <span
                className="mono"
                style={{
                  textAlign: "right",
                  fontSize: "var(--fs-caption)",
                  color: e.latencyMs.p99 > 1000 ? "var(--err-text)" : "var(--text-2)",
                }}
              >
                {fmtMs(e.latencyMs.p99)}
              </span>
              <span
                className="mono"
                title="Average response body size"
                style={{ textAlign: "right", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}
              >
                {e.avgResponseBytes != null ? fmtBytes(Math.round(e.avgResponseBytes)) : "—"}
              </span>
              <span style={{ paddingLeft: 14, height: 22, display: "flex", alignItems: "center", gap: 6 }}>
                <span
                  style={{
                    flex: 1,
                    height: 8,
                    background: "var(--surface-3)",
                    borderRadius: "var(--r-sm)",
                    overflow: "hidden",
                  }}
                >
                  <span
                    style={{
                      display: "block",
                      height: "100%",
                      width: `${Math.max(2, (e.count / maxCount) * 100)}%`,
                      background: methodColor(e.method),
                      borderRadius: "var(--r-sm)",
                    }}
                  />
                </span>
                <Icon name="chevronRight" size={14} stroke="var(--text-3)" strokeWidth={2} style={{ flex: "none" }} />
              </span>
            </button>
          ))
        )}
      </Card>
    </div>
  );
}

function HeadSort({ children, onClick, align }: { children: React.ReactNode; onClick: () => void; align?: "right" }) {
  return (
    <button
      onClick={onClick}
      style={{
        textAlign: align ?? "left",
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
        justifyContent: align === "right" ? "flex-end" : "flex-start",
        gap: 3,
      }}
    >
      {children}
    </button>
  );
}
