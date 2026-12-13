import { useState } from "react";
import { useNavigate } from "react-router-dom";
import { useApps, useRole } from "../lib/hooks";
import { healthMeta, relTime } from "../lib/format";
import { RegisterAppModal } from "../components/RegisterAppModal";
import { EditAppModal } from "../components/EditAppModal";
import { DeleteAppDialog } from "../components/DeleteAppDialog";
import { AppKeysModal } from "../components/AppKeysModal";
import { Icon } from "../components/Icon";
import { Card, EmptyState, ProblemBanner, Skeleton } from "../components/ui";
import type { AppSummary } from "../lib/types";

export function AppsPage() {
  const navigate = useNavigate();
  const { data, isLoading, error, refetch } = useApps();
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
          <p style={{ margin: "4px 0 0", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>{data?.length ?? 0} apps known to this ingest API</p>
        </div>
        {canEdit && (
          <button onClick={() => setRegisterOpen(true)} className="btn btn-primary" style={{ display: "inline-flex", alignItems: "center", gap: 7, padding: "8px 14px" }}>
            <Icon name="plus" size={15} stroke="#fff" strokeWidth={2.2} /> Register app
          </button>
        )}
      </div>

      {isLoading ? (
        <div style={{ display: "grid", gridTemplateColumns: "repeat(2,1fr)", gap: 12 }}>
          {Array.from({ length: 4 }).map((_, i) => <Skeleton key={i} height={150} />)}
        </div>
      ) : error ? (
        <ProblemBanner error={error} onRetry={() => refetch()} />
      ) : !data || data.length === 0 ? (
        <Card><EmptyState title="No applications yet" hint="Register an app to get its connection string, then put it in the app's Metriquee config." action={canEdit ? <button onClick={() => setRegisterOpen(true)} className="btn btn-primary" style={{ padding: "8px 14px" }}>Register app</button> : undefined} /></Card>
      ) : (
        <div style={{ display: "grid", gridTemplateColumns: "repeat(2,1fr)", gap: 12 }}>
          {data.map((a) => {
            const hm = healthMeta(a.currentHealth);
            return (
              // minWidth:0 lets the 1fr track shrink below its content width.
              <div key={a.appId} className="card" style={{ padding: "16px 18px", minWidth: 0 }}>
                <div style={{ display: "flex", alignItems: "center", gap: 11, marginBottom: 14 }}>
                  <span style={{ width: 10, height: 10, borderRadius: "50%", background: hm.color, boxShadow: `0 0 0 4px ${hm.soft}`, flex: "none" }} />
                  <span style={{ fontSize: "var(--fs-body)", fontWeight: "var(--fw-bold)" }}>{a.name}</span>
                  <span className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)", padding: "2px 6px", borderRadius: "var(--r-sm)", background: "var(--surface-2)" }}>{a.env}</span>
                  <span style={{ flex: 1 }} />
                  <span style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)", color: hm.color }}>{hm.label}</span>
                </div>

                <div className="mono" style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>appId {a.appId}</div>

                <div className="mono" style={{ display: "flex", alignItems: "center", justifyContent: "space-between", marginTop: 11, fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
                  <span>last seen {relTime(a.lastSeenAt)}</span>
                  <div style={{ display: "flex", alignItems: "center", gap: 14 }}>
                    <>
                        <button onClick={() => setKeysApp(a)} className="btn-ghost" title="Ingest keys" style={{ display: "inline-flex", alignItems: "center", gap: 5, fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
                          <Icon name="apps" size={13} strokeWidth={2} /> Keys
                        </button>
                        {canEdit && <>
                        <button onClick={() => setEditApp(a)} className="btn-ghost" title="Rename" style={{ display: "inline-flex", alignItems: "center", gap: 5, fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
                          <Icon name="edit" size={13} strokeWidth={2} /> Edit
                        </button>
                        <button onClick={() => setDeleteApp(a)} className="btn-ghost" title="Delete" style={{ display: "inline-flex", alignItems: "center", gap: 5, fontSize: "var(--fs-caption)", color: "var(--err)" }}>
                          <Icon name="trash" size={13} strokeWidth={2} /> Delete
                        </button>
                        </>}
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
