// One entry of a chart legend: a dot in the line's colour and the name in readable text.
// (The light theme's amber and green are too pale for small text, so only the dot carries the colour.)
export function LegendItem({ color, label }: { color: string; label: string }) {
  return (
    <span style={{ color: "var(--text-2)", whiteSpace: "nowrap" }}>
      <span aria-hidden="true" style={{ color }}>
        ●
      </span>{" "}
      {label}
    </span>
  );
}
