import { plural } from "../lib/format";
import { useDeadLetters, useRequeueDeadLetters } from "../lib/hooks";
import { Card, ProblemBanner, Skeleton } from "./ui";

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
    <Card style={{ padding: "6px 18px", marginBottom: 14 }}>
      <div
        style={{
          padding: "14px 0",
          fontSize: "var(--fs-sm)",
          fontWeight: "var(--fw-bold)",
          borderBottom: "1px solid var(--border)",
        }}
      >
        Failed messages
      </div>
      {isLoading ? (
        <div style={{ padding: "14px 0" }}>
          <Skeleton height={48} />
        </div>
      ) : error ? (
        <div style={{ padding: "14px 0" }}>
          <ProblemBanner error={error} onRetry={() => refetch()} />
        </div>
      ) : (
        <>
          {data!.map((q) => (
            <div
              key={q.queue}
              style={{
                display: "flex",
                alignItems: "center",
                justifyContent: "space-between",
                padding: "13px 0",
                borderBottom: "1px solid var(--border)",
                gap: 16,
              }}
            >
              <div>
                <div style={{ fontSize: "var(--fs-sm)", fontWeight: "var(--fw-medium)" }}>
                  {LABELS[q.source] ?? q.source}
                </div>
                <div className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
                  {q.queue}
                </div>
              </div>
              <div style={{ display: "flex", alignItems: "center", gap: 10 }}>
                <span
                  style={{
                    fontSize: "var(--fs-caption)",
                    fontWeight: "var(--fw-bold)",
                    color: q.messages > 0 ? "var(--warn-text)" : "var(--text-2)",
                  }}
                >
                  {q.messages.toLocaleString()} waiting
                </span>
                <button
                  className="btn"
                  disabled={q.messages === 0 || requeue.isPending}
                  onClick={() => requeue.mutate(q.queue)}
                  style={{ fontSize: "var(--fs-caption)" }}
                >
                  Send back for processing
                </button>
              </div>
            </div>
          ))}
          {requeue.error && (
            <div style={{ paddingTop: 10 }}>
              <ProblemBanner error={requeue.error} />
            </div>
          )}
          {requeue.data && (
            <div style={{ paddingTop: 10, fontSize: "var(--fs-caption)", color: "var(--ok-text)" }}>
              Sent {plural(requeue.data.requeued, "message")} back for processing.
            </div>
          )}
          <div style={{ padding: "13px 0", fontSize: "var(--fs-caption)", color: "var(--text-3)", lineHeight: 1.5 }}>
            The worker tries each message 5 times. After that it waits here instead of being lost. Fix the cause (for
            example Elasticsearch being down), then send the messages back.
          </div>
        </>
      )}
    </Card>
  );
}
