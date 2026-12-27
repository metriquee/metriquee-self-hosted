// Inline stroke icons (Lucide-style paths, lifted from the design mockup).

export const ICONS = {
  overview: "M3 3h7v7H3zM14 3h7v7h-7zM14 14h7v7h-7zM3 14h7v7H3z",
  requests: "M3 6h18M3 12h18M3 18h12",
  endpoints: "M5 5v6a4 4 0 0 0 4 4h7M13 11l4 4-4 4",
  exceptions: "M10.3 3.9 1.8 18a2 2 0 0 0 1.7 3h17a2 2 0 0 0 1.7-3L13.7 3.9a2 2 0 0 0-3.4 0zM12 9v4M12 17h.01",
  logs: "M4 5h16M4 9h10M4 13h16M4 17h8M4 21h12",
  search: "M11 4a7 7 0 1 0 0 14 7 7 0 0 0 0-14zM21 21l-4.35-4.35",
  bell: "M18 8a6 6 0 1 0-12 0c0 7-3 9-3 9h18s-3-2-3-9M13.7 21a2 2 0 0 1-3.4 0",
  history: "M3 3v5h5M3.05 13A9 9 0 1 0 6 5.3L3 8M12 7v5l4 2",
  metrics: "M3 12h4l3 8 4-16 3 8h4",
  health: "M3 12h4l2-4 3 8 2-5 1 1h6",
  apps: "M15 7a4 4 0 1 0 .001 8.001A4 4 0 0 0 15 7zM11 11l-8 8v2h2l1-1h2v-2h2",
  settings:
    "M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6zM4.5 12l-1.6 1.2 1.5 2.6 1.9-.6a6 6 0 0 0 1.4.8l.3 2h3l.3-2a6 6 0 0 0 1.4-.8l1.9.6 1.5-2.6L19.5 12l1.6-1.2-1.5-2.6-1.9.6a6 6 0 0 0-1.4-.8l-.3-2h-3l-.3 2a6 6 0 0 0-1.4.8l-1.9-.6L2.9 10.8 4.5 12z",
  chevronDown: "M6 9l6 6 6-6",
  chevronRight: "M9 6l6 6-6 6",
  chevronLeft: "M15 6l-6 6 6 6",
  close: "M6 6l12 12M18 6L6 18",
  menu: "M4 6h16M4 12h16M4 18h16",
  plus: "M12 5v14M5 12h14",
  arrowRight: "M5 12h14M13 6l6 6-6 6",
  copy: "M9 9h10v10H9zM5 15V5h10",
  check: "M20 6L9 17l-5-5",
  edit: "M12 20h9M16.5 3.5a2.1 2.1 0 0 1 3 3L7 19l-4 1 1-4z",
  trash: "M3 6h18M8 6V4h8v2M19 6l-1 14H6L5 6M10 11v6M14 11v6",
  moon: "M21 12.8A9 9 0 1 1 11.2 3a7 7 0 0 0 9.8 9.8z",
  sun: "M12 3v2M12 19v2M5 5l1.5 1.5M17.5 17.5L19 19M3 12h2M19 12h2M5 19l1.5-1.5M17.5 6.5L19 5M12 8a4 4 0 1 0 0 8 4 4 0 0 0 0-8z",
  refresh: "M21 2v6h-6M3 12a9 9 0 0 1 15-6.7L21 8M3 22v-6h6M21 12a9 9 0 0 1-15 6.7L3 16",
  logout: "M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4M16 17l5-5-5-5M21 12H9",
  plug: "M9 2v6M15 2v6M6 8h12v3a6 6 0 01-12 0zM12 17v5",
  shield: "M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z",
} as const;

export type IconName = keyof typeof ICONS;

interface IconProps {
  name: IconName;
  size?: number;
  stroke?: string;
  strokeWidth?: number;
  style?: React.CSSProperties;
}

// `stroke` is applied as CSS rather than as an SVG presentation attribute.
// Presentation attributes are not var()-substituted, so `stroke="var(--x)"`
// resolves to nothing and the icon renders unstroked (i.e. invisible).
export function Icon({ name, size = 16, stroke = "currentColor", strokeWidth = 1.8, style }: IconProps) {
  return (
    <svg
      width={size}
      height={size}
      viewBox="0 0 24 24"
      fill="none"
      strokeWidth={strokeWidth}
      strokeLinecap="round"
      strokeLinejoin="round"
      style={{ stroke, ...style }}
      aria-hidden
    >
      <path d={ICONS[name]} />
    </svg>
  );
}

export function SearchIcon({
  size = 15,
  stroke = "var(--text-3)",
  style,
}: {
  size?: number;
  stroke?: string;
  style?: React.CSSProperties;
}) {
  return (
    <svg
      width={size}
      height={size}
      viewBox="0 0 24 24"
      fill="none"
      strokeWidth={2}
      strokeLinecap="round"
      style={{ stroke, ...style }}
      aria-hidden
    >
      <circle cx="11" cy="11" r="7" />
      <path d="M21 21l-4-4" />
    </svg>
  );
}
