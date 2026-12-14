import { useState } from "react";
import { useNavigate, useParams } from "react-router-dom";
import { useAddComment, useExceptionGroup, useMe, useRole, useUpdateIssue } from "../lib/hooks";
import { exceptionLevelColor, fmtDateTime, fmtNum, plural, relTime, userLabel } from "../lib/format";
import type { InnerExceptionView } from "../lib/types";
import { Icon } from "../components/Icon";
import { Card, ProblemBanner, Skeleton } from "../components/ui";
import { StatusBadge } from "./ExceptionsPage";
import { LIMITS } from "../lib/limits";
import css from "./ExceptionDetailPage.module.css";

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
      <div className={css.box}>
        <Skeleton height={28} width={360} style={{ marginBottom: 18 }} />
        <Skeleton height={120} />
      </div>
    );
  if (error)
    return (
      <div className={css.box2}>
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
    <div className={css.box3}>
      <button onClick={() => navigate(`/apps/${appId}/exceptions`)} className={`btn-ghost ${css.button}`}>
        <Icon name="chevronLeft" size={14} strokeWidth={2} /> All exceptions
      </button>

      <div className={css.row}>
        <span className={css.box4} style={{ background: level }} />
        <div className={css.box5}>
          <h1 className={`mono ${css.type}`}>{group.type}</h1>
          <p className={`mono ${css.message}`}>{group.message}</p>
        </div>
        {sample?.traceId && (
          <button
            onClick={() => navigate(`/apps/${appId}/traces/${encodeURIComponent(sample.traceId)}`)}
            className={`btn ${css.button2}`}
          >
            <Icon name="arrowRight" size={14} strokeWidth={2} /> Correlated trace
          </button>
        )}
      </div>

      {/* workflow toolbar */}
      <div className={css.row2}>
        <StatusBadge status={status} />
        {group.assigneeEmail && (
          <span className={`mono ${css.text}`}>
            assigned to <b>{group.assigneeEmail}</b>
          </span>
        )}
        <span className={css.box6} />
        {canEdit && openish && (
          <button className={`btn ${css.resolve}`} disabled={busy} onClick={() => setStatus("resolved")}>
            Resolve
          </button>
        )}
        {canEdit && openish && (
          <button className={`btn ${css.ignore}`} disabled={busy} onClick={() => setStatus("ignored")}>
            Ignore
          </button>
        )}
        {canEdit && !openish && (
          <button className={`btn ${css.reopen}`} disabled={busy} onClick={() => setStatus("open")}>
            Reopen
          </button>
        )}
        {canEdit &&
          email &&
          (assignedToMe ? (
            <button
              className={`btn ${css.ignore}`}
              disabled={busy}
              onClick={() => update.mutate({ groupId, body: { assignee: "" } })}
            >
              Unassign
            </button>
          ) : (
            <button
              className={`btn ${css.ignore}`}
              disabled={busy}
              onClick={() => update.mutate({ groupId, body: { assignee: email } })}
            >
              Assign to me
            </button>
          ))}
      </div>

      {status === "regressed" && (
        <div className={css.row3}>
          <Icon
            name="exceptions"
            size={18}
            stroke="var(--err)"
            strokeWidth={2}
            style={{ flex: "none", marginTop: 1 }}
          />
          <div className={css.box5}>
            <div className={css.text2}>This issue has regressed</div>
            <div className={css.text3}>
              {group.resolvedInRelease ? `Resolved in ${group.resolvedInRelease}. ` : "Previously marked resolved. "}
              {group.regressedInRelease ? `Recurred in ${group.regressedInRelease}.` : "It has occurred again."}
            </div>
          </div>
        </div>
      )}

      <div className={css.grid}>
        <Stat label="Occurrences" value={fmtNum(group.count)} />
        <Stat label="First seen" value={relTime(group.firstSeen)} />
        <Stat label="Last seen" value={relTime(group.lastSeen)} color="var(--err-text)" />
        <Stat label="Loaded samples" value={String(occurrences.length)} />
      </div>

      {group.affectedEndpoints.length > 0 && (
        <div className={css.row4}>
          <span className={css.affectedEndpoints}>Affected endpoints:</span>
          {group.affectedEndpoints.map((ep, i) => (
            <span key={i} className={`mono ${css.text4}`}>
              {`${ep.method ?? ""} ${ep.route ?? ""}`.trim() || "—"}
            </span>
          ))}
        </div>
      )}

      {occurrences.length > 0 && (
        <Card className={css.box7}>
          <div className={css.row5}>
            <span className={css.text2}>Recent occurrences</span>
            <span className={`mono ${css.text5}`}>{occurrences.length} loaded</span>
          </div>
          <div>
            {occurrences.map((o) => (
              <div key={o.id} className={css.row6}>
                <span
                  className={`mono ${css.timestamp}`}

                  title={fmtDateTime(o.timestamp)}
                >
                  {relTime(o.timestamp)}
                </span>
                <div className={css.row7}>
                  {o.handled && <TagChip label="handled" value="captured" />}
                  {o.environment && <TagChip label="env" value={o.environment} />}
                  {o.release && <TagChip label="release" value={o.release} />}
                  {userLabel(o.user) && <TagChip label="user" value={userLabel(o.user)!} />}
                  {Object.entries(o.tags ?? {}).map(([k, v]) => (
                    <TagChip key={k} label={k} value={v} />
                  ))}
                  {!o.environment && !o.release && !o.handled && !userLabel(o.user) && !o.tags && (
                    <span className={css.text5}>—</span>
                  )}
                </div>
                {o.traceId && (
                  <button
                    onClick={() => navigate(`/apps/${appId}/traces/${encodeURIComponent(o.traceId)}`)}
                    className={`mono ${css.traceId}`}
                    title={`Open trace ${o.traceId}`}
                  >
                    {o.traceId}
                  </button>
                )}
              </div>
            ))}
          </div>
        </Card>
      )}

      <Card className={css.box7}>
        <div className={css.row5}>
          <span className={css.text2}>Stack trace</span>
          <span className={`mono ${css.text5}`}>
            {plural(frames.length, "frame")} · app frames highlighted
            {sample ? ` · ${fmtDateTime(sample.timestamp)}` : ""}
          </span>
        </div>
        <div className={`mono ${css.text6}`}>
          {frames.length === 0 ? (
            <div className={css.text7}>No stack trace captured.</div>
          ) : (
            frames.map((f, i) => {
              const app = isAppFrame(f);
              return (
                <div
                  key={i}
                  className={css.f}
                  style={{
                    background: app ? "var(--accent-soft)" : "transparent",
                    borderLeft: `2px solid ${app ? "var(--accent)" : "transparent"}`,
                    color: app ? "var(--text)" : "var(--text-2)",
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
        <Card className={css.box7}>
          <div className={css.innerExceptionChain}>Inner exception chain</div>
          <div className={css.box8}>
            {inner.map((inn, i) => (
              <div key={i} className={css.row8}>
                <div className={css.stack}>
                  <span className={css.box9} />
                  {i < inner.length - 1 && <span className={css.box10} />}
                </div>
                <div className={css.box5}>
                  <div className={`mono ${css.type2}`}>{inn.type}</div>
                  <div className={`mono ${css.text3}`}>{inn.message}</div>
                  {inn.stackTrace && (
                    <details className={css.box11}>
                      <summary className={css.text8}>
                        Stack trace · {plural(inn.stackTrace.split("\n").filter((l) => l.trim()).length, "line")}
                      </summary>
                      <pre className={`mono ${css.stackTrace}`}>{inn.stackTrace}</pre>
                    </details>
                  )}
                </div>
              </div>
            ))}
          </div>
        </Card>
      )}

      {/* comments */}
      <Card className={css.box12}>
        <div className={css.innerExceptionChain}>Comments · {comments.length}</div>
        <div className={css.box13}>
          {comments.length === 0 && <div className={css.noCommentsYet}>No comments yet.</div>}
          {comments.map((c, i) => (
            <div
              key={i}
              className={css.box14}
              style={{ borderBottom: i < comments.length - 1 ? "1px solid var(--border)" : "none" }}
            >
              <div className={css.row9}>
                <span className={`mono ${css.text2}`}>{c.author}</span>
                <span className={css.text5} title={fmtDateTime(c.at)}>
                  {relTime(c.at)}
                </span>
              </div>
              <div className={css.text9}>{c.text}</div>
            </div>
          ))}
          {addComment.error && (
            <div className={css.box15}>
              <ProblemBanner error={addComment.error} />
            </div>
          )}
          {canEdit && (
            <div className={css.row10}>
              <input
                value={commentText}
                maxLength={LIMITS.comment}
                onChange={(e) => setCommentText(e.target.value)}
                onKeyDown={(e) => {
                  if (e.key === "Enter") submitComment();
                }}
                placeholder="Add a comment…"
                className={css.input}
              />
              <button
                className={`btn ${css.button3}`}
                onClick={submitComment}
                disabled={!commentText.trim() || addComment.isPending}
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
    <span className={`mono ${css.tagChipRow}`}>
      <span className={css.tagChipLabel}>{label}</span>
      <span className={css.tagChipValue}>{value}</span>
    </span>
  );
}

function Stat({ label, value, color }: { label: string; value: string; color?: string }) {
  return (
    <div className={`card ${css.statBox}`}>
      <div className={css.statLabel}>{label}</div>
      <div className={`mono ${css.statValue}`} style={{ color: color ?? "var(--text)" }}>
        {value}
      </div>
    </div>
  );
}
