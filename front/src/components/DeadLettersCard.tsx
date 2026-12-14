import { plural } from "../lib/format";
import { useDeadLetters, useRequeueDeadLetters } from "../lib/hooks";
import { Card, ProblemBanner, Skeleton } from "./ui";
import css from "./DeadLettersCard.module.css";

const LABELS: Record<string, string> = {
  "batch-logs": "Telemetry batches",
  "alert-deliveries": "Alert deliveries",
};

// Settings → Failed messages (admins): what the worker gave up on after the broker's
// delivery limit, with a button to send it back once the cause is fixed.
export function DeadLettersCard() {
  const { data, isLoading, error, refetch } = useDeadLetters();
  const requeue = useRequeueDeadLetters();

  return (
    <Card className={css.box}>
      <div className={css.failedMessages}>Failed messages</div>
      {isLoading ? (
        <div className={css.box2}>
          <Skeleton height={48} />
        </div>
      ) : error ? (
        <div className={css.box2}>
          <ProblemBanner error={error} onRetry={() => refetch()} />
        </div>
      ) : (
        <>
          {data!.map((q) => (
            <div key={q.queue} className={css.row}>
              <div>
                <div className={css.text}>{LABELS[q.source] ?? q.source}</div>
                <div className={`mono ${css.queue}`}>{q.queue}</div>
              </div>
              <div className={css.row2}>
                <span className={css.text2} style={{ color: q.messages > 0 ? "var(--warn-text)" : "var(--text-2)" }}>
                  {q.messages.toLocaleString()} waiting
                </span>
                <button
                  className={`btn ${css.button}`}
                  disabled={q.messages === 0 || requeue.isPending}
                  onClick={() => requeue.mutate(q.queue)}
                >
                  Send back for processing
                </button>
              </div>
            </div>
          ))}
          {requeue.error && (
            <div className={css.box3}>
              <ProblemBanner error={requeue.error} />
            </div>
          )}
          {requeue.data && (
            <div className={css.text3}>Sent {plural(requeue.data.requeued, "message")} back for processing.</div>
          )}
          <div className={css.text4}>
            The worker tries each message 5 times. After that it waits here instead of being lost. Fix the cause (for
            example Elasticsearch being down), then send the messages back.
          </div>
        </>
      )}
    </Card>
  );
}
