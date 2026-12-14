import { useMemo, useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { useApp } from "../lib/appContext";
import { useEndpoints } from "../lib/hooks";
import { rangePreset } from "../lib/time";
import { fmtBytes, fmtMs, fmtNum, fmtPct, fmtRps, methodColor } from "../lib/format";
import type { EndpointAggregate } from "../lib/types";
import { Icon } from "../components/Icon";
import { Card, EmptyState, ProblemBanner, Skeleton } from "../components/ui";
import css from "./EndpointsPage.module.css";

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
    <div className={css.box}>
      <div className={css.box2}>
        <h1 className={css.endpoints}>Endpoints</h1>
        <p className={css.text}>Aggregated by route template · {rangePreset(range).longLabel}</p>
      </div>

      <Card className={css.table}>
        <div className={`mono ${css.grid} ${css.cols}`}>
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
          <span className={css.volume}>Volume</span>
        </div>

        {isLoading ? (
          Array.from({ length: 8 }).map((_, i) => (
            <div key={i} className={css.box4}>
              <Skeleton height={16} />
            </div>
          ))
        ) : error ? (
          <div className={css.box5}>
            <ProblemBanner error={error} onRetry={() => refetch()} />
          </div>
        ) : sorted.length === 0 ? (
          <EmptyState title="No endpoint activity in this range" />
        ) : (
          sorted.map((e) => (
            <button
              key={`${e.method} ${e.route}`}
              onClick={() => drill(e)}
              className={`row-hover ${css.button} ${css.cols}`}
            >
              <span className={css.row}>
                <span className={`mono ${css.method}`} style={{ color: methodColor(e.method) }}>
                  {e.method}
                </span>
                <span className={`mono ${css.route}`}>{e.route}</span>
              </span>
              <span className={`mono ${css.count}`}>{fmtNum(e.count)}</span>
              <span
                className={`mono ${css.activeRps}`}
                title="Requests per second, averaged over the minutes that had requests"
              >
                {fmtRps(e.activeRps)}
              </span>
              <span
                className={`mono ${css.clientErrorPct}`}
                title="Share of requests answered with 4xx"
                style={{ color: e.clientErrorPct > 0 ? "var(--warn-text)" : "var(--text-3)" }}
              >
                {fmtPct(e.clientErrorPct)}
              </span>
              <span
                className={`mono ${css.clientErrorPct}`}
                title="Share of requests answered with 5xx"
                style={{ color: e.serverErrorPct > 0 ? "var(--err-text)" : "var(--text-3)" }}
              >
                {fmtPct(e.serverErrorPct)}
              </span>
              <span className={`mono ${css.activeRps}`}>{fmtMs(e.latencyMs.p50)}</span>
              <span
                className={`mono ${css.p95}`}
                style={{ color: e.latencyMs.p95 > 500 ? "var(--warn-text)" : "var(--text-2)" }}
              >
                {fmtMs(e.latencyMs.p95)}
              </span>
              <span
                className={`mono ${css.p95}`}
                style={{ color: e.latencyMs.p99 > 1000 ? "var(--err-text)" : "var(--text-2)" }}
              >
                {fmtMs(e.latencyMs.p99)}
              </span>
              <span className={`mono ${css.activeRps}`} title="Average response body size">
                {e.avgResponseBytes != null ? fmtBytes(Math.round(e.avgResponseBytes)) : "—"}
              </span>
              <span className={css.row2}>
                <span className={css.box6}>
                  <span
                    className={css.box7}
                    style={{ width: `${Math.max(2, (e.count / maxCount) * 100)}%`, background: methodColor(e.method) }}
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
      className={css.headSortButton}
      style={{ textAlign: align ?? "left", justifyContent: align === "right" ? "flex-end" : "flex-start" }}
    >
      {children}
    </button>
  );
}
