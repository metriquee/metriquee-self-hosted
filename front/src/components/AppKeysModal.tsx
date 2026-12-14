import { useState } from "react";
import { useAppKeys, useCreateKey, useRevokeKey, useRole } from "../lib/hooks";
import { relTime } from "../lib/format";
import type { AppSummary, IngestKey } from "../lib/types";
import { ConnectionStringOnce } from "./ConnectionStringOnce";
import { Dialog } from "./Dialog";
import { Icon } from "./Icon";
import { ProblemBanner, Skeleton } from "./ui";
import css from "./AppKeysModal.module.css";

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
    <Dialog title={<>Ingest keys · {app.name}</>} onClose={onClose} width={620}>
      <div className={css.box}>
        <div className={css.text}>
          To rotate a key: create a new key, put its connection string in the app's config and redeploy, then revoke the
          old key. Both keys work until you revoke one.
        </div>

        {create.data && (
          <div className={css.box2}>
            <ConnectionStringOnce value={create.data.connectionString} label={`New key ${create.data.key.prefix}…`} />
          </div>
        )}

        {(create.error || revoke.error) && (
          <div className={css.box3}>
            <ProblemBanner error={create.error ?? revoke.error} />
          </div>
        )}

        {keys.isLoading ? (
          <Skeleton height={90} />
        ) : keys.error ? (
          <ProblemBanner error={keys.error} onRetry={() => keys.refetch()} />
        ) : (
          <table className={css.table}>
            <thead>
              <tr className={css.label}>
                <th style={th}>Key</th>
                <th style={th}>Created</th>
                <th style={th}>Last used</th>
                <th style={th}>Status</th>
                <th style={th} />
              </tr>
            </thead>
            <tbody>
              {keys.data?.map((k) => (
                <tr key={k.keyId} className={css.box4}>
                  <td style={td} className="mono">
                    {k.prefix}…
                  </td>
                  <td style={td}>{relTime(k.createdAt)}</td>
                  <td style={td}>{k.lastUsedAt ? relTime(k.lastUsedAt) : "never"}</td>
                  <td className={css.td} style={{ ...td, color: k.active ? "var(--ok-text)" : "var(--text-3)" }}>
                    {k.active ? "active" : `revoked ${relTime(k.revokedAt)}`}
                  </td>
                  <td className={css.td2} style={{ ...td }}>
                    {k.active && canEdit && (
                      <button onClick={() => setConfirmRevoke(k)} className={`btn-ghost ${css.revoke}`}>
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
          <div className={css.text2}>
            Revoke <span className="mono">{confirmRevoke.prefix}…</span>? Any app still sending with it gets 401 from
            now on.
            {activeCount <= 1 && (
              <b> It is this app's only active key, so the app stops sending until you give it a new key.</b>
            )}
            <div className={css.row}>
              <button onClick={() => setConfirmRevoke(null)} className={`btn ${css.cancel}`}>
                Cancel
              </button>
              <button
                onClick={() => revoke.mutate(confirmRevoke.keyId, { onSuccess: () => setConfirmRevoke(null) })}
                className={`btn btn-danger ${css.cancel}`}
                disabled={revoke.isPending}
              >
                {revoke.isPending ? "Revoking…" : "Revoke key"}
              </button>
            </div>
          </div>
        )}

        <div className={css.row2}>
          <button
            onClick={() => create.mutate()}
            className={`btn ${css.button}`}
            disabled={!canEdit || create.isPending}
            title={canEdit ? undefined : "Needs the admin role"}
          >
            <Icon name="plus" size={14} strokeWidth={2.2} /> {create.isPending ? "Creating…" : "New key"}
          </button>
          <button onClick={onClose} className={`btn btn-primary ${css.done}`}>
            Done
          </button>
        </div>
      </div>
    </Dialog>
  );
}

const th: React.CSSProperties = { padding: "6px 8px", fontWeight: "var(--fw-bold)" };
const td: React.CSSProperties = { padding: "9px 8px", color: "var(--text-2)" };
