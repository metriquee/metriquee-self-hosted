import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { useAddComment, useExceptionGroup, useMe, useRole, useUpdateIssue } from "../lib/hooks";
import { exceptionLevelColor, fmtDateTime, fmtNum, plural, relTime, userLabel } from "../lib/format";
import type { InnerExceptionView } from "../lib/types";
import { Icon } from "../components/Icon";
import { Card, ProblemBanner, Skeleton } from "../components/ui";
import { StatusBadge } from "./ExceptionsPage";
import { LIMITS } from "../lib/limits";

function isAppFrame(line: string): boolean {
  return /\sin\s.+:line\s\d+/.test(line) || line.includes("/src/");
}

function flattenInner(inner: InnerExceptionView | null): InnerExceptionView[] {
  const out: InnerExceptionView[] = [];
  let cur = inner;
  while (cur) {
    out.push(cur);
    cur = cur.innerException;
  }
  return out;
}

export function ExceptionDetailPage() {
  const { appId = "", groupId = "" } = useParams();
  const navigate = useNavigate();
  const { data, isLoading, error, refetch } = useExceptionGroup(appId, groupId);
  const update = useUpdateIssue(appId);
  const addComment = useAddComment(appId);
  const [commentText, setCommentText] = useState("");
  const email = useMe().data?.email;
  const { canEdit } = useRole();

  if (isLoading)
    return (
      <div style={{ padding: "18px 22px", maxWidth: 980 }}>
        <Skeleton height={28} width={360} style={{ marginBottom: 18 }} />
        <Skeleton height={120} />
      </div>
    );
  if (error)
    return (
      <div style={{ padding: 22 }}>
        <ProblemBanner error={error} onRetry={() => refetch()} />
      </div>
    );

  const { group, occurrences, comments } = data!;
  const sample = occurrences[0];
  const frames = (sample?.stackTrace ?? "")
    .split("\n")
    .map((l) => l.trim())
    .filter(Boolean);
  const inner = flattenInner(sample?.innerException ?? null);
  const level = exceptionLevelColor(group.type);

  const status = group.status;
  const openish = status === "open" || status === "regressed";
  const assignedToMe = !!email && group.assigneeEmail === email;
  const busy = update.isPending;

  const setStatus = (s: string) => update.mutate({ groupId, body: { status: s } });
  const submitComment = () => {
    const text = commentText.trim();
    if (!text) return;
    addComment.mutate({ groupId, text }, { onSuccess: () => setCommentText("") });
  };

  return (
    <div style={{ padding: "18px 22px 40px", maxWidth: 980 }}>
      <button
        onClick={() => navigate(`/apps/${appId}/exceptions`)}
        className="btn-ghost"
        style={{
          display: "inline-flex",
          alignItems: "center",
          gap: 6,
          fontSize: "var(--fs-caption)",
          color: "var(--text-2)",
          marginBottom: 14,
        }}
      >
        <Icon name="chevronLeft" size={14} strokeWidth={2} /> All exceptions
      </button>

      <div style={{ display: "flex", alignItems: "flex-start", gap: 12, marginBottom: 12 }}>
        <span
          style={{ width: 10, height: 10, borderRadius: "var(--r-xs)", background: level, marginTop: 7, flex: "none" }}
        />
        <div style={{ flex: 1, minWidth: 0 }}>
          <h1 className="mono" style={{ margin: 0, fontSize: "var(--fs-subtitle)", fontWeight: "var(--fw-bold)" }}>
            {group.type}
          </h1>
          <p
            className="mono"
            style={{ margin: "6px 0 0", fontSize: "var(--fs-sm)", color: "var(--text-2)", lineHeight: 1.5 }}
          >
            {group.message}
          </p>
        </div>
        {sample?.traceId && (
          <button
            onClick={() => navigate(`/apps/${appId}/traces/${encodeURIComponent(sample.traceId)}`)}
            className="btn"
            style={{
              display: "inline-flex",
              alignItems: "center",
              gap: 7,
              padding: "8px 13px",
              border: "1px solid var(--accent)",
              background: "var(--accent-soft)",
              color: "var(--accent-2)",
              fontSize: "var(--fs-caption)",
              fontWeight: "var(--fw-bold)",
              whiteSpace: "nowrap",
            }}
          >
            <Icon name="arrowRight" size={14} strokeWidth={2} /> Correlated trace
          </button>
        )}
      </div>

      {/* workflow toolbar */}
      <div style={{ display: "flex", alignItems: "center", gap: 10, flexWrap: "wrap", marginBottom: 16 }}>
        <StatusBadge status={status} />
        {group.assigneeEmail && (
          <span className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
            assigned to <b>{group.assigneeEmail}</b>
          </span>
        )}
        <span style={{ flex: 1 }} />
        {canEdit && openish && (
          <button
            className="btn"
            disabled={busy}
            onClick={() => setStatus("resolved")}
            style={{
              fontSize: "var(--fs-caption)",
              padding: "6px 12px",
              borderColor: "var(--ok)",
              color: "var(--ok-text)",
            }}
          >
            Resolve
          </button>
        )}
        {canEdit && openish && (
          <button
            className="btn"
            disabled={busy}
            onClick={() => setStatus("ignored")}
            style={{ fontSize: "var(--fs-caption)", padding: "6px 12px" }}
          >
            Ignore
          </button>
        )}
        {canEdit && !openish && (
          <button
            className="btn"
            disabled={busy}
            onClick={() => setStatus("open")}
            style={{
              fontSize: "var(--fs-caption)",
              padding: "6px 12px",
              borderColor: "var(--accent)",
              color: "var(--accent-2)",
            }}
          >
            Reopen
          </button>
        )}
        {canEdit &&
          email &&
          (assignedToMe ? (
            <button
              className="btn"
              disabled={busy}
              onClick={() => update.mutate({ groupId, body: { assignee: "" } })}
              style={{ fontSize: "var(--fs-caption)", padding: "6px 12px" }}
            >
              Unassign
            </button>
          ) : (
            <button
              className="btn"
              disabled={busy}
              onClick={() => update.mutate({ groupId, body: { assignee: email } })}
              style={{ fontSize: "var(--fs-caption)", padding: "6px 12px" }}
            >
              Assign to me
            </button>
          ))}
      </div>

      {status === "regressed" && (
        <div
          style={{
            display: "flex",
            alignItems: "flex-start",
            gap: 11,
            padding: "12px 14px",
            marginBottom: 16,
            border: "1px solid var(--err)",
            borderRadius: "var(--r-lg)",
            background: "var(--err-soft)",
          }}
        >
          <Icon
            name="exceptions"
            size={18}
            stroke="var(--err)"
            strokeWidth={2}
            style={{ flex: "none", marginTop: 1 }}
          />
          <div style={{ flex: 1, minWidth: 0 }}>
            <div style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)" }}>This issue has regressed</div>
            <div style={{ fontSize: "var(--fs-caption)", color: "var(--text-2)", marginTop: 2 }}>
              {group.resolvedInRelease ? `Resolved in ${group.resolvedInRelease}. ` : "Previously marked resolved. "}
              {group.regressedInRelease ? `Recurred in ${group.regressedInRelease}.` : "It has occurred again."}
            </div>
          </div>
        </div>
      )}

      <div style={{ display: "grid", gridTemplateColumns: "repeat(4,1fr)", gap: 10, marginBottom: 16 }}>
        <Stat label="Occurrences" value={fmtNum(group.count)} />
        <Stat label="First seen" value={relTime(group.firstSeen)} />
        <Stat label="Last seen" value={relTime(group.lastSeen)} color="var(--err-text)" />
        <Stat label="Loaded samples" value={String(occurrences.length)} />
      </div>

      {group.affectedEndpoints.length > 0 && (
        <div style={{ display: "flex", alignItems: "center", gap: 8, marginBottom: 14, flexWrap: "wrap" }}>
          <span style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)", fontWeight: "var(--fw-bold)" }}>
            Affected endpoints:
          </span>
          {group.affectedEndpoints.map((ep, i) => (
            <span
              key={i}
              className="mono"
              style={{
                fontSize: "var(--fs-caption)",
                padding: "3px 8px",
                borderRadius: "var(--r-md)",
                background: "var(--surface-2)",
                border: "1px solid var(--border)",
                color: "var(--text-2)",
              }}
            >
              {`${ep.method ?? ""} ${ep.route ?? ""}`.trim() || "—"}
            </span>
          ))}
        </div>
      )}

      {occurrences.length > 0 && (
        <Card style={{ overflow: "hidden", marginBottom: 14 }}>
          <div
            style={{
              display: "flex",
              alignItems: "center",
              justifyContent: "space-between",
              padding: "11px 15px",
              borderBottom: "1px solid var(--border)",
              background: "var(--surface-2)",
            }}
          >
            <span style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)" }}>Recent occurrences</span>
            <span className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
              {occurrences.length} loaded
            </span>
          </div>
          <div>
            {occurrences.map((o) => (
              <div
                key={o.id}
                style={{
                  display: "flex",
                  alignItems: "center",
                  gap: 10,
                  padding: "8px 15px",
                  borderBottom: "1px solid var(--border)",
                }}
              >
                <span
                  className="mono"
                  style={{ fontSize: "var(--fs-caption)", color: "var(--text-2)", width: 132, flex: "none" }}
                  title={fmtDateTime(o.timestamp)}
                >
                  {relTime(o.timestamp)}
                </span>
                <div style={{ display: "flex", gap: 6, flexWrap: "wrap", flex: 1, minWidth: 0 }}>
                  {o.handled && <TagChip label="handled" value="captured" />}
                  {o.environment && <TagChip label="env" value={o.environment} />}
                  {o.release && <TagChip label="release" value={o.release} />}
                  {userLabel(o.user) && <TagChip label="user" value={userLabel(o.user)!} />}
                  {Object.entries(o.tags ?? {}).map(([k, v]) => (
                    <TagChip key={k} label={k} value={v} />
                  ))}
                  {!o.environment && !o.release && !o.handled && !userLabel(o.user) && !o.tags && (
                    <span style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>—</span>
                  )}
                </div>
                {o.traceId && (
                  <button
                    onClick={() => navigate(`/apps/${appId}/traces/${encodeURIComponent(o.traceId)}`)}
                    className="mono"
                    title={`Open trace ${o.traceId}`}
                    style={{
                      fontSize: "var(--fs-caption)",
                      color: "var(--accent-2)",
                      background: "none",
                      border: "none",
                      cursor: "pointer",
                      maxWidth: 190,
                      overflow: "hidden",
                      textOverflow: "ellipsis",
                      whiteSpace: "nowrap",
                      flex: "none",
                    }}
                  >
                    {o.traceId}
                  </button>
                )}
              </div>
            ))}
          </div>
        </Card>
      )}

      <Card style={{ overflow: "hidden", marginBottom: 14 }}>
        <div
          style={{
            display: "flex",
            alignItems: "center",
            justifyContent: "space-between",
            padding: "11px 15px",
            borderBottom: "1px solid var(--border)",
            background: "var(--surface-2)",
          }}
        >
          <span style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)" }}>Stack trace</span>
          <span className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
            {plural(frames.length, "frame")} · app frames highlighted
            {sample ? ` · ${fmtDateTime(sample.timestamp)}` : ""}
          </span>
        </div>
        <div className="mono" style={{ padding: "6px 0", fontSize: "var(--fs-caption)", lineHeight: 1.5 }}>
          {frames.length === 0 ? (
            <div style={{ padding: "12px 16px", color: "var(--text-3)" }}>No stack trace captured.</div>
          ) : (
            frames.map((f, i) => {
              const app = isAppFrame(f);
              return (
                <div
                  key={i}
                  style={{
                    padding: "3px 16px",
                    background: app ? "var(--accent-soft)" : "transparent",
                    borderLeft: `2px solid ${app ? "var(--accent)" : "transparent"}`,
                    color: app ? "var(--text)" : "var(--text-2)",
                    whiteSpace: "pre-wrap",
                    wordBreak: "break-word",
                  }}
                >
                  {f}
                </div>
              );
            })
          )}
        </div>
      </Card>

      {inner.length > 0 && (
        <Card style={{ overflow: "hidden", marginBottom: 14 }}>
          <div
            style={{
              padding: "11px 15px",
              borderBottom: "1px solid var(--border)",
              background: "var(--surface-2)",
              fontSize: "var(--fs-caption)",
              fontWeight: "var(--fw-bold)",
            }}
          >
            Inner exception chain
          </div>
          <div style={{ padding: "6px 14px 14px" }}>
            {inner.map((inn, i) => (
              <div key={i} style={{ display: "flex", gap: 10, paddingTop: 12 }}>
                <div style={{ display: "flex", flexDirection: "column", alignItems: "center", flex: "none" }}>
                  <span
                    style={{ width: 9, height: 9, borderRadius: "50%", border: "2px solid var(--err)", marginTop: 4 }}
                  />
                  {i < inner.length - 1 && (
                    <span style={{ width: 2, flex: 1, background: "var(--border-2)", margin: "3px 0" }} />
                  )}
                </div>
                <div style={{ flex: 1, minWidth: 0 }}>
                  <div
                    className="mono"
                    style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)", color: "var(--err-text)" }}
                  >
                    {inn.type}
                  </div>
                  <div className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-2)", marginTop: 2 }}>
                    {inn.message}
                  </div>
                  {inn.stackTrace && (
                    <details style={{ marginTop: 6 }}>
                      <summary
                        style={{
                          cursor: "pointer",
                          fontSize: "var(--fs-caption)",
                          fontWeight: "var(--fw-bold)",
                          color: "var(--text-2)",
                        }}
                      >
                        Stack trace · {plural(inn.stackTrace.split("\n").filter((l) => l.trim()).length, "line")}
                      </summary>
                      <pre
                        className="mono"
                        style={{
                          margin: "6px 0 0",
                          padding: "10px 12px",
                          maxHeight: 320,
                          overflow: "auto",
                          borderRadius: "var(--r-lg)",
                          background: "var(--surface-2)",
                          fontSize: "var(--fs-caption)",
                          color: "var(--text-2)",
                          whiteSpace: "pre-wrap",
                          wordBreak: "break-word",
                        }}
                      >
                        {inn.stackTrace}
                      </pre>
                    </details>
                  )}
                </div>
              </div>
            ))}
          </div>
        </Card>
      )}

      {/* comments */}
      <Card style={{ overflow: "hidden" }}>
        <div
          style={{
            padding: "11px 15px",
            borderBottom: "1px solid var(--border)",
            background: "var(--surface-2)",
            fontSize: "var(--fs-caption)",
            fontWeight: "var(--fw-bold)",
          }}
        >
          Comments · {comments.length}
        </div>
        <div style={{ padding: "4px 15px 14px" }}>
          {comments.length === 0 && (
            <div style={{ padding: "10px 0", fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
              No comments yet.
            </div>
          )}
          {comments.map((c, i) => (
            <div
              key={i}
              style={{ padding: "10px 0", borderBottom: i < comments.length - 1 ? "1px solid var(--border)" : "none" }}
            >
              <div style={{ display: "flex", alignItems: "center", gap: 8 }}>
                <span className="mono" style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)" }}>
                  {c.author}
                </span>
                <span style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }} title={fmtDateTime(c.at)}>
                  {relTime(c.at)}
                </span>
              </div>
              <div style={{ fontSize: "var(--fs-sm)", marginTop: 3, whiteSpace: "pre-wrap", wordBreak: "break-word" }}>
                {c.text}
              </div>
            </div>
          ))}
          {addComment.error && (
            <div style={{ marginTop: 10 }}>
              <ProblemBanner error={addComment.error} />
            </div>
          )}
          {canEdit && (
            <div style={{ display: "flex", gap: 8, marginTop: 12 }}>
              <input
                value={commentText}
                maxLength={LIMITS.comment}
                onChange={(e) => setCommentText(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === "Enter") submitComment();
                }}
                placeholder="Add a comment…"
                style={{ flex: 1, padding: "8px 11px", fontSize: "var(--fs-caption)" }}
              />
              <button
                className="btn"
                onClick={submitComment}
                disabled={!commentText.trim() || addComment.isPending}
                style={{ fontSize: "var(--fs-caption)" }}
              >
                {addComment.isPending ? "Posting…" : "Comment"}
              </button>
            </div>
          )}
        </div>
      </Card>
    </div>
  );
}

function TagChip({ label, value }: { label: string; value: string }) {
  return (
    <span
      className="mono"
      style={{
        display: "inline-flex",
        alignItems: "center",
        gap: 6,
        fontSize: "var(--fs-caption)",
        padding: "2px 8px",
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

function Stat({ label, value, color }: { label: string; value: string; color?: string }) {
  return (
    <div className="card" style={{ padding: "12px 14px" }}>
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
          fontSize: "var(--fs-body)",
          fontWeight: "var(--fw-bold)",
          marginTop: 6,
          color: color ?? "var(--text)",
        }}
      >
        {value}
      </div>
    </div>
  );
}
