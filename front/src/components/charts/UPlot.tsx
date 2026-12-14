// A thin React wrapper around uPlot: the plot is created when the options change,
// fed new data in place, sized to its container and destroyed on unmount.

import { useEffect, useRef } from "react";
import uPlot from "uplot";
import "uplot/dist/uPlot.min.css";

export type PlotOptions = Omit<uPlot.Options, "width" | "height">;

interface UPlotProps {
  options: PlotOptions;
  data: uPlot.AlignedData;
  height: number;
  // The chart's text alternative (it is drawn on a canvas, which screen readers cannot read).
  label: string;
}

export function UPlot({ options, data, height, label }: UPlotProps) {
  const box = useRef<HTMLDivElement>(null);
  const plot = useRef<uPlot | null>(null);
  const latest = useRef(data);

  // Declared first so the plot below is created with the latest data.
  useEffect(() => {
    latest.current = data;
    plot.current?.setData(data);
  }, [data]);

  useEffect(() => {
    const el = box.current;
    if (!el) return;
    const u = new uPlot({ ...options, width: el.clientWidth || 600, height }, latest.current, el);
    plot.current = u;
    const resize = new ResizeObserver(() => {
      const width = el.clientWidth;
      if (width > 0 && width !== u.width) u.setSize({ width, height });
    });
    resize.observe(el);
    return () => {
      resize.disconnect();
      u.destroy();
      plot.current = null;
    };
  }, [options, height]);

  return <div ref={box} role="img" aria-label={label} style={{ width: "100%", height }} />;
}
