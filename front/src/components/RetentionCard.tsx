import { useState } from "react";
import { useAppRetention, useRole, useSaveAppRetention } from "../lib/hooks";
import type { JobView, Retention } from "../lib/types";
import { Card, ProblemBanner, Skeleton } from "./ui";
import { RETENTION_KINDS, RetentionFields, fmtRetention, retentionValid, sameRetention } from "./RetentionFields";
import css from "./RetentionCard.module.css";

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
    <Card className={css.box}>
      <div className={css.dataRetention}>Data retention</div>
      <p className={css.text}>How long this app's data is kept. A change also applies to data already stored.</p>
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
            <div className={css.row}>
              <button
                onClick={() => setDraft(data!.retention)}
                disabled={!dirty || save.isPending}
                className={`btn-ghost ${css.discard}`}
              >
                Discard
              </button>
              <button
                onClick={submit}
                disabled={!dirty || !retentionValid(draft) || save.isPending}
                className={`btn btn-primary ${css.discard}`}
              >
                {save.isPending ? "Saving…" : "Save"}
              </button>
            </div>
          )}
          {save.error && (
            <div className={css.box2}>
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
    <div role="status" className={css.jobLineText} style={{ color }}>
      {text}
      {(job.status === "running" || job.status === "queued") && (
        <div className={css.jobLineBox}>
          <div className={css.jobLineBox2} style={{ width: `${pct}%` }} />
        </div>
      )}
    </div>
  );
}
