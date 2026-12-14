import { Fragment, useMemo, useState } from "react";
import { buildWaterfall } from "../lib/waterfall";
import { fmtDateTime, fmtMs } from "../lib/format";
import type { Span } from "../lib/types";
import { Card, CardHeader } from "./ui";

const KIND_COLORS: Record<string, string> = {
  server: "var(--accent)",
  client: "var(--info)",
  producer: "var(--warn)",
  consumer: "var(--warn)",
  internal: "var(--text-3)",
};

function barColor(span: Span) {
  return span.status === "error" ? "var(--err)" : (KIND_COLORS[span.kind] ?? "var(--text-3)");
}

// The trace's OpenTelemetry spans as a waterfall: one row per span, nested under its parent, with its bar on
// the trace's timeline. A row opens to show the span's attributes and events.
export function TraceWaterfall({ spans }: { spans: Span[] }) {
  const w = useMemo(() => buildWaterfall(spans), [spans]);
  const [open, setOpen] = useState<string | null>(null);
  const ticks = [0, 0.25, 0.5, 0.75, 1];

  return (
    <Card style={{ overflow: "hidden", marginBottom: 14 }}>
      <CardHeader
        title={`Spans · ${spans.length}`}
        right={
          <span style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
            {fmtMs(w.totalMs)}
            {w.services.length > 0 && ` · ${w.services.join(", ")}`}
            {w.errors > 0 && <span style={{ color: "var(--err-text)" }}> · {w.errors} failed</span>}
          </span>
        }
      />
      <div
        style={{
          display: "grid",
          gridTemplateColumns: "minmax(220px, 38%) 1fr 70px",
          fontSize: "var(--fs-caption)",
        }}
      >
        <div style={{ padding: "6px 16px", color: "var(--text-3)", borderBottom: "1px solid var(--border)" }}>Span</div>
        <div style={{ position: "relative", borderBottom: "1px solid var(--border)", color: "var(--text-3)" }}>
          {ticks.map((t) => (
            <span
              key={t}
              className="mono"
              style={{
                position: "absolute",
                top: 6,
                left: `${t * 100}%`,
                transform: t === 0 ? "none" : t === 1 ? "translateX(-100%)" : "translateX(-50%)",
                whiteSpace: "nowrap",
              }}
            >
              {t === 0 ? "0" : fmtMs(w.totalMs * t)}
            </span>
          ))}
        </div>
        <div style={{ borderBottom: "1px solid var(--border)" }} />

        {w.rows.map((row) => {
          const s = row.span;
          const isOpen = open === s.spanId;
          return (
            <Fragment key={s.spanId}>
              <button
                onClick={() => setOpen(isOpen ? null : s.spanId)}
                aria-expanded={isOpen}
                className="row-hover"
                title={s.name}
                style={{
                  display: "flex",
                  alignItems: "center",
                  gap: 6,
                  padding: `6px 8px 6px ${16 + row.depth * 14}px`,
                  border: "none",
                  borderBottom: "1px solid var(--border)",
                  background: isOpen ? "var(--surface-2)" : "none",
                  color: "var(--text)",
                  cursor: "pointer",
                  textAlign: "left",
                  font: "inherit",
                  minWidth: 0,
                }}
              >
                <span
                  style={{ width: 8, height: 8, borderRadius: 2, background: barColor(s), flex: "none" }}
                  aria-hidden
                />
                <span style={{ overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" }}>{s.name}</span>
                {s.service && (
                  <span style={{ color: "var(--text-3)", whiteSpace: "nowrap", flex: "none" }}>{s.service}</span>
                )}
              </button>
              <div
                style={{
                  position: "relative",
                  borderBottom: "1px solid var(--border)",
                  background: isOpen ? "var(--surface-2)" : undefined,
                }}
              >
                <div
                  title={`${s.kind} · starts at ${fmtMs(row.startMs)} · ${fmtMs(s.durationMs)}`}
                  style={{
                    position: "absolute",
                    top: "50%",
                    transform: "translateY(-50%)",
                    left: `${row.offset * 100}%`,
                    width: `${Math.min(row.width, 1 - row.offset) * 100}%`,
                    minWidth: 2,
                    height: 10,
                    borderRadius: 2,
                    background: barColor(s),
                    opacity: 0.85,
                  }}
                />
              </div>
              <div
                className="mono"
                style={{
                  padding: "6px 12px 6px 0",
                  textAlign: "right",
                  borderBottom: "1px solid var(--border)",
                  background: isOpen ? "var(--surface-2)" : undefined,
                  color: s.status === "error" ? "var(--err-text)" : "var(--text-2)",
                }}
              >
                {fmtMs(s.durationMs)}
              </div>
              {isOpen && <SpanDetail span={s} />}
            </Fragment>
          );
        })}
      </div>
    </Card>
  );
}

function SpanDetail({ span: s }: { span: Span }) {
  const facts: [string, string | null][] = [
    ["Kind", s.kind],
    ["Status", s.statusMessage ? `${s.status}: ${s.statusMessage}` : s.status],
    ["Service", s.service],
    ["Instrumentation", s.scope],
    ["Environment", s.environment],
    ["Release", s.release],
    ["Host", s.host],
    ["Start", fmtDateTime(s.start)],
    ["Span id", s.spanId],
    ["Parent", s.parentSpanId],
  ];
  const attributes = Object.entries(s.attributes ?? {}).sort(([a], [b]) => a.localeCompare(b));
  return (
    <div
      style={{
        gridColumn: "1 / -1",
        padding: "10px 16px 14px",
        background: "var(--surface-2)",
        borderBottom: "1px solid var(--border)",
      }}
    >
      <KeyValues rows={facts.filter((f): f is [string, string] => !!f[1])} />
      {attributes.length > 0 && (
        <>
          <div style={{ fontWeight: "var(--fw-bold)", margin: "10px 0 4px" }}>Attributes</div>
          <KeyValues rows={attributes} mono />
        </>
      )}
      {(s.events ?? []).length > 0 && (
        <>
          <div style={{ fontWeight: "var(--fw-bold)", margin: "10px 0 4px" }}>Events</div>
          {s.events!.map((e, i) => (
            <div key={i} style={{ marginBottom: 6 }}>
              <span className="mono" style={{ color: "var(--text-3)" }}>
                {fmtDateTime(e.timestamp)}
              </span>{" "}
              <span style={{ color: e.name === "exception" ? "var(--err-text)" : "var(--text)" }}>{e.name}</span>
              {e.attributes && <KeyValues rows={Object.entries(e.attributes)} mono />}
            </div>
          ))}
        </>
      )}
    </div>
  );
}

function KeyValues({ rows, mono }: { rows: [string, string][]; mono?: boolean }) {
  return (
    <div style={{ display: "grid", gridTemplateColumns: "minmax(120px, 220px) 1fr", gap: "2px 12px" }}>
      {rows.map(([k, v]) => (
        <Fragment key={k}>
          <span style={{ color: "var(--text-3)", overflowWrap: "anywhere" }}>{k}</span>
          <span
            className={mono ? "mono" : undefined}
            style={{ whiteSpace: "pre-wrap", overflowWrap: "anywhere", maxHeight: 160, overflow: "auto" }}
          >
            {v}
          </span>
        </Fragment>
      ))}
    </div>
  );
}
