// Chart — a typed React port of the mockup's dependency-free `chart.js` SVG engine.
// Same visuals (smooth lines, gradient area fills, crosshair + HTML tooltip), but
// driven by props and React lifecycle instead of a custom element. No chart deps.

import { useEffect, useRef } from "react";
import { cssVar } from "../lib/format";

const NS = "http://www.w3.org/2000/svg";

export type ChartKind = "sparkline" | "area" | "line" | "multiline" | "bar" | "hbar";

// A null value means "no data" for that point: lines break there instead of dropping to 0.
export interface ChartSeries {
  name?: string;
  color?: string;
  y: (number | null)[];
}

export interface ChartData {
  x?: string[];
  y?: (number | null)[];
  name?: string;
  series?: ChartSeries[];
  labels?: string[];
  values?: number[];
  colors?: string[];
  rows?: { label?: string; value: number; color?: string }[];
  min0?: boolean;
}

export interface ChartProps {
  kind: ChartKind;
  data: ChartData;
  height: number;
  /** Concrete accent color (hex/rgb) — resolve CSS vars before passing. */
  line?: string;
  unit?: string;
  theme: "dark" | "light";
  smooth?: boolean;
}

function el(tag: string, attrs?: Record<string, string | number>): SVGElement {
  const n = document.createElementNS(NS, tag);
  if (attrs) for (const k in attrs) n.setAttribute(k, String(attrs[k]));
  return n as SVGElement;
}

// Chart chrome. These are concrete colours rather than token references
// because they are written to SVG attributes, which are not var()-substituted.
// Values mirror the Meta hairline/steel/stone ramp in index.css.
function themeColors(theme: "dark" | "light") {
  if (theme === "light")
    return { grid: "#dee3e9", axis: "#8595a4", text: "#5d6c7b", surface: "#ffffff", crosshair: "#8595a4" };
  return { grid: "#1f2b32", axis: "#6d7f8d", text: "#8fa0ad", surface: "#131c21", crosshair: "#6d7f8d" };
}

function niceNum(v: number): string {
  if (v >= 1000000) return (v / 1000000).toFixed(v % 1000000 === 0 ? 0 : 1) + "M";
  if (v >= 1000) return (v / 1000).toFixed(v % 1000 === 0 ? 0 : 1) + "k";
  if (v >= 100) return Math.round(v).toString();
  if (v >= 10) return v.toFixed(0);
  if (v >= 1) return v.toFixed(1);
  return v.toFixed(2);
}

function pathOf(pts: number[][], smooth: boolean): string {
  if (!pts.length) return "";
  if (!smooth || pts.length < 3) return "M" + pts.map((p) => p[0] + "," + p[1]).join(" L");
  let d = "M" + pts[0][0] + "," + pts[0][1];
  for (let i = 0; i < pts.length - 1; i++) {
    const p0 = pts[i === 0 ? 0 : i - 1],
      p1 = pts[i],
      p2 = pts[i + 1],
      p3 = pts[i + 2] || p2;
    const t = 0.18;
    const c1x = p1[0] + (p2[0] - p0[0]) * t,
      c1y = p1[1] + (p2[1] - p0[1]) * t;
    const c2x = p2[0] - (p3[0] - p1[0]) * t,
      c2y = p2[1] - (p3[1] - p1[1]) * t;
    d += ` C${c1x},${c1y} ${c2x},${c2y} ${p2[0]},${p2[1]}`;
  }
  return d;
}

// Consecutive runs of points with a value: each is drawn as its own line, leaving gaps between them.
function segments(y: (number | null)[], at: (i: number, v: number) => number[]): number[][][] {
  const runs: number[][][] = [];
  let run: number[][] = [];
  y.forEach((v, i) => {
    if (v == null) {
      if (run.length) runs.push(run);
      run = [];
    } else run.push(at(i, v));
  });
  if (run.length) runs.push(run);
  return runs;
}

// A run of one point has no length: a short tick keeps it visible.
function segmentPath(run: number[][], smooth: boolean): string {
  return run.length === 1 ? `M${run[0][0] - 1.5},${run[0][1]} L${run[0][0] + 1.5},${run[0][1]}` : pathOf(run, smooth);
}

function text(x: number, y: number, anchor: string, fill: string, content: string): SVGElement {
  const tx = document.createElementNS(NS, "text");
  tx.setAttribute("x", String(x));
  tx.setAttribute("y", String(y));
  tx.setAttribute("text-anchor", anchor);
  tx.setAttribute("fill", fill);
  // Axis ticks sit just below the 12px caption floor: at chart density the
  // full caption size collides on a busy x-axis.
  tx.setAttribute("font-size", "11");
  tx.setAttribute("font-family", '"IBM Plex Mono", monospace');
  tx.textContent = content;
  return tx as SVGElement;
}

function drawSparkline(svg: SVGElement, W: number, H: number, data: ChartData, accent: string) {
  const y = data.y || [];
  const values = y.filter((v): v is number => v != null);
  if (!values.length) return;
  const min = Math.min(...values),
    max = Math.max(...values),
    rng = max - min || 1;
  const pad = 2;
  const runs = segments(y, (i, v) => [
    pad + (i / Math.max(1, y.length - 1)) * (W - pad * 2),
    H - pad - ((v - min) / rng) * (H - pad * 2),
  ]);
  const gid = "sg" + Math.random().toString(36).slice(2, 7);
  const grad = el("linearGradient", { id: gid, x1: 0, y1: 0, x2: 0, y2: 1 });
  grad.appendChild(el("stop", { offset: "0%", "stop-color": accent, "stop-opacity": "0.30" }));
  grad.appendChild(el("stop", { offset: "100%", "stop-color": accent, "stop-opacity": "0" }));
  const defs = el("defs");
  defs.appendChild(grad);
  svg.appendChild(defs);
  runs.forEach((pts) => {
    const line = segmentPath(pts, true);
    svg.appendChild(
      el("path", {
        d: line + ` L${pts[pts.length - 1][0]},${H} L${pts[0][0]},${H} Z`,
        fill: `url(#${gid})`,
        stroke: "none",
      }),
    );
    svg.appendChild(
      el("path", { d: line, fill: "none", stroke: accent, "stroke-width": "1.6", "stroke-linecap": "round", "stroke-linejoin": "round" }),
    );
  });
  const lastRun = runs[runs.length - 1];
  const last = lastRun[lastRun.length - 1];
  svg.appendChild(el("circle", { cx: last[0], cy: last[1], r: "2.2", fill: accent }));
}

function drawSeries(
  svg: SVGElement,
  tip: HTMLDivElement,
  W: number,
  H: number,
  data: ChartData,
  accent: string,
  kind: ChartKind,
  unit: string,
  smooth: boolean,
  theme: "dark" | "light",
) {
  const c = themeColors(theme);
  const x = data.x || [];
  let series = data.series;
  if (!series) series = [{ name: data.name || "", color: accent, y: data.y || [] }];
  const n = (series[0] && series[0].y.length) || 0;
  if (!n) return;
  const mL = 44,
    mR = 10,
    mT = 12,
    mB = 22;
  const pw = W - mL - mR,
    ph = H - mT - mB;
  let max = -Infinity,
    min = Infinity;
  series.forEach((s) => s.y.forEach((v) => { if (v == null) return; if (v > max) max = v; if (v < min) min = v; }));
  if (max === -Infinity) { max = 1; min = 0; } // no data anywhere: an empty, scaled grid
  if (data.min0 !== false) min = Math.min(min, 0);
  if (min === max) max = min + 1;
  const ticks = 4;
  const X = (i: number) => mL + (i / (n - 1)) * pw;
  const Y = (v: number) => mT + ph - ((v - min) / (max - min)) * ph;

  for (let t = 0; t <= ticks; t++) {
    const val = min + (t / ticks) * (max - min);
    const yy = Y(val);
    svg.appendChild(el("line", { x1: mL, y1: yy, x2: W - mR, y2: yy, stroke: c.grid, "stroke-width": "1" }));
    svg.appendChild(text(mL - 7, yy + 3, "end", c.axis, niceNum(val) + (unit && t === ticks ? unit : "")));
  }
  [0, Math.floor((n - 1) / 2), n - 1].forEach((i, k) => {
    if (!x[i]) return;
    const xx = X(i);
    svg.appendChild(
      text(k === 0 ? mL : k === 2 ? W - mR : xx, H - 6, k === 0 ? "start" : k === 2 ? "end" : "middle", c.axis, x[i]),
    );
  });

  if (kind === "area" && series.length === 1) {
    const gid = "ag" + Math.random().toString(36).slice(2, 7);
    const grad = el("linearGradient", { id: gid, x1: 0, y1: 0, x2: 0, y2: 1 });
    grad.appendChild(el("stop", { offset: "0%", "stop-color": accent, "stop-opacity": "0.28" }));
    grad.appendChild(el("stop", { offset: "100%", "stop-color": accent, "stop-opacity": "0" }));
    const defs = el("defs");
    defs.appendChild(grad);
    svg.appendChild(defs);
    segments(series[0].y, (i, v) => [X(i), Y(v)]).forEach((pts) => {
      const lp = segmentPath(pts, smooth);
      svg.appendChild(el("path", { d: lp + ` L${pts[pts.length - 1][0]},${mT + ph} L${pts[0][0]},${mT + ph} Z`, fill: `url(#${gid})`, stroke: "none" }));
    });
  }

  series.forEach((s) => {
    segments(s.y, (i, v) => [X(i), Y(v)]).forEach((pts) => {
      svg.appendChild(
        el("path", { d: segmentPath(pts, smooth), fill: "none", stroke: s.color || accent, "stroke-width": "1.8", "stroke-linecap": "round", "stroke-linejoin": "round" }),
      );
    });
  });

  const cross = el("line", { x1: 0, y1: mT, x2: 0, y2: mT + ph, stroke: c.crosshair, "stroke-width": "1", "stroke-dasharray": "3 3", opacity: "0" });
  svg.appendChild(cross);
  const dots = series.map((s) => {
    const d = el("circle", { r: "3.2", fill: c.surface, stroke: s.color || accent, "stroke-width": "2", opacity: "0" });
    svg.appendChild(d);
    return d;
  });
  const hit = el("rect", { x: mL, y: mT, width: pw, height: ph, fill: "transparent" });
  svg.appendChild(hit);

  hit.addEventListener("mousemove", (ev) => {
    const r = svg.getBoundingClientRect();
    const px = (ev as MouseEvent).clientX - r.left;
    let i = Math.round(((px - mL) / pw) * (n - 1));
    i = Math.max(0, Math.min(n - 1, i));
    cross.setAttribute("x1", String(X(i)));
    cross.setAttribute("x2", String(X(i)));
    cross.setAttribute("opacity", "1");
    dots.forEach((d, k) => {
      const v = series![k].y[i];
      d.setAttribute("cx", String(X(i)));
      d.setAttribute("cy", String(Y(v ?? min)));
      d.setAttribute("opacity", v == null ? "0" : "1");
    });
    const rows = series!
      .map(
        (s) =>
          `<span style="display:inline-block;width:7px;height:7px;border-radius:2px;background:${s.color || accent};margin-right:5px"></span>${s.name ? s.name + " " : ""}<b style="font-weight:600">${s.y[i] == null ? "no data" : niceNum(s.y[i]!) + unit}</b>`,
      )
      .join("<br>");
    tip.innerHTML = `<div style="color:${c.axis};margin-bottom:3px">${x[i] || ""}</div>${rows}`;
    tip.style.background = "#0a1317";
    tip.style.color = "#ffffff";
    tip.style.border = "1px solid " + (theme === "light" ? "#0a1317" : "#2d3b44");
    tip.style.left = X(i) + "px";
    tip.style.top = Y(Math.max(min, ...series!.map((s) => s.y[i] ?? min))) + "px";
    tip.style.opacity = "1";
  });
  hit.addEventListener("mouseleave", () => {
    cross.setAttribute("opacity", "0");
    dots.forEach((d) => d.setAttribute("opacity", "0"));
    tip.style.opacity = "0";
  });
}

function drawHbar(svg: SVGElement, W: number, H: number, data: ChartData) {
  const rows = data.rows || [];
  if (!rows.length) return;
  const max = Math.max(...rows.map((r) => r.value)) || 1;
  const rh = H / rows.length,
    bh = Math.min(14, rh * 0.5);
  rows.forEach((r, i) => {
    const y = i * rh + (rh - bh) / 2;
    const w = (r.value / max) * (W - 4);
    svg.appendChild(el("rect", { x: 0, y, width: Math.max(1, w), height: bh, rx: "4", fill: r.color || cssVar("--accent") }));
  });
}

function drawBar(svg: SVGElement, tip: HTMLDivElement, W: number, H: number, data: ChartData, accent: string, theme: "dark" | "light") {
  const c = themeColors(theme);
  const labels = data.labels || [],
    values = data.values || [],
    colors = data.colors || [];
  if (!values.length) return;
  const mL = 40,
    mR = 8,
    mT = 10,
    mB = 22;
  const pw = W - mL - mR,
    ph = H - mT - mB;
  const max = Math.max(...values) || 1;
  const ticks = 3;
  for (let t = 0; t <= ticks; t++) {
    const val = (t / ticks) * max,
      yy = mT + ph - (t / ticks) * ph;
    svg.appendChild(el("line", { x1: mL, y1: yy, x2: W - mR, y2: yy, stroke: c.grid }));
    svg.appendChild(text(mL - 6, yy + 3, "end", c.axis, niceNum(val)));
  }
  const gap = 0.32,
    bw = (pw / values.length) * (1 - gap);
  values.forEach((v, i) => {
    const x = mL + (pw / values.length) * (i + gap / 2),
      h = (v / max) * ph,
      y = mT + ph - h;
    const rect = el("rect", { x, y, width: bw, height: Math.max(1, h), rx: "2", fill: colors[i] || accent });
    (rect as SVGElement).addEventListener("mouseenter", () => {
      rect.setAttribute("opacity", "0.8");
      tip.innerHTML = `${labels[i] || ""} <b>${niceNum(v)}</b>`;
      tip.style.background = "#0b0f14";
      tip.style.color = "#e6edf3";
      tip.style.border = "none";
      tip.style.left = x + bw / 2 + "px";
      tip.style.top = y + "px";
      tip.style.opacity = "1";
    });
    (rect as SVGElement).addEventListener("mouseleave", () => {
      rect.setAttribute("opacity", "1");
      tip.style.opacity = "0";
    });
    svg.appendChild(rect);
    svg.appendChild(text(x + bw / 2, H - 7, "middle", c.axis, labels[i] || ""));
  });
}

export function Chart({ kind, data, height, line, unit = "", theme, smooth = true }: ChartProps) {
  const wrapRef = useRef<HTMLDivElement>(null);
  const tipRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    const wrap = wrapRef.current;
    const tip = tipRef.current;
    if (!wrap || !tip) return;

    // Resolved at draw time (and re-resolved on theme change) because SVG
    // attributes cannot take a var() reference.
    const accent = line || cssVar("--accent");

    const render = () => {
      const W = wrap.clientWidth || 600;
      const old = wrap.querySelector("svg");
      if (old) old.remove();
      const svg = el("svg", { width: W, height, viewBox: `0 0 ${W} ${height}` }) as SVGElement;
      svg.style.display = "block";
      svg.style.overflow = "visible";

      if (kind === "sparkline") drawSparkline(svg, W, height, data, accent);
      else if (kind === "bar") drawBar(svg, tip, W, height, data, accent, theme);
      else if (kind === "hbar") drawHbar(svg, W, height, data);
      else drawSeries(svg, tip, W, height, data, accent, kind, unit, smooth, theme);

      wrap.insertBefore(svg, tip);
    };

    render();
    const ro = new ResizeObserver(render);
    ro.observe(wrap);
    return () => ro.disconnect();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [kind, height, line, unit, theme, smooth, JSON.stringify(data)]);

  return (
    <div ref={wrapRef} style={{ position: "relative", width: "100%", height }}>
      <div
        ref={tipRef}
        style={{
          position: "absolute",
          pointerEvents: "none",
          opacity: 0,
          transition: "opacity .08s",
          font: '12px/1.33 "IBM Plex Mono", ui-monospace, monospace',
          padding: "8px 12px",
          borderRadius: "var(--r-lg)",
          whiteSpace: "nowrap",
          zIndex: 5,
          transform: "translate(-50%,-115%)",
          boxShadow: "0 6px 20px rgba(0,0,0,.35)",
        }}
      />
    </div>
  );
}
