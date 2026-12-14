import { useState } from "react";
import { useNavigate } from "react-router-dom";
import { useApps, useDimensions, useRole } from "../lib/hooks";
import { fmtDateTime, healthMeta, plural, relTime } from "../lib/format";
import { RegisterAppModal } from "../components/RegisterAppModal";
import { EditAppModal } from "../components/EditAppModal";
import { DeleteAppDialog } from "../components/DeleteAppDialog";
import { AppKeysModal } from "../components/AppKeysModal";
import { Icon } from "../components/Icon";
import { Card, EmptyState, ProblemBanner, Skeleton } from "../components/ui";
import type { AppSummary } from "../lib/types";
import css from "./AppsPage.module.css";

export function AppsPage() {
  const navigate = useNavigate();
  const { data, isLoading, error, refetch } = useApps({ includeDeleting: true });
  const { canEdit } = useRole();
  const [registerOpen, setRegisterOpen] = useState(false);
  const [editApp, setEditApp] = useState<AppSummary | null>(null);
  const [deleteApp, setDeleteApp] = useState<AppSummary | null>(null);
  const [keysApp, setKeysApp] = useState<AppSummary | null>(null);

  return (
    <div className={css.box}>
      <div className={css.row}>
        <div>
          <h1 className={css.applications}>Applications</h1>
          <p className={css.text}>{plural(data?.length ?? 0, "app")} registered</p>
        </div>
        {canEdit && (
          <button onClick={() => setRegisterOpen(true)} className={`btn btn-primary ${css.button}`}>
            <Icon name="plus" size={15} stroke="#fff" strokeWidth={2.2} /> Register app
          </button>
        )}
      </div>

      {isLoading ? (
        <div className={css.grid}>
          {Array.from({ length: 4 }).map((_, i) => (
            <Skeleton key={i} height={150} />
          ))}
        </div>
      ) : error ? (
        <ProblemBanner error={error} onRetry={() => refetch()} />
      ) : !data || data.length === 0 ? (
        <Card>
          <EmptyState
            title="No applications yet"
            hint="Register an app to get its connection string, then put it in the app's Metriquee config."
            action={
              canEdit ? (
                <button onClick={() => setRegisterOpen(true)} className={`btn btn-primary ${css.registerApp}`}>
                  Register app
                </button>
              ) : undefined
            }
          />
        </Card>
      ) : (
        <div className={css.grid}>
          {data.map((a) => {
            if (a.status === "deleting") return <DeletingApp key={a.appId} app={a} />;
            const hm = healthMeta(a.currentHealth);
            return (
              // minWidth:0 lets the 1fr track shrink below its content width.
              <div key={a.appId} className={`card ${css.box2}`}>
                <div className={css.row2}>
                  <span className={css.box3} style={{ background: hm.color, boxShadow: `0 0 0 4px ${hm.soft}` }} />
                  <span className={css.name}>{a.name}</span>
                  <AppEnvironments app={a} />
                  <span className={css.box4} />
                  <span className={css.label} style={{ color: hm.color }}>
                    {hm.label}
                  </span>
                </div>

                <div className={`mono ${css.text2}`}>appId {a.appId}</div>

                <div className={`mono ${css.row3}`}>
                  <span title={a.lastSeenAt ? fmtDateTime(a.lastSeenAt) : undefined}>
                    {a.lastSeenAt ? `last event ${relTime(a.lastSeenAt)}` : "no events yet"}
                  </span>
                  <div className={css.row4}>
                    <>
                      <button onClick={() => setKeysApp(a)} className={`btn-ghost ${css.button2}`} title="Ingest keys">
                        <Icon name="apps" size={13} strokeWidth={2} /> Keys
                      </button>
                      {canEdit && (
                        <>
                          <button onClick={() => setEditApp(a)} className={`btn-ghost ${css.button2}`} title="Rename">
                            <Icon name="edit" size={13} strokeWidth={2} /> Edit
                          </button>
                          <button onClick={() => setDeleteApp(a)} className={`btn-ghost ${css.button3}`} title="Delete">
                            <Icon name="trash" size={13} strokeWidth={2} /> Delete
                          </button>
                        </>
                      )}
                    </>
                    <button onClick={() => navigate(`/apps/${a.appId}/overview`)} className={`btn-ghost ${css.open}`}>
                      Open →
                    </button>
                  </div>
                </div>
              </div>
            );
          })}
        </div>
      )}

      {registerOpen && <RegisterAppModal onClose={() => setRegisterOpen(false)} />}
      {editApp && <EditAppModal app={editApp} onClose={() => setEditApp(null)} />}
      {deleteApp && <DeleteAppDialog app={deleteApp} onClose={() => setDeleteApp(null)} />}
      {keysApp && <AppKeysModal app={keysApp} onClose={() => setKeysApp(null)} />}
    </div>
  );
}

// An app being deleted: its keys no longer work and the cleanup job's progress is shown until it is gone.
// The environments the app has sent events from (its registered one until it has sent any).
function AppEnvironments({ app }: { app: AppSummary }) {
  const { data } = useDimensions(app.appId);
  const envs = data?.environments.length ? data.environments : [app.env];
  return (
    <span className={css.appEnvironmentsRow}>
      {envs.map((e) => (
        <span key={e} className={`mono ${css.appEnvironmentsE}`}>
          {e}
        </span>
      ))}
    </span>
  );
}

function DeletingApp({ app }: { app: AppSummary }) {
  const job = app.deleteJob;
  const pct = job && job.stepsTotal > 0 ? Math.round((job.stepsDone / job.stepsTotal) * 100) : 0;
  const failed = job?.status === "failed";
  return (
    <div className={`card ${css.deletingAppBox}`}>
      <div className={css.deletingAppRow}>
        <span className={css.deletingAppName}>{app.name}</span>
        <span className={`mono ${css.appEnvironmentsE}`}>{app.env}</span>
        <span className={css.box4} />
        <span className={css.label} style={{ color: failed ? "var(--err-text)" : "var(--warn-text)" }}>
          {failed ? "Deletion failed" : "Deleting"}
        </span>
      </div>
      <div role="status" className={css.deletingAppText}>
        {failed
          ? `The cleanup stopped: ${job?.error ?? "unknown error"}. Delete the app again to retry.`
          : !job || job.status === "queued"
            ? "Keys revoked. Waiting for the worker to delete the data…"
            : `Keys revoked. Deleting data… ${pct}%${job.currentStep ? ` (${job.currentStep})` : ""}`}
      </div>
      {!failed && (
        <div className={css.deletingAppBox2}>
          <div className={css.deletingAppBox3} style={{ width: `${pct}%` }} />
        </div>
      )}
    </div>
  );
}
