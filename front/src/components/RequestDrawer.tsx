import { useState } from "react";
import { useNavigate } from "react-router-dom";
import { useHttpDetail, useTrace } from "../lib/hooks";
import { fmtBytes, fmtClock, fmtMs, fmtNum, methodColor, statusColor, userLabel } from "../lib/format";
import type { BodyStatus } from "../lib/types";
import { Icon } from "./Icon";
import { ProblemBanner, Spinner } from "./ui";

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
      className="btn-ghost"
      style={{
        display: "inline-flex",
        alignItems: "center",
        gap: 5,
        fontSize: "var(--fs-caption)",
        color: copied ? "var(--ok)" : "var(--accent-2)",
        background: "none",
        border: "none",
        cursor: "pointer",
      }}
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
    <>
      <div
        onClick={onClose}
        style={{ position: "fixed", inset: 0, background: "rgba(10,19,23,.55)", zIndex: 90, animation: "mq-fade .15s" }}
      />
      <div
        style={{
          position: "fixed",
          top: 0,
          right: 0,
          bottom: 0,
          width: 560,
          maxWidth: "92vw",
          background: "var(--surface)",
          borderLeft: "1px solid var(--border-2)",
          boxShadow: "var(--shadow)",
          zIndex: 91,
          display: "flex",
          flexDirection: "column",
          animation: "mq-slidein .18s cubic-bezier(.2,.8,.2,1)",
        }}
      >
        <div
          style={{
            display: "flex",
            alignItems: "center",
            gap: 10,
            padding: "14px 18px",
            borderBottom: "1px solid var(--border)",
            flex: "none",
          }}
        >
          {data && (
            <span
              className="mono"
              style={{
                fontSize: "var(--fs-caption)",
                fontWeight: "var(--fw-bold)",
                padding: "3px 8px",
                borderRadius: "var(--r-md)",
                background: "var(--surface-2)",
                color: methodColor(data.method),
              }}
            >
              {data.method}
            </span>
          )}
          <span
            className="mono"
            style={{
              flex: 1,
              fontSize: "var(--fs-sm)",
              fontWeight: "var(--fw-bold)",
              whiteSpace: "nowrap",
              overflow: "hidden",
              textOverflow: "ellipsis",
            }}
          >
            {data?.path ?? "Loading…"}
          </span>
          <button
            onClick={onClose}
            className="btn"
            style={{
              width: 30,
              height: 30,
              display: "flex",
              alignItems: "center",
              justifyContent: "center",
              padding: 0,
            }}
          >
            <Icon name="close" size={16} strokeWidth={2} />
          </button>
        </div>

        <div style={{ flex: 1, overflow: "auto", padding: 18 }}>
          {isLoading ? (
            <div style={{ display: "flex", justifyContent: "center", padding: 40 }}>
              <Spinner size={24} />
            </div>
          ) : error ? (
            <ProblemBanner error={error} onRetry={() => refetch()} />
          ) : data ? (
            <>
              <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr 1fr", gap: 8, marginBottom: 16 }}>
                <Stat label="Status" value={String(data.statusCode)} color={statusColor(data.statusCode)} />
                <Stat
                  label="Duration"
                  value={fmtMs(data.durationMs)}
                  color={data.durationMs > 1000 ? "var(--err)" : "var(--text)"}
                />
                <Stat label="Time" value={fmtClock(data.timestamp)} small />
              </div>

              {(data.environment || data.release || data.host) && (
                <div style={{ display: "flex", gap: 6, flexWrap: "wrap", marginBottom: 16 }}>
                  {data.environment && <MetaChip label="env" value={data.environment} />}
                  {data.release && <MetaChip label="release" value={data.release} />}
                  {data.host && <MetaChip label="host" value={data.host} />}
                </div>
              )}

              {(userLabel(data.user) || data.tags || data.weight) && (
                <div style={{ display: "flex", gap: 6, flexWrap: "wrap", marginBottom: 16 }}>
                  {userLabel(data.user) && <MetaChip label="user" value={userLabel(data.user)!} />}
                  {Object.entries(data.tags ?? {}).map(([k, v]) => (
                    <MetaChip key={k} label={k} value={v} />
                  ))}
                  {data.weight && <MetaChip label="sampled" value={`counts as ${fmtNum(data.weight)}`} />}
                </div>
              )}

              {correlatedEx && (
                <button
                  onClick={() => navigate(`/apps/${appId}/exceptions`)}
                  style={{
                    display: "flex",
                    alignItems: "center",
                    gap: 11,
                    width: "100%",
                    padding: "12px 14px",
                    marginBottom: 16,
                    border: "1px solid var(--err)",
                    borderRadius: "var(--r-lg)",
                    background: "var(--err-soft)",
                    color: "var(--text)",
                    cursor: "pointer",
                    textAlign: "left",
                    font: "inherit",
                  }}
                >
                  <Icon name="exceptions" size={18} stroke="var(--err)" strokeWidth={2} style={{ flex: "none" }} />
                  <span style={{ flex: 1, minWidth: 0 }}>
                    <span style={{ display: "block", fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)" }}>
                      This request threw an unhandled exception
                    </span>
                    <span
                      className="mono"
                      style={{
                        display: "block",
                        fontSize: "var(--fs-caption)",
                        color: "var(--text-2)",
                        whiteSpace: "nowrap",
                        overflow: "hidden",
                        textOverflow: "ellipsis",
                      }}
                    >
                      {correlatedEx.type}
                    </span>
                  </span>
                  <Icon name="chevronRight" size={16} stroke="var(--err)" strokeWidth={2} />
                </button>
              )}

              <button
                onClick={() => navigate(`/apps/${appId}/traces/${encodeURIComponent(data.traceId)}`)}
                style={{
                  display: "flex",
                  alignItems: "center",
                  gap: 8,
                  width: "100%",
                  marginBottom: 16,
                  padding: "9px 12px",
                  background: "var(--surface-2)",
                  border: "1px solid var(--border)",
                  borderRadius: "var(--r-lg)",
                  cursor: "pointer",
                  font: "inherit",
                  textAlign: "left",
                }}
              >
                <span
                  style={{
                    fontSize: "var(--fs-caption)",
                    textTransform: "uppercase",
                    letterSpacing: ".04em",
                    color: "var(--text-3)",
                    fontWeight: "var(--fw-bold)",
                  }}
                >
                  traceId
                </span>
                <span className="mono" style={{ flex: 1, fontSize: "var(--fs-caption)", color: "var(--accent-2)" }}>
                  {data.traceId}
                </span>
                <Icon name="arrowRight" size={13} stroke="var(--accent-2)" strokeWidth={2} />
              </button>

              <button
                onClick={() => navigate(`/apps/${appId}/logs?traceId=${encodeURIComponent(data.traceId)}`)}
                style={{
                  display: "flex",
                  alignItems: "center",
                  gap: 8,
                  width: "100%",
                  marginTop: -8,
                  marginBottom: 16,
                  padding: "9px 12px",
                  background: "var(--surface-2)",
                  border: "1px solid var(--border)",
                  borderRadius: "var(--r-lg)",
                  cursor: "pointer",
                  font: "inherit",
                  textAlign: "left",
                  color: "var(--text)",
                }}
              >
                <Icon name="logs" size={14} stroke="var(--text-2)" strokeWidth={2} />
                <span style={{ flex: 1, fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)" }}>
                  Logs written during this request
                </span>
                <Icon name="arrowRight" size={13} stroke="var(--accent-2)" strokeWidth={2} />
              </button>

              <div style={{ display: "flex", gap: 8, marginBottom: 18 }}>
                <Stat label="Request size" value={fmtBytes(data.requestSizeBytes)} small flex />
                <Stat label="Response size" value={fmtBytes(data.responseSizeBytes)} small flex />
              </div>

              <SectionLabel>Headers</SectionLabel>
              <div
                style={{
                  background: "var(--surface-2)",
                  border: "1px solid var(--border)",
                  borderRadius: "var(--r-lg)",
                  overflow: "hidden",
                  marginBottom: 18,
                }}
              >
                {Object.entries(data.headers).map(([name, values]) => {
                  const val = values.join(", ");
                  const masked = val === "***";
                  return (
                    <div
                      key={name}
                      className="mono"
                      style={{
                        display: "grid",
                        gridTemplateColumns: "170px 1fr",
                        gap: 10,
                        padding: "7px 12px",
                        borderBottom: "1px solid var(--border)",
                        fontSize: "var(--fs-caption)",
                      }}
                    >
                      <span style={{ color: "var(--text-3)" }}>{name}</span>
                      <span
                        style={{
                          minWidth: 0,
                          wordBreak: "break-all",
                          color: masked ? "var(--warn)" : "var(--text)",
                          display: "flex",
                          alignItems: "center",
                          gap: 7,
                        }}
                      >
                        {val}
                        {masked && (
                          <span
                            style={{
                              fontSize: "var(--fs-caption)",
                              fontWeight: "var(--fw-bold)",
                              padding: "1px 5px",
                              borderRadius: "var(--r-sm)",
                              background: "var(--warn-soft)",
                              color: "var(--warn)",
                            }}
                          >
                            MASKED
                          </span>
                        )}
                      </span>
                    </div>
                  );
                })}
                {Object.keys(data.headers).length === 0 && (
                  <div style={{ padding: "10px 12px", fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
                    No headers captured.
                  </div>
                )}
              </div>

              {(reqBody || reqNote) && <BodyBlock title="Request body" body={reqBody} note={reqNote} />}
              {(resBody || resNote) && <BodyBlock title="Response body" body={resBody} note={resNote} />}
            </>
          ) : null}
        </div>
      </div>
    </>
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
    <div
      style={{
        flex: flex ? 1 : undefined,
        background: "var(--surface-2)",
        border: "1px solid var(--border)",
        borderRadius: "var(--r-lg)",
        padding: "10px 12px",
      }}
    >
      <div
        style={{
          fontSize: "var(--fs-caption)",
          textTransform: "uppercase",
          letterSpacing: ".04em",
          color: "var(--text-3)",
          fontWeight: "var(--fw-bold)",
        }}
      >
        {label}
      </div>
      <div
        className="mono"
        style={{
          fontSize: small ? "var(--fs-sm)" : "var(--fs-subtitle)",
          fontWeight: "var(--fw-bold)",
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
    <span
      className="mono"
      style={{
        display: "inline-flex",
        alignItems: "center",
        gap: 6,
        fontSize: "var(--fs-caption)",
        padding: "3px 9px",
        borderRadius: "var(--r-md)",
        background: "var(--surface-2)",
        border: "1px solid var(--border)",
        maxWidth: "100%",
      }}
    >
      <span
        style={{
          fontSize: "var(--fs-caption)",
          fontWeight: "var(--fw-bold)",
          letterSpacing: ".05em",
          textTransform: "uppercase",
          color: "var(--text-3)",
          flex: "none",
        }}
      >
        {label}
      </span>
      <span
        style={{
          color: "var(--text)",
          fontWeight: "var(--fw-bold)",
          overflow: "hidden",
          textOverflow: "ellipsis",
          whiteSpace: "nowrap",
        }}
      >
        {value}
      </span>
    </span>
  );
}

function SectionLabel({ children }: { children: React.ReactNode }) {
  return (
    <div
      style={{
        fontSize: "var(--fs-caption)",
        fontWeight: "var(--fw-bold)",
        letterSpacing: ".04em",
        textTransform: "uppercase",
        color: "var(--text-3)",
        marginBottom: 8,
      }}
    >
      {children}
    </div>
  );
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
    <div style={{ marginBottom: 18 }}>
      <div style={{ display: "flex", alignItems: "center", gap: 8, marginBottom: 8 }}>
        <SectionLabel>{title}</SectionLabel>
        {showBody && (
          <span
            className="mono"
            style={{
              fontSize: "var(--fs-caption)",
              fontWeight: "var(--fw-bold)",
              padding: "1px 6px",
              borderRadius: "var(--r-sm)",
              background: "var(--surface-3)",
              color: "var(--text-3)",
            }}
          >
            {body.type}
          </span>
        )}
        {note && (
          <span
            className="mono"
            style={{
              fontSize: "var(--fs-caption)",
              fontWeight: "var(--fw-bold)",
              padding: "1px 6px",
              borderRadius: "var(--r-sm)",
              background: note.tone === "warn" ? "var(--warn-soft)" : "var(--surface-3)",
              color: note.tone === "warn" ? "var(--warn)" : "var(--text-3)",
            }}
          >
            {note.badge}
          </span>
        )}
        <span style={{ flex: 1 }} />
        {showBody && <CopyButton text={body.text} />}
      </div>
      {showBody ? (
        <pre
          className="mono"
          style={{
            background: "var(--surface-2)",
            border: "1px solid var(--border)",
            borderRadius: "var(--r-lg)",
            padding: "12px 14px",
            margin: 0,
            fontSize: "var(--fs-caption)",
            lineHeight: 1.55,
            color: "var(--text)",
            overflow: "auto",
            whiteSpace: "pre-wrap",
            wordBreak: "break-word",
          }}
        >
          {body.text}
        </pre>
      ) : (
        <div
          style={{
            background: "var(--surface-2)",
            border: "1px dashed var(--border-2)",
            borderRadius: "var(--r-lg)",
            padding: "10px 14px",
            fontSize: "var(--fs-caption)",
            color: "var(--text-2)",
          }}
        >
          {note?.text}
        </div>
      )}
    </div>
  );
}
