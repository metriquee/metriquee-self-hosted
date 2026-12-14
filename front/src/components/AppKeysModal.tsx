import { useState } from "react";
import { useAppKeys, useCreateKey, useRevokeKey, useRole } from "../lib/hooks";
import { relTime } from "../lib/format";
import type { AppSummary, IngestKey } from "../lib/types";
import { ConnectionStringOnce } from "./ConnectionStringOnce";
import { Icon } from "./Icon";
import { ProblemBanner, Skeleton } from "./ui";

// Ingest keys of one app. Rotation is manual: create a new key, deploy it to the app, then revoke the
// old one — the app keeps sending the whole time because both keys work until the revoke.
export function AppKeysModal({ app, onClose }: { app: AppSummary; onClose: () => void }) {
  const keys = useAppKeys(app.appId);
  const create = useCreateKey(app.appId);
  const revoke = useRevokeKey(app.appId);
  const [confirmRevoke, setConfirmRevoke] = useState<IngestKey | null>(null);
  const { canEdit } = useRole();
  const activeCount = keys.data?.filter((k) => k.active).length ?? 0;

  return (
    <>
      <div
        onClick={onClose}
        style={{ position: "fixed", inset: 0, background: "rgba(10,19,23,.55)", zIndex: 90, animation: "mq-fade .15s" }}
      />
      <div
        className="card"
        style={{
          position: "fixed",
          top: "50%",
          left: "50%",
          transform: "translate(-50%,-50%)",
          width: 620,
          maxWidth: "94vw",
          maxHeight: "88vh",
          overflow: "auto",
          border: "1px solid var(--border-2)",
          borderRadius: "var(--r-xl)",
          boxShadow: "var(--shadow)",
          zIndex: 91,
          animation: "mq-fade .15s",
        }}
      >
        <div
          style={{
            display: "flex",
            alignItems: "center",
            justifyContent: "space-between",
            padding: "16px 18px",
            borderBottom: "1px solid var(--border)",
          }}
        >
          <span style={{ fontSize: "var(--fs-body)", fontWeight: "var(--fw-bold)" }}>Ingest keys · {app.name}</span>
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

        <div style={{ padding: 18 }}>
          <div style={{ fontSize: "var(--fs-caption)", color: "var(--text-2)", lineHeight: 1.55, marginBottom: 14 }}>
            To rotate a key: create a new key, put its connection string in the app's config and redeploy, then revoke
            the old key. Both keys work until you revoke one.
          </div>

          {create.data && (
            <div style={{ marginBottom: 16 }}>
              <ConnectionStringOnce value={create.data.connectionString} label={`New key ${create.data.key.prefix}…`} />
            </div>
          )}

          {(create.error || revoke.error) && (
            <div style={{ marginBottom: 14 }}>
              <ProblemBanner error={create.error ?? revoke.error} />
            </div>
          )}

          {keys.isLoading ? (
            <Skeleton height={90} />
          ) : keys.error ? (
            <ProblemBanner error={keys.error} onRetry={() => keys.refetch()} />
          ) : (
            <table style={{ width: "100%", borderCollapse: "collapse", fontSize: "var(--fs-caption)" }}>
              <thead>
                <tr
                  style={{
                    color: "var(--text-3)",
                    textAlign: "left",
                    textTransform: "uppercase",
                    letterSpacing: ".04em",
                  }}
                >
                  <th style={th}>Key</th>
                  <th style={th}>Created</th>
                  <th style={th}>Last used</th>
                  <th style={th}>Status</th>
                  <th style={th} />
                </tr>
              </thead>
              <tbody>
                {keys.data?.map((k) => (
                  <tr key={k.keyId} style={{ borderTop: "1px solid var(--border)" }}>
                    <td style={td} className="mono">
                      {k.prefix}…
                    </td>
                    <td style={td}>{relTime(k.createdAt)}</td>
                    <td style={td}>{k.lastUsedAt ? relTime(k.lastUsedAt) : "never"}</td>
                    <td
                      style={{ ...td, color: k.active ? "var(--ok)" : "var(--text-3)", fontWeight: "var(--fw-bold)" }}
                    >
                      {k.active ? "active" : `revoked ${relTime(k.revokedAt)}`}
                    </td>
                    <td style={{ ...td, textAlign: "right" }}>
                      {k.active && canEdit && (
                        <button
                          onClick={() => setConfirmRevoke(k)}
                          className="btn-ghost"
                          style={{ color: "var(--err)", fontSize: "var(--fs-caption)" }}
                        >
                          Revoke
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}

          {confirmRevoke && (
            <div
              style={{
                marginTop: 14,
                padding: "12px 14px",
                background: "var(--err-soft)",
                borderRadius: "var(--r-lg)",
                fontSize: "var(--fs-caption)",
                lineHeight: 1.55,
              }}
            >
              Revoke <span className="mono">{confirmRevoke.prefix}…</span>? Any app still sending with it gets 401 from
              now on.
              {activeCount <= 1 && (
                <b> It is this app's only active key, so the app stops sending until you give it a new key.</b>
              )}
              <div style={{ display: "flex", justifyContent: "flex-end", gap: 9, marginTop: 10 }}>
                <button onClick={() => setConfirmRevoke(null)} className="btn" style={{ padding: "6px 13px" }}>
                  Cancel
                </button>
                <button
                  onClick={() => revoke.mutate(confirmRevoke.keyId, { onSuccess: () => setConfirmRevoke(null) })}
                  className="btn btn-danger"
                  disabled={revoke.isPending}
                  style={{ padding: "6px 13px" }}
                >
                  {revoke.isPending ? "Revoking…" : "Revoke key"}
                </button>
              </div>
            </div>
          )}

          <div style={{ display: "flex", justifyContent: "space-between", marginTop: 18 }}>
            <button
              onClick={() => create.mutate()}
              className="btn"
              disabled={!canEdit || create.isPending}
              title={canEdit ? undefined : "Needs the admin role"}
              style={{ display: "inline-flex", alignItems: "center", gap: 6, padding: "8px 14px" }}
            >
              <Icon name="plus" size={14} strokeWidth={2.2} /> {create.isPending ? "Creating…" : "New key"}
            </button>
            <button onClick={onClose} className="btn btn-primary" style={{ padding: "8px 16px" }}>
              Done
            </button>
          </div>
        </div>
      </div>
    </>
  );
}

const th: React.CSSProperties = { padding: "6px 8px", fontWeight: "var(--fw-bold)" };
const td: React.CSSProperties = { padding: "9px 8px", color: "var(--text-2)" };
