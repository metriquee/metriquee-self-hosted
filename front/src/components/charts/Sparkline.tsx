// A small trend line under a KPI: no axes, no tooltip, just the shape of the range.

import { useMemo } from "react";
import uPlot from "uplot";
import { useApp } from "../../lib/appContext";
import { isolatedPoints, withAlpha } from "../../lib/chartMath";
import { ErrorBoundary } from "../ErrorBoundary";
import { UPlot, type PlotOptions } from "./UPlot";

interface SparklineProps {
  values: (number | null)[];
  color: string;
  height: number;
  label: string;
}

export function Sparkline(props: SparklineProps) {
  return (
    <ErrorBoundary level="quiet" height={props.height}>
      <Line {...props} />
    </ErrorBoundary>
  );
}

function Line({ values, color, height, label }: SparklineProps) {
  const { theme } = useApp();
  const options = useMemo<PlotOptions>(
    () => ({
      legend: { show: false },
      cursor: { show: false },
      select: { show: false, left: 0, top: 0, width: 0, height: 0 },
      padding: [3, 0, 3, 0],
      axes: [{ show: false }, { show: false }],
      scales: {
        x: { time: false },
        y: {
          range: (_u, min, max) =>
            min == null || max == null ? [0, 1] : min === max ? [min - 1, max + 1] : [min, max],
        },
      },
      series: [
        {},
        {
          stroke: color,
          width: 1.5,
          fill: withAlpha(color, 0.15),
          paths: uPlot.paths.spline?.(),
          spanGaps: false,
          points: {
            show: false,
            fill: color,
            size: 4,
            filter: (u: uPlot, si: number) => {
              const idx = isolatedPoints(u.data[si]);
              return idx.length ? idx : null;
            },
          },
        },
      ],
    }),
    // The theme is a dependency because the colour passed in is resolved for it.
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [color, theme],
  );
  const data = useMemo<uPlot.AlignedData>(() => [values.map((_, i) => i), values], [values]);
  return <UPlot options={options} data={data} height={height} label={label} />;
}
