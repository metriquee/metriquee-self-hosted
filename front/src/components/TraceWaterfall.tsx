import { Fragment, useMemo, useState } from "react";
import { buildWaterfall } from "../lib/waterfall";
import { fmtDateTime, fmtMs } from "../lib/format";
import type { Span } from "../lib/types";
import { Card, CardHeader } from "./ui";
import { cx } from "../lib/cx";
import css from "./TraceWaterfall.module.css";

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
    <Card className={css.box}>
      <CardHeader
        title={`Spans · ${spans.length}`}
        right={
          <span className={css.text}>
            {fmtMs(w.totalMs)}
            {w.services.length > 0 && ` · ${w.services.join(", ")}`}
            {w.errors > 0 && <span className={css.text2}> · {w.errors} failed</span>}
          </span>
        }
      />
      <div className={css.grid}>
        <div className={css.span}>Span</div>
        <div className={css.text3}>
          {ticks.map((t) => (
            <span
              key={t}
              className={`mono ${css.box2}`}
              style={{
                left: `${t * 100}%`,
                transform: t === 0 ? "none" : t === 1 ? "translateX(-100%)" : "translateX(-50%)",
              }}
            >
              {t === 0 ? "0" : fmtMs(w.totalMs * t)}
            </span>
          ))}
        </div>
        <div className={css.box3} />

        {w.rows.map((row) => {
          const s = row.span;
          const isOpen = open === s.spanId;
          return (
            <Fragment key={s.spanId}>
              <button
                onClick={() => setOpen(isOpen ? null : s.spanId)}
                aria-expanded={isOpen}
                className={`row-hover ${css.button}`}
                title={s.name}
                style={{
                  padding: `6px 8px 6px ${16 + row.depth * 14}px`,
                  background: isOpen ? "var(--surface-2)" : "none",
                }}
              >
                <span className={css.box4} style={{ background: barColor(s) }} aria-hidden />
                <span className={css.name}>{s.name}</span>
                {s.service && <span className={css.service}>{s.service}</span>}
              </button>
              <div className={css.box5} style={{ background: isOpen ? "var(--surface-2)" : undefined }}>
                <div
                  title={`${s.kind} · starts at ${fmtMs(row.startMs)} · ${fmtMs(s.durationMs)}`}
                  className={css.box6}
                  style={{
                    left: `${row.offset * 100}%`,
                    width: `${Math.min(row.width, 1 - row.offset) * 100}%`,
                    background: barColor(s),
                  }}
                />
              </div>
              <div
                className={`mono ${css.durationMs}`}
                style={{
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
    <div className={css.spanDetailBox}>
      <KeyValues rows={facts.filter((f): f is [string, string] => !!f[1])} />
      {attributes.length > 0 && (
        <>
          <div className={css.spanDetailAttributes}>Attributes</div>
          <KeyValues rows={attributes} mono />
        </>
      )}
      {(s.events ?? []).length > 0 && (
        <>
          <div className={css.spanDetailAttributes}>Events</div>
          {s.events!.map((e, i) => (
            <div key={i} className={css.spanDetailBox2}>
              <span className={`mono ${css.spanDetailTimestamp}`}>{fmtDateTime(e.timestamp)}</span>{" "}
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
    <div className={css.keyValuesGrid}>
      {rows.map(([k, v]) => (
        <Fragment key={k}>
          <span className={css.keyValuesK}>{k}</span>
          <span className={cx(mono ? "mono" : undefined, css.keyValuesV)}>{v}</span>
        </Fragment>
      ))}
    </div>
  );
}
