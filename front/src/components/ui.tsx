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

export function Skeleton({ height = 16, width = "100%", style }: { height?: number | string; width?: number | string; style?: CSSProperties }) {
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
        padding: "12px 16px",
        borderBottom: "1px solid var(--border)",
      }}
    >
      <span style={{ fontSize: 12.5, fontWeight: 600 }}>{title}</span>
      {right}
    </div>
  );
}

export function PageHeader({ title, subtitle, right }: { title: ReactNode; subtitle?: ReactNode; right?: ReactNode }) {
  return (
    <div style={{ display: "flex", alignItems: "flex-end", justifyContent: "space-between", marginBottom: 16, gap: 12 }}>
      <div>
        <h1 style={{ margin: 0, fontSize: 19, fontWeight: 700 }}>{title}</h1>
        {subtitle && <p style={{ margin: "5px 0 0", fontSize: 12.5, color: "var(--text-2)" }}>{subtitle}</p>}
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

export function Badge({ children, color = "var(--text-2)", soft = "var(--surface-3)", mono }: { children: ReactNode; color?: string; soft?: string; mono?: boolean }) {
  return (
    <span
      className={mono ? "mono" : undefined}
      style={{
        fontSize: 10.5,
        fontWeight: 600,
        padding: "2px 7px",
        borderRadius: 6,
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
      <div style={{ display: "inline-flex", marginBottom: 10, color: "var(--text-3)" }}>
        <Icon name="requests" size={32} strokeWidth={1.4} />
      </div>
      <div style={{ fontSize: 13, fontWeight: 600, color: "var(--text-2)" }}>{title}</div>
      {hint && <div style={{ fontSize: 12, color: "var(--text-3)", marginTop: 4 }}>{hint}</div>}
      {action && <div style={{ marginTop: 12 }}>{action}</div>}
    </div>
  );
}

export function ProblemBanner({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  const status = error instanceof ApiError ? error.status : undefined;
  const title = error instanceof ApiError ? error.title : "Something went wrong";
  const detail = error instanceof Error ? (error as ApiError).detail ?? error.message : String(error);
  return (
    <div
      style={{
        display: "flex",
        alignItems: "flex-start",
        gap: 12,
        padding: "14px 16px",
        border: "1px solid var(--err)",
        background: "var(--err-soft)",
        borderRadius: 11,
        color: "var(--text)",
      }}
    >
      <span style={{ color: "var(--err)", flex: "none", marginTop: 1 }}>
        <Icon name="exceptions" size={18} stroke="var(--err)" strokeWidth={2} />
      </span>
      <div style={{ flex: 1, minWidth: 0 }}>
        <div style={{ fontSize: 13, fontWeight: 600 }}>
          {status ? `${status} · ` : ""}
          {title}
        </div>
        {detail && <div style={{ fontSize: 12, color: "var(--text-2)", marginTop: 3 }}>{detail}</div>}
      </div>
      {onRetry && (
        <button className="btn btn-ghost" onClick={onRetry} style={{ flex: "none" }}>
          Retry
        </button>
      )}
    </div>
  );
}
