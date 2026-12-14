import { useState } from "react";
import { useNavigate } from "react-router-dom";
import { useHttpDetail, useTrace } from "../lib/hooks";
import { fmtBytes, fmtClock, fmtMs, fmtNum, methodColor, statusColor, userLabel } from "../lib/format";
import type { BodyStatus } from "../lib/types";
import { Dialog } from "./Dialog";
import { Icon } from "./Icon";
import { ProblemBanner, Spinner } from "./ui";
import css from "./RequestDrawer.module.css";

function prettyBody(body: string | null): { text: string; type: string } | null {
  if (body == null) return null;
  try {
    return { text: JSON.stringify(JSON.parse(body), null, 2), type: "json" };
  } catch {
    return { text: body, type: "text" };
  }
}

function CopyButton({ text, label = "Copy" }: { text: string; label?: string }) {
  const [copied, setCopied] = useState(false);
  const copy = () => {
    navigator.clipboard?.writeText(text).catch(() => {});
    setCopied(true);
    setTimeout(() => setCopied(false), 1300);
  };
  return (
    <button
      onClick={copy}
      className={`btn-ghost ${css.copyButtonButton}`}
      style={{ color: copied ? "var(--ok-text)" : "var(--accent-2)" }}
    >
      <Icon name={copied ? "check" : "copy"} size={13} strokeWidth={2} />
      {copied ? "Copied" : label}
    </button>
  );
}

export function RequestDrawer({ appId, eventId, onClose }: { appId: string; eventId: string; onClose: () => void }) {
  const navigate = useNavigate();
  const { data, isLoading, error, refetch } = useHttpDetail(appId, eventId);
  const trace = useTrace(appId, data?.traceId ?? "");
  const correlatedEx = trace.data?.exceptions[0];

  const reqBody = prettyBody(data?.requestBody ?? null);
  const resBody = prettyBody(data?.responseBody ?? null);
  const reqNote = bodyNote(data?.requestBodyStatus, data?.requestContentType, data?.requestSizeBytes);
  const resNote = bodyNote(data?.responseBodyStatus, data?.responseContentType, data?.responseSizeBytes);

  return (
    <Dialog
      drawer
      width={560}
      onClose={onClose}
      title={
        <span className={css.row}>
          {data && (
            <span className={`mono ${css.method}`} style={{ color: methodColor(data.method) }}>
              {data.method}
            </span>
          )}
          <span className={`mono ${css.text}`}>{data?.path ?? "Loading…"}</span>
        </span>
      }
    >
      <div className={css.box}>
        {isLoading ? (
          <div className={css.row2}>
            <Spinner size={24} />
          </div>
        ) : error ? (
          <ProblemBanner error={error} onRetry={() => refetch()} />
        ) : data ? (
          <>
            <div className={css.grid}>
              <Stat label="Status" value={String(data.statusCode)} color={statusColor(data.statusCode)} />
              <Stat
                label="Duration"
                value={fmtMs(data.durationMs)}
                color={data.durationMs > 1000 ? "var(--err-text)" : "var(--text)"}
              />
              <Stat label="Time" value={fmtClock(data.timestamp)} small />
            </div>

            {(data.environment || data.release || data.host) && (
              <div className={css.row3}>
                {data.environment && <MetaChip label="env" value={data.environment} />}
                {data.release && <MetaChip label="release" value={data.release} />}
                {data.host && <MetaChip label="host" value={data.host} />}
              </div>
            )}

            {(userLabel(data.user) || data.tags || data.weight) && (
              <div className={css.row3}>
                {userLabel(data.user) && <MetaChip label="user" value={userLabel(data.user)!} />}
                {Object.entries(data.tags ?? {}).map(([k, v]) => (
                  <MetaChip key={k} label={k} value={v} />
                ))}
                {data.weight && <MetaChip label="sampled" value={`counts as ${fmtNum(data.weight)}`} />}
              </div>
            )}

            {correlatedEx && (
              <button onClick={() => navigate(`/apps/${appId}/exceptions`)} className={css.button}>
                <Icon name="exceptions" size={18} stroke="var(--err)" strokeWidth={2} style={{ flex: "none" }} />
                <span className={css.box2}>
                  <span className={css.text2}>This request threw an unhandled exception</span>
                  <span className={`mono ${css.type}`}>{correlatedEx.type}</span>
                </span>
                <Icon name="chevronRight" size={16} stroke="var(--err)" strokeWidth={2} />
              </button>
            )}

            <button
              onClick={() => navigate(`/apps/${appId}/traces/${encodeURIComponent(data.traceId)}`)}
              className={css.button2}
            >
              <span className={css.traceid}>traceId</span>
              <span className={`mono ${css.traceId}`}>{data.traceId}</span>
              <Icon name="arrowRight" size={13} stroke="var(--accent-2)" strokeWidth={2} />
            </button>

            <button
              onClick={() => navigate(`/apps/${appId}/logs?traceId=${encodeURIComponent(data.traceId)}`)}
              className={css.button3}
            >
              <Icon name="logs" size={14} stroke="var(--text-2)" strokeWidth={2} />
              <span className={css.text3}>Logs written during this request</span>
              <Icon name="arrowRight" size={13} stroke="var(--accent-2)" strokeWidth={2} />
            </button>

            <div className={css.row4}>
              <Stat label="Request size" value={fmtBytes(data.requestSizeBytes)} small flex />
              <Stat label="Response size" value={fmtBytes(data.responseSizeBytes)} small flex />
            </div>

            <SectionLabel>Headers</SectionLabel>
            <div className={css.box3}>
              {Object.entries(data.headers).map(([name, values]) => {
                const val = values.join(", ");
                const masked = val === "***";
                return (
                  <div key={name} className={`mono ${css.grid2}`}>
                    <span className={css.name}>{name}</span>
                    <span className={css.row5} style={{ color: masked ? "var(--warn-text)" : "var(--text)" }}>
                      {val}
                      {masked && <span className={css.masked}>MASKED</span>}
                    </span>
                  </div>
                );
              })}
              {Object.keys(data.headers).length === 0 && (
                <div className={css.noHeadersCaptured}>No headers captured.</div>
              )}
            </div>

            {(reqBody || reqNote) && <BodyBlock title="Request body" body={reqBody} note={reqNote} />}
            {(resBody || resNote) && <BodyBlock title="Response body" body={resBody} note={resNote} />}
          </>
        ) : null}
      </div>
    </Dialog>
  );
}

function Stat({
  label,
  value,
  color,
  small,
  flex,
}: {
  label: string;
  value: string;
  color?: string;
  small?: boolean;
  flex?: boolean;
}) {
  return (
    <div className={css.statBox} style={{ flex: flex ? 1 : undefined }}>
      <div className={css.traceid}>{label}</div>
      <div
        className={`mono ${css.statValue}`}
        style={{
          fontSize: small ? "var(--fs-sm)" : "var(--fs-subtitle)",
          color: color ?? "var(--text)",
          marginTop: small ? 6 : 3,
        }}
      >
        {value}
      </div>
    </div>
  );
}

// Small labeled chip for a resource tag (env / release / host) on a captured event.
function MetaChip({ label, value }: { label: string; value: string }) {
  return (
    <span className={`mono ${css.metaChipRow}`}>
      <span className={css.metaChipLabel}>{label}</span>
      <span className={css.metaChipValue}>{value}</span>
    </span>
  );
}

function SectionLabel({ children }: { children: React.ReactNode }) {
  return <div className={css.sectionLabelLabel}>{children}</div>;
}

interface BodyNote {
  badge: string;
  tone: "info" | "warn";
  text?: string;
}

// The badge (and, for bodies that were not sent, the line in place of the body) for a body status.
function bodyNote(
  status: BodyStatus | null | undefined,
  contentType: string | null | undefined,
  size: number | null | undefined,
): BodyNote | null {
  const sizeText = size != null ? fmtBytes(size) : null;
  switch (status) {
    case "truncated":
      return { badge: "TRUNCATED", tone: "warn", text: undefined };
    case "binary":
      return {
        badge: "BINARY",
        tone: "info",
        text: `Binary content${contentType ? ` (${contentType})` : ""}${sizeText ? `, ${sizeText}` : ""}. Not captured.`,
      };
    case "too_large":
      return {
        badge: "TOO LARGE",
        tone: "warn",
        text: `Body${sizeText ? ` of ${sizeText}` : ""} is too large to mask safely, so it was not sent.`,
      };
    case "unmaskable":
      return { badge: "NOT MASKABLE", tone: "warn", text: "Body could not be parsed for masking, so it was not sent." };
    default:
      return null;
  }
}

function BodyBlock({
  title,
  body,
  note,
}: {
  title: string;
  body: { text: string; type: string } | null;
  note: BodyNote | null;
}) {
  // Bodies the SDK did not send come with a marker text from older SDKs; with a status, show the note instead.
  const showBody = body && !note?.text;
  return (
    <div className={css.bodyBlockBox}>
      <div className={css.bodyBlockRow}>
        <SectionLabel>{title}</SectionLabel>
        {showBody && <span className={`mono ${css.bodyBlockType}`}>{body.type}</span>}
        {note && (
          <span
            className={`mono ${css.bodyBlockBadge}`}
            style={{
              background: note.tone === "warn" ? "var(--warn-soft)" : "var(--surface-3)",
              color: note.tone === "warn" ? "var(--warn-text)" : "var(--text-3)",
            }}
          >
            {note.badge}
          </span>
        )}
        <span className={css.bodyBlockBox2} />
        {showBody && <CopyButton text={body.text} />}
      </div>
      {showBody ? (
        <pre className={`mono ${css.bodyBlockText}`}>{body.text}</pre>
      ) : (
        <div className={css.bodyBlockText2}>{note?.text}</div>
      )}
    </div>
  );
}
