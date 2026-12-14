// Small shared UI primitives used across pages.

import type { CSSProperties, ReactNode } from "react";
import { ApiError } from "../lib/api";
import { Icon } from "./Icon";
import { cx } from "../lib/cx";
import css from "./ui.module.css";

export function Spinner({ size = 18 }: { size?: number }) {
  return <span className={css.spinnerBox} style={{ width: size, height: size }} />;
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

export function Card({
  children,
  className,
  style,
}: {
  children: ReactNode;
  className?: string;
  style?: CSSProperties;
}) {
  return (
    <div className={className ? `card ${className}` : "card"} style={style}>
      {children}
    </div>
  );
}

export function CardHeader({ title, right }: { title: ReactNode; right?: ReactNode }) {
  return (
    <div className={css.cardHeaderRow}>
      {/* body-sm-bold — the shared weight for card headers and pill labels */}
      <h2 className={css.cardHeaderTitle}>{title}</h2>
      {right}
    </div>
  );
}

export function PageHeader({ title, subtitle, right }: { title: ReactNode; subtitle?: ReactNode; right?: ReactNode }) {
  return (
    <div className={css.pageHeaderRow}>
      <div>
        {/* heading-md at the 500 display weight */}
        <h1 className={css.pageHeaderTitle}>{title}</h1>
        {subtitle && <p className={css.pageHeaderSubtitle}>{subtitle}</p>}
      </div>
      {right}
    </div>
  );
}

export function StatusDot({ color, pulse, size = 8 }: { color: string; pulse?: boolean; size?: number }) {
  return (
    <span
      className={css.statusDotBox}
      style={{ width: size, height: size, background: color, animation: pulse ? "mq-pulse 2s infinite" : undefined }}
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
    <span className={cx(mono ? "mono" : undefined, css.badgeRow)} style={{ background: soft, color }}>
      {children}
    </span>
  );
}

export function EmptyState({ title, hint, action }: { title: string; hint?: string; action?: ReactNode }) {
  return (
    <div className={css.emptyStateBox}>
      <div className={css.emptyStateRow}>
        <Icon name="requests" size={32} strokeWidth={1.4} />
      </div>
      <div className={css.emptyStateTitle}>{title}</div>
      {hint && <div className={css.emptyStateHint}>{hint}</div>}
      {action && <div className={css.emptyStateAction}>{action}</div>}
    </div>
  );
}

export function ProblemBanner({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  const status = error instanceof ApiError ? error.status : undefined;
  const title = error instanceof ApiError ? error.title : "Something went wrong";
  const detail = error instanceof Error ? ((error as ApiError).detail ?? error.message) : String(error);
  return (
    <div className={css.problemBannerRow}>
      <span className={css.problemBannerText}>
        <Icon name="exceptions" size={18} stroke="var(--err)" strokeWidth={2} />
      </span>
      <div className={css.problemBannerBox}>
        <div className={css.problemBannerText2}>
          {status ? `${status} · ` : ""}
          {title}
        </div>
        {detail && <div className={css.problemBannerDetail}>{detail}</div>}
      </div>
      {onRetry && (
        <button className={`btn btn-ghost ${css.problemBannerRetry}`} onClick={onRetry}>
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
    <div className={css.segmentedRow}>
      {options.map((o) => {
        const active = value === o;
        return (
          <button
            key={o}
            onClick={() => onChange(o)}
            className={`mono ${css.segmentedO}`}
            style={{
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
