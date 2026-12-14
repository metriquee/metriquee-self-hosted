import { useState } from "react";
import { useAppRetention, useRole, useSaveAppRetention } from "../lib/hooks";
import type { JobView, Retention } from "../lib/types";
import { Card, ProblemBanner, Skeleton } from "./ui";
import { RETENTION_KINDS, RetentionFields, fmtRetention, retentionValid, sameRetention } from "./RetentionFields";

// The app's retention. A change applies to the data already stored too, so it asks first.
export function RetentionCard({ appId }: { appId: string }) {
  const { data, isLoading, error, refetch } = useAppRetention(appId);
  const save = useSaveAppRetention(appId);
  const { canEdit } = useRole();
  // Unsaved edits; null shows the saved retention.
  const [edited, setDraft] = useState<Retention | null>(null);
  const draft = edited ?? data?.retention ?? null;

  const dirty = !!data && !!draft && !sameRetention(draft, data.retention);

  const submit = () => {
    if (!data || !draft) return;
    const lines = RETENTION_KINDS.filter(({ key }) => draft[key] !== data.retention[key]).map(
      ({ key, label }) => `${label}: ${fmtRetention(data.retention[key])} → ${fmtRetention(draft[key])}`,
    );
    const shorter = RETENTION_KINDS.some(
      ({ key }) => draft[key] !== null && (data.retention[key] === null || draft[key]! < data.retention[key]!),
    );
    const message =
      `Change this app's retention?\n\n${lines.join("\n")}\n\n` +
      "The change applies to data already stored, not only to new data." +
      (shorter ? " Data older than the new limit is deleted and cannot be recovered." : "");
    if (window.confirm(message)) save.mutate(draft, { onSuccess: () => setDraft(null) });
  };

  return (
    <Card style={{ padding: "6px 18px 16px", marginBottom: 14 }}>
      <div
        style={{
          padding: "14px 0",
          borderBottom: "1px solid var(--border)",
          fontSize: "var(--fs-sm)",
          fontWeight: "var(--fw-bold)",
        }}
      >
        Data retention
      </div>
      <p style={{ margin: "12px 0", fontSize: "var(--fs-caption)", color: "var(--text-2)", lineHeight: 1.5 }}>
        How long this app's data is kept. A change also applies to data already stored.
      </p>
      {isLoading || !draft ? (
        error ? (
          <ProblemBanner error={error} onRetry={() => refetch()} />
        ) : (
          <Skeleton height={160} />
        )
      ) : (
        <>
          <RetentionFields value={draft} onChange={setDraft} disabled={!canEdit || save.isPending} />
          {data?.job && <JobLine job={data.job} />}
          {canEdit && (
            <div style={{ display: "flex", justifyContent: "flex-end", gap: 8, marginTop: 14 }}>
              <button
                onClick={() => setDraft(data!.retention)}
                disabled={!dirty || save.isPending}
                className="btn-ghost"
                style={{ fontSize: "var(--fs-caption)" }}
              >
                Discard
              </button>
              <button
                onClick={submit}
                disabled={!dirty || !retentionValid(draft) || save.isPending}
                className="btn btn-primary"
                style={{ fontSize: "var(--fs-caption)" }}
              >
                {save.isPending ? "Saving…" : "Save"}
              </button>
            </div>
          )}
          {save.error && (
            <div style={{ marginTop: 10 }}>
              <ProblemBanner error={save.error} />
            </div>
          )}
        </>
      )}
    </Card>
  );
}

export function JobLine({ job }: { job: JobView }) {
  const pct = job.stepsTotal > 0 ? Math.round((job.stepsDone / job.stepsTotal) * 100) : 0;
  const text =
    job.status === "done"
      ? "Applied to the stored data."
      : job.status === "failed"
        ? `Applying to the stored data failed: ${job.error ?? "unknown error"}`
        : job.status === "queued"
          ? job.error
            ? `Retrying (${job.error})…`
            : "Waiting for the worker…"
          : `Applying to the stored data… ${pct}%${job.currentStep ? ` (${job.currentStep})` : ""}`;
  const color = job.status === "failed" ? "var(--err)" : job.status === "done" ? "var(--ok)" : "var(--text-2)";
  return (
    <div role="status" style={{ marginTop: 12, fontSize: "var(--fs-caption)", color }}>
      {text}
      {(job.status === "running" || job.status === "queued") && (
        <div style={{ marginTop: 6, height: 4, background: "var(--surface-3)", borderRadius: 2, overflow: "hidden" }}>
          <div style={{ width: `${pct}%`, height: "100%", background: "var(--accent)", transition: "width .3s" }} />
        </div>
      )}
    </div>
  );
}
