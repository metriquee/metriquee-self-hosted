// A time-series chart: one or more lines over time, optionally filled, with a hover tooltip.
// Gaps (null values) break the line; a value with no neighbours is drawn as a dot.

import { useMemo } from "react";
import uPlot from "uplot";
import { useApp } from "../../lib/appContext";
import { describeSeries, isolatedPoints, niceNum, padLonePoint, withAlpha, xRange, yRange } from "../../lib/chartMath";
import { cssVar } from "../../lib/format";
import type { TimeSeries } from "../../lib/series";
import { ErrorBoundary } from "../ErrorBoundary";
import { UPlot, type PlotOptions } from "./UPlot";
import css from "./charts.module.css";

const FONT = '11px "IBM Plex Mono", monospace';
const hhmm = uPlot.fmtDate("{HH}:{mm}");
const dayMonth = uPlot.fmtDate("{MMM} {D}");
const fullTime = uPlot.fmtDate("{MMM} {D}, {HH}:{mm}");

interface TimeChartProps {
  data: TimeSeries;
  height: number;
  // What the chart shows, for its text alternative ("Requests per minute").
  title: string;
  unit?: string;
  // Fill the area under a single line.
  area?: boolean;
  // Start the value axis at 0 (off for values that go below it, like an error budget).
  min0?: boolean;
}

// A chart that fails to draw shows its own fallback; the rest of the page stays.
export function TimeChart(props: TimeChartProps) {
  return (
    <ErrorBoundary level="section" height={props.height}>
      <Chart {...props} />
    </ErrorBoundary>
  );
}

function Chart({ data, height, title, unit = "", area = false, min0 = true }: TimeChartProps) {
  const { theme } = useApp();
  const look = data.lines.map((l) => `${l.name}:${l.color}`).join("|");

  // The plot is rebuilt only when its look changes (theme, colours, unit), not on new data.
  const options = useMemo<PlotOptions>(
    () => chartOptions(data.lines, unit, area, min0),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [theme, look, unit, area, min0],
  );
  const aligned = useMemo<uPlot.AlignedData>(() => {
    const padded = padLonePoint(
      data.t,
      data.lines.map((l) => l.values),
    );
    return [padded.t, ...padded.lines];
  }, [data]);
  const label = describeSeries(title, data.lines, unit);

  const hasData = data.lines.some((l) => l.values.some((v) => v != null));
  if (!hasData)
    return (
      <div className={css.empty} style={{ height }} role="img" aria-label={label}>
        No data in this range
      </div>
    );
  return <UPlot options={options} data={aligned} height={height} label={label} />;
}

function chartOptions(
  lines: { name: string; color: string }[],
  unit: string,
  area: boolean,
  min0: boolean,
): PlotOptions {
  const grid = cssVar("--border");
  const text = cssVar("--text-3");
  const axis = { stroke: text, font: FONT, grid: { stroke: grid, width: 1 }, ticks: { show: false } };
  return {
    legend: { show: false },
    padding: [8, 8, 0, 0],
    cursor: { drag: { x: false, y: false, setScale: false }, points: { size: 7 } },
    select: { show: false, left: 0, top: 0, width: 0, height: 0 },
    scales: {
      x: { time: true, range: (_u, min, max) => xRange(min, max) },
      y: { range: (_u, min, max) => yRange(min, max, min0) },
    },
    axes: [
      {
        ...axis,
        space: 70,
        values: (_u, splits, _i, _space, incr) =>
          splits.map((s) => (incr >= 86400 ? dayMonth : hhmm)(new Date(s * 1000))),
      },
      { ...axis, size: 48, values: (_u, splits) => splits.map((v) => niceNum(v)) },
    ],
    series: [
      {},
      ...lines.map((l) => ({
        label: l.name,
        stroke: l.color,
        width: 1.8,
        fill: area && lines.length === 1 ? withAlpha(l.color, 0.15) : undefined,
        paths: uPlot.paths.spline?.(),
        spanGaps: false,
        points: {
          show: false,
          fill: l.color,
          size: 5,
          filter: (u: uPlot, si: number) => {
            const idx = isolatedPoints(u.data[si]);
            return idx.length ? idx : null;
          },
        },
      })),
    ],
    hooks: { init: [(u) => tooltip(u, unit)] },
  };
}

// An HTML tooltip that follows the cursor: the bucket's time, then each line's value.
function tooltip(u: uPlot, unit: string) {
  const tip = document.createElement("div");
  tip.className = css.tip;
  u.over.appendChild(tip);
  u.hooks.setCursor = [
    ...(u.hooks.setCursor ?? []),
    () => {
      const i = u.cursor.idx;
      const left = u.cursor.left ?? -1;
      if (i == null || left < 0) {
        tip.style.display = "none";
        return;
      }
      const time = document.createElement("div");
      time.className = css.tipTime;
      time.textContent = fullTime(new Date((u.data[0][i] as number) * 1000));
      const rows = u.series.slice(1).map((s, k) => {
        const v = u.data[k + 1][i];
        const row = document.createElement("div");
        row.className = css.tipRow;
        const swatch = document.createElement("span");
        swatch.className = css.tipSwatch;
        swatch.style.background = String(s.stroke instanceof Function ? s.stroke(u, k + 1) : s.stroke);
        const name = document.createElement("span");
        name.textContent = String(s.label ?? "");
        const value = document.createElement("span");
        value.className = css.tipValue;
        value.textContent = v == null ? "no data" : niceNum(v) + unit;
        row.append(swatch, name, value);
        return row;
      });
      tip.replaceChildren(time, ...rows);
      tip.style.display = "block";
      const flip = left > u.over.clientWidth / 2;
      tip.style.left = flip ? "" : `${left + 12}px`;
      tip.style.right = flip ? `${u.over.clientWidth - left + 12}px` : "";
      tip.style.top = `${Math.max(0, (u.cursor.top ?? 0) - 10)}px`;
    },
  ];
}
