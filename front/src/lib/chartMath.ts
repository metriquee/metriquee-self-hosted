// Pure geometry and labels for the SVG charts (see components/Chart.tsx), kept apart so they can be tested.

// Axis and tooltip numbers: 1.2M, 35k, 120, 12, 1.5, 0.25.
export function niceNum(v: number): string {
  if (v >= 1000000) return (v / 1000000).toFixed(v % 1000000 === 0 ? 0 : 1) + "M";
  if (v >= 1000) return (v / 1000).toFixed(v % 1000 === 0 ? 0 : 1) + "k";
  if (v >= 100) return Math.round(v).toString();
  if (v >= 10) return v.toFixed(0);
  if (v >= 1) return v.toFixed(1);
  return v.toFixed(2);
}

export function pathOf(pts: number[][], smooth: boolean): string {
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
export function segments(y: (number | null)[], at: (i: number, v: number) => number[]): number[][][] {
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
export function segmentPath(run: number[][], smooth: boolean): string {
  return run.length === 1 ? `M${run[0][0] - 1.5},${run[0][1]} L${run[0][0] + 1.5},${run[0][1]}` : pathOf(run, smooth);
}
