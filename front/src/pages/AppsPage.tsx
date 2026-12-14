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

export function AppsPage() {
  const navigate = useNavigate();
  const { data, isLoading, error, refetch } = useApps({ includeDeleting: true });
  const { canEdit } = useRole();
  const [registerOpen, setRegisterOpen] = useState(false);
  const [editApp, setEditApp] = useState<AppSummary | null>(null);
  const [deleteApp, setDeleteApp] = useState<AppSummary | null>(null);
  const [keysApp, setKeysApp] = useState<AppSummary | null>(null);

  return (
    <div style={{ padding: "18px 22px 40px" }}>
      <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", marginBottom: 16 }}>
        <div>
          <h1 style={{ margin: 0, fontSize: "var(--fs-subtitle)", fontWeight: "var(--fw-bold)" }}>Applications</h1>
          <p style={{ margin: "4px 0 0", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
            {plural(data?.length ?? 0, "app")} registered
          </p>
        </div>
        {canEdit && (
          <button
            onClick={() => setRegisterOpen(true)}
            className="btn btn-primary"
            style={{ display: "inline-flex", alignItems: "center", gap: 7, padding: "8px 14px" }}
          >
            <Icon name="plus" size={15} stroke="#fff" strokeWidth={2.2} /> Register app
          </button>
        )}
      </div>

      {isLoading ? (
        <div style={{ display: "grid", gridTemplateColumns: "repeat(2,1fr)", gap: 12 }}>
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
                <button
                  onClick={() => setRegisterOpen(true)}
                  className="btn btn-primary"
                  style={{ padding: "8px 14px" }}
                >
                  Register app
                </button>
              ) : undefined
            }
          />
        </Card>
      ) : (
        <div style={{ display: "grid", gridTemplateColumns: "repeat(2,1fr)", gap: 12 }}>
          {data.map((a) => {
            if (a.status === "deleting") return <DeletingApp key={a.appId} app={a} />;
            const hm = healthMeta(a.currentHealth);
            return (
              // minWidth:0 lets the 1fr track shrink below its content width.
              <div key={a.appId} className="card" style={{ padding: "16px 18px", minWidth: 0 }}>
                <div style={{ display: "flex", alignItems: "center", gap: 11, marginBottom: 14 }}>
                  <span
                    style={{
                      width: 10,
                      height: 10,
                      borderRadius: "50%",
                      background: hm.color,
                      boxShadow: `0 0 0 4px ${hm.soft}`,
                      flex: "none",
                    }}
                  />
                  <span style={{ fontSize: "var(--fs-body)", fontWeight: "var(--fw-bold)" }}>{a.name}</span>
                  <AppEnvironments app={a} />
                  <span style={{ flex: 1 }} />
                  <span style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)", color: hm.color }}>
                    {hm.label}
                  </span>
                </div>

                <div className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
                  appId {a.appId}
                </div>

                <div
                  className="mono"
                  style={{
                    display: "flex",
                    alignItems: "center",
                    justifyContent: "space-between",
                    marginTop: 11,
                    fontSize: "var(--fs-caption)",
                    color: "var(--text-3)",
                  }}
                >
                  <span title={a.lastSeenAt ? fmtDateTime(a.lastSeenAt) : undefined}>
                    {a.lastSeenAt ? `last event ${relTime(a.lastSeenAt)}` : "no events yet"}
                  </span>
                  <div style={{ display: "flex", alignItems: "center", gap: 14 }}>
                    <>
                      <button
                        onClick={() => setKeysApp(a)}
                        className="btn-ghost"
                        title="Ingest keys"
                        style={{
                          display: "inline-flex",
                          alignItems: "center",
                          gap: 5,
                          fontSize: "var(--fs-caption)",
                          color: "var(--text-2)",
                        }}
                      >
                        <Icon name="apps" size={13} strokeWidth={2} /> Keys
                      </button>
                      {canEdit && (
                        <>
                          <button
                            onClick={() => setEditApp(a)}
                            className="btn-ghost"
                            title="Rename"
                            style={{
                              display: "inline-flex",
                              alignItems: "center",
                              gap: 5,
                              fontSize: "var(--fs-caption)",
                              color: "var(--text-2)",
                            }}
                          >
                            <Icon name="edit" size={13} strokeWidth={2} /> Edit
                          </button>
                          <button
                            onClick={() => setDeleteApp(a)}
                            className="btn-ghost"
                            title="Delete"
                            style={{
                              display: "inline-flex",
                              alignItems: "center",
                              gap: 5,
                              fontSize: "var(--fs-caption)",
                              color: "var(--err-text)",
                            }}
                          >
                            <Icon name="trash" size={13} strokeWidth={2} /> Delete
                          </button>
                        </>
                      )}
                    </>
                    <button
                      onClick={() => navigate(`/apps/${a.appId}/overview`)}
                      className="btn-ghost"
                      style={{ fontSize: "var(--fs-caption)", color: "var(--accent-2)" }}
                    >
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
    <span style={{ display: "inline-flex", gap: 4, flexWrap: "wrap", minWidth: 0 }}>
      {envs.map((e) => (
        <span
          key={e}
          className="mono"
          style={{
            fontSize: "var(--fs-caption)",
            color: "var(--text-3)",
            padding: "2px 6px",
            borderRadius: "var(--r-sm)",
            background: "var(--surface-2)",
          }}
        >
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
    <div className="card" style={{ padding: "16px 18px", minWidth: 0, opacity: 0.85 }}>
      <div style={{ display: "flex", alignItems: "center", gap: 11, marginBottom: 12 }}>
        <span style={{ fontSize: "var(--fs-body)", fontWeight: "var(--fw-bold)", textDecoration: "line-through" }}>
          {app.name}
        </span>
        <span
          className="mono"
          style={{
            fontSize: "var(--fs-caption)",
            color: "var(--text-3)",
            padding: "2px 6px",
            borderRadius: "var(--r-sm)",
            background: "var(--surface-2)",
          }}
        >
          {app.env}
        </span>
        <span style={{ flex: 1 }} />
        <span
          style={{
            fontSize: "var(--fs-caption)",
            fontWeight: "var(--fw-bold)",
            color: failed ? "var(--err-text)" : "var(--warn-text)",
          }}
        >
          {failed ? "Deletion failed" : "Deleting"}
        </span>
      </div>
      <div role="status" style={{ fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
        {failed
          ? `The cleanup stopped: ${job?.error ?? "unknown error"}. Delete the app again to retry.`
          : !job || job.status === "queued"
            ? "Keys revoked. Waiting for the worker to delete the data…"
            : `Keys revoked. Deleting data… ${pct}%${job.currentStep ? ` (${job.currentStep})` : ""}`}
      </div>
      {!failed && (
        <div style={{ marginTop: 8, height: 4, background: "var(--surface-3)", borderRadius: 2, overflow: "hidden" }}>
          <div style={{ width: `${pct}%`, height: "100%", background: "var(--warn)", transition: "width .3s" }} />
        </div>
      )}
    </div>
  );
}
