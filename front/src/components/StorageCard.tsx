import { Fragment, useState } from "react";
import { useRole, useSaveRetentionDefaults, useStorage } from "../lib/hooks";
import { fmtBytes, fmtNum } from "../lib/format";
import type { Retention } from "../lib/types";
import { Card, ProblemBanner, Skeleton } from "./ui";
import { RETENTION_KINDS, RetentionFields, retentionValid, sameRetention } from "./RetentionFields";
import { RetentionCard } from "./RetentionCard";

const GRID = "minmax(140px,1.4fr) repeat(5, 62px) 1fr 1fr 58px";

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
    <Card style={{ padding: "6px 18px 16px", marginBottom: 14 }}>
      <div
        style={{
          padding: "14px 0",
          borderBottom: "1px solid var(--border)",
          fontSize: "var(--fs-sm)",
          fontWeight: "var(--fw-bold)",
        }}
      >
        Storage
      </div>
      {isLoading || !defaults ? (
        error ? (
          <div style={{ paddingTop: 14 }}>
            <ProblemBanner error={error} onRetry={() => refetch()} />
          </div>
        ) : (
          <div style={{ paddingTop: 14 }}>
            <Skeleton height={200} />
          </div>
        )
      ) : (
        <>
          <h3
            style={{
              margin: "16px 0 4px",
              fontSize: "var(--fs-caption)",
              fontWeight: "var(--fw-bold)",
              textTransform: "uppercase",
              letterSpacing: ".04em",
              color: "var(--text-3)",
            }}
          >
            Default retention
          </h3>
          <p style={{ margin: "0 0 12px", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
            New apps start with these. Existing apps keep their own.
          </p>
          <RetentionFields value={defaults} onChange={setDefaults} disabled={!canEdit || saveDefaults.isPending} />
          {canEdit && (
            <div style={{ display: "flex", justifyContent: "flex-end", gap: 8, marginTop: 12 }}>
              <button
                onClick={() => setDefaults(null)}
                disabled={!dirty}
                className="btn-ghost"
                style={{ fontSize: "var(--fs-caption)" }}
              >
                Discard
              </button>
              <button
                onClick={() => saveDefaults.mutate(defaults, { onSuccess: () => setDefaults(null) })}
                disabled={!dirty || !retentionValid(defaults) || saveDefaults.isPending}
                className="btn btn-primary"
                style={{ fontSize: "var(--fs-caption)" }}
              >
                {saveDefaults.isPending ? "Saving…" : "Save defaults"}
              </button>
            </div>
          )}
          {saveDefaults.error && (
            <div style={{ marginTop: 10 }}>
              <ProblemBanner error={saveDefaults.error} />
            </div>
          )}

          <h3
            style={{
              margin: "22px 0 4px",
              fontSize: "var(--fs-caption)",
              fontWeight: "var(--fw-bold)",
              textTransform: "uppercase",
              letterSpacing: ".04em",
              color: "var(--text-3)",
            }}
          >
            Apps
          </h3>
          <p style={{ margin: "0 0 10px", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
            Total: MongoDB {fmtNum(data!.totals.mongoDocs)} documents, {fmtBytes(data!.totals.mongoBytes)} on disk ·{" "}
            {data!.searchAvailable
              ? `Elasticsearch ${fmtNum(data!.totals.searchDocs)} documents, ${fmtBytes(data!.totals.searchBytes)}`
              : "Elasticsearch is unavailable"}
            . Per-app sizes are estimates. Retention in days; ∞ is unlimited.
          </p>
          <div
            role="table"
            aria-label="Storage per app"
            style={{ border: "1px solid var(--border)", borderRadius: "var(--r-lg)", overflow: "hidden" }}
          >
            <div
              role="row"
              className="mono"
              style={{
                display: "grid",
                gridTemplateColumns: GRID,
                padding: "8px 12px",
                background: "var(--surface-2)",
                fontSize: "var(--fs-caption)",
                fontWeight: "var(--fw-bold)",
                color: "var(--text-3)",
                textTransform: "uppercase",
                letterSpacing: ".04em",
              }}
            >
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
            {data!.apps.length === 0 && (
              <div style={{ padding: 14, fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>No apps yet.</div>
            )}
            {data!.apps.map((a) => (
              <Fragment key={a.appId}>
                <div
                  role="row"
                  style={{
                    display: "grid",
                    gridTemplateColumns: GRID,
                    alignItems: "center",
                    padding: "9px 12px",
                    borderTop: "1px solid var(--border)",
                    fontSize: "var(--fs-caption)",
                  }}
                >
                  <span role="cell" style={{ overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" }}>
                    <b>{a.name}</b>{" "}
                    <span className="mono" style={{ color: "var(--text-3)" }}>
                      {a.env}
                    </span>
                    {a.job && <span style={{ color: "var(--accent-2)" }}> · applying…</span>}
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
                  <span role="cell" style={{ textAlign: "right" }}>
                    {canEdit && (
                      <button
                        onClick={() => setEditing((e) => (e === a.appId ? null : a.appId))}
                        aria-expanded={editing === a.appId}
                        className="btn-ghost"
                        style={{ fontSize: "var(--fs-caption)", padding: "3px 8px" }}
                      >
                        {editing === a.appId ? "Close" : "Edit"}
                      </button>
                    )}
                  </span>
                </div>
                {editing === a.appId && (
                  <div
                    style={{
                      padding: "4px 12px 0",
                      borderTop: "1px solid var(--border)",
                      background: "var(--surface-2)",
                    }}
                  >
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
