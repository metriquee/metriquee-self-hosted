import { Fragment, useState } from "react";
import { useRole, useSaveRetentionDefaults, useStorage } from "../lib/hooks";
import { fmtBytes, fmtNum } from "../lib/format";
import type { Retention } from "../lib/types";
import { Card, ProblemBanner, Skeleton } from "./ui";
import { RETENTION_KINDS, RetentionFields, retentionValid, sameRetention } from "./RetentionFields";
import { RetentionCard } from "./RetentionCard";
import css from "./StorageCard.module.css";

// Settings → Storage: the retention new apps start from, and every app's retention and storage.
export function StorageCard() {
  const { data, isLoading, error, refetch } = useStorage();
  const saveDefaults = useSaveRetentionDefaults();
  const { canEdit } = useRole();
  // Unsaved edits; null shows the saved defaults.
  const [edited, setDefaults] = useState<Retention | null>(null);
  const [editing, setEditing] = useState<string | null>(null);

  const defaults = edited ?? data?.defaults ?? null;

  const dirty = !!data && !!defaults && !sameRetention(defaults, data.defaults);

  return (
    <Card className={css.box}>
      <div className={css.storage}>Storage</div>
      {isLoading || !defaults ? (
        error ? (
          <div className={css.box2}>
            <ProblemBanner error={error} onRetry={() => refetch()} />
          </div>
        ) : (
          <div className={css.box2}>
            <Skeleton height={200} />
          </div>
        )
      ) : (
        <>
          <h3 className={css.defaultRetention}>Default retention</h3>
          <p className={css.text}>New apps start with these. Existing apps keep their own.</p>
          <RetentionFields value={defaults} onChange={setDefaults} disabled={!canEdit || saveDefaults.isPending} />
          {canEdit && (
            <div className={css.row}>
              <button onClick={() => setDefaults(null)} disabled={!dirty} className={`btn-ghost ${css.discard}`}>
                Discard
              </button>
              <button
                onClick={() => saveDefaults.mutate(defaults, { onSuccess: () => setDefaults(null) })}
                disabled={!dirty || !retentionValid(defaults) || saveDefaults.isPending}
                className={`btn btn-primary ${css.discard}`}
              >
                {saveDefaults.isPending ? "Saving…" : "Save defaults"}
              </button>
            </div>
          )}
          {saveDefaults.error && (
            <div className={css.box3}>
              <ProblemBanner error={saveDefaults.error} />
            </div>
          )}

          <h3 className={css.apps}>Apps</h3>
          <p className={css.text2}>
            Total: MongoDB {fmtNum(data!.totals.mongoDocs)} documents, {fmtBytes(data!.totals.mongoBytes)} on disk ·{" "}
            {data!.searchAvailable
              ? `Elasticsearch ${fmtNum(data!.totals.searchDocs)} documents, ${fmtBytes(data!.totals.searchBytes)}`
              : "Elasticsearch is unavailable"}
            . Per-app sizes are estimates. Retention in days; ∞ is unlimited.
          </p>
          <div role="table" aria-label="Storage per app" className={css.table}>
            <div role="row" className={`mono ${css.grid} ${css.cols}`}>
              <span role="columnheader">App</span>
              {RETENTION_KINDS.map((k) => (
                <span role="columnheader" key={k.key} title={k.label}>
                  {k.key === "exceptions" ? "Exc" : k.key}
                </span>
              ))}
              <span role="columnheader">MongoDB</span>
              <span role="columnheader">Search</span>
              <span />
            </div>
            {data!.apps.length === 0 && <div className={css.noAppsYet}>No apps yet.</div>}
            {data!.apps.map((a) => (
              <Fragment key={a.appId}>
                <div role="row" className={`${css.grid2} ${css.cols}`}>
                  <span role="cell" className={css.box5}>
                    <b>{a.name}</b> <span className={`mono ${css.env}`}>{a.env}</span>
                    {a.job && <span className={css.applying}> · applying…</span>}
                  </span>
                  {RETENTION_KINDS.map((k) => (
                    <span
                      role="cell"
                      key={k.key}
                      className="mono"
                      style={{ color: a.retention[k.key] === null ? "var(--warn-text)" : undefined }}
                    >
                      {a.retention[k.key] ?? "∞"}
                    </span>
                  ))}
                  <span role="cell" className="mono">
                    {fmtNum(a.mongoDocs)} · {fmtBytes(a.mongoBytes)}
                  </span>
                  <span role="cell" className="mono">
                    {data!.searchAvailable ? `${fmtNum(a.searchDocs)} · ${fmtBytes(a.searchBytes)}` : "—"}
                  </span>
                  <span role="cell" className={css.box6}>
                    {canEdit && (
                      <button
                        onClick={() => setEditing((e) => (e === a.appId ? null : a.appId))}
                        aria-expanded={editing === a.appId}
                        className={`btn-ghost ${css.button}`}
                      >
                        {editing === a.appId ? "Close" : "Edit"}
                      </button>
                    )}
                  </span>
                </div>
                {editing === a.appId && (
                  <div className={css.box7}>
                    <RetentionCard appId={a.appId} />
                  </div>
                )}
              </Fragment>
            ))}
          </div>
        </>
      )}
    </Card>
  );
}
