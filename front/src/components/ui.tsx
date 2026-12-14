// Small shared UI primitives used across pages.

import type { CSSProperties, ReactNode } from "react";
import { ApiError } from "../lib/api";
import { Icon } from "./Icon";

export function Spinner({ size = 18 }: { size?: number }) {
  return (
    <span
      style={{
        display: "inline-block",
        width: size,
        height: size,
        border: "2px solid var(--border-2)",
        borderTopColor: "var(--accent)",
        borderRadius: "50%",
        animation: "mq-spin .7s linear infinite",
      }}
    />
  );
}

export function Skeleton({
  height = 16,
  width = "100%",
  style,
}: {
  height?: number | string;
  width?: number | string;
  style?: CSSProperties;
}) {
  return <div className="mq-skel" style={{ height, width, ...style }} />;
}

export function Card({ children, style }: { children: ReactNode; style?: CSSProperties }) {
  return (
    <div className="card" style={style}>
      {children}
    </div>
  );
}

export function CardHeader({ title, right }: { title: ReactNode; right?: ReactNode }) {
  return (
    <div
      style={{
        display: "flex",
        alignItems: "center",
        justifyContent: "space-between",
        gap: 12,
        padding: "14px 20px",
        borderBottom: "1px solid var(--border)",
      }}
    >
      {/* body-sm-bold — the shared weight for card headers and pill labels */}
      <h2 style={{ margin: 0, fontSize: "var(--fs-sm)", fontWeight: "var(--fw-bold)", letterSpacing: "var(--ls-sm)" }}>
        {title}
      </h2>
      {right}
    </div>
  );
}

export function PageHeader({ title, subtitle, right }: { title: ReactNode; subtitle?: ReactNode; right?: ReactNode }) {
  return (
    <div
      style={{
        display: "flex",
        alignItems: "flex-end",
        justifyContent: "space-between",
        marginBottom: "var(--sp-xl)",
        gap: 12,
      }}
    >
      <div>
        {/* heading-md at the 500 display weight */}
        <h1 style={{ margin: 0, fontSize: "var(--fs-h2)", fontWeight: "var(--fw-medium)", lineHeight: "var(--lh-h2)" }}>
          {title}
        </h1>
        {subtitle && (
          <p
            style={{
              margin: "6px 0 0",
              fontSize: "var(--fs-sm)",
              letterSpacing: "var(--ls-sm)",
              color: "var(--text-2)",
            }}
          >
            {subtitle}
          </p>
        )}
      </div>
      {right}
    </div>
  );
}

export function StatusDot({ color, pulse, size = 8 }: { color: string; pulse?: boolean; size?: number }) {
  return (
    <span
      style={{
        width: size,
        height: size,
        borderRadius: "50%",
        background: color,
        flex: "none",
        animation: pulse ? "mq-pulse 2s infinite" : undefined,
      }}
    />
  );
}

// Badges are always pills at caption-bold — squared chips are not part of
// this design language.
export function Badge({
  children,
  color = "var(--text-2)",
  soft = "var(--surface-3)",
  mono,
}: {
  children: ReactNode;
  color?: string;
  soft?: string;
  mono?: boolean;
}) {
  return (
    <span
      className={mono ? "mono" : undefined}
      style={{
        display: "inline-flex",
        alignItems: "center",
        fontSize: "var(--fs-caption)",
        lineHeight: "var(--lh-caption)",
        fontWeight: "var(--fw-bold)",
        padding: "4px 10px",
        borderRadius: "var(--r-full)",
        background: soft,
        color,
        whiteSpace: "nowrap",
      }}
    >
      {children}
    </span>
  );
}

export function EmptyState({ title, hint, action }: { title: string; hint?: string; action?: ReactNode }) {
  return (
    <div style={{ padding: "48px 20px", textAlign: "center" }}>
      <div style={{ display: "inline-flex", marginBottom: 12, color: "var(--text-3)" }}>
        <Icon name="requests" size={32} strokeWidth={1.4} />
      </div>
      <div style={{ fontSize: "var(--fs-subtitle)", fontWeight: "var(--fw-bold)", color: "var(--text-2)" }}>
        {title}
      </div>
      {hint && (
        <div style={{ fontSize: "var(--fs-sm)", letterSpacing: "var(--ls-sm)", color: "var(--text-3)", marginTop: 6 }}>
          {hint}
        </div>
      )}
      {action && <div style={{ marginTop: "var(--sp-base)" }}>{action}</div>}
    </div>
  );
}

export function ProblemBanner({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  const status = error instanceof ApiError ? error.status : undefined;
  const title = error instanceof ApiError ? error.title : "Something went wrong";
  const detail = error instanceof Error ? ((error as ApiError).detail ?? error.message) : String(error);
  return (
    <div
      style={{
        display: "flex",
        alignItems: "flex-start",
        gap: 12,
        padding: "16px 20px",
        border: "1px solid var(--err)",
        background: "var(--err-soft)",
        borderRadius: "var(--r-xl)",
        color: "var(--text)",
      }}
    >
      <span style={{ color: "var(--err-text)", flex: "none", marginTop: 1 }}>
        <Icon name="exceptions" size={18} stroke="var(--err)" strokeWidth={2} />
      </span>
      <div style={{ flex: 1, minWidth: 0 }}>
        <div style={{ fontSize: "var(--fs-subtitle)", fontWeight: "var(--fw-bold)" }}>
          {status ? `${status} · ` : ""}
          {title}
        </div>
        {detail && (
          <div
            style={{ fontSize: "var(--fs-sm)", letterSpacing: "var(--ls-sm)", color: "var(--text-2)", marginTop: 4 }}
          >
            {detail}
          </div>
        )}
      </div>
      {onRetry && (
        <button className="btn btn-ghost" onClick={onRetry} style={{ flex: "none" }}>
          Retry
        </button>
      )}
    </div>
  );
}

export function Segmented({
  options,
  value,
  onChange,
  colorFor,
}: {
  options: string[];
  value: string;
  onChange: (v: string) => void;
  colorFor?: (v: string) => string;
}) {
  return (
    <div
      style={{
        display: "flex",
        gap: 2,
        background: "var(--surface-2)",
        border: "1px solid var(--border)",
        borderRadius: "var(--r-lg)",
        padding: 2,
      }}
    >
      {options.map((o) => {
        const active = value === o;
        return (
          <button
            key={o}
            onClick={() => onChange(o)}
            className="mono"
            style={{
              padding: "5px 9px",
              border: "none",
              borderRadius: "var(--r-md)",
              cursor: "pointer",
              font: "inherit",
              fontSize: "var(--fs-caption)",
              fontWeight: "var(--fw-bold)",
              background: active ? "var(--surface)" : "transparent",
              color: active ? (colorFor ? colorFor(o) : "var(--text)") : "var(--text-3)",
            }}
          >
            {o}
          </button>
        );
      })}
    </div>
  );
}
