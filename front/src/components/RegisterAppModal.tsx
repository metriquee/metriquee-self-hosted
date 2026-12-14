import { useState } from "react";
import { useRegisterApp, useRetentionDefaults } from "../lib/hooks";
import type { RegisterAppResponse, Retention } from "../lib/types";
import { RetentionFields, retentionValid } from "./RetentionFields";
import { ConnectionStringOnce } from "./ConnectionStringOnce";
import { Dialog } from "./Dialog";
import { ProblemBanner } from "./ui";
import { LIMITS } from "../lib/limits";
import css from "./RegisterAppModal.module.css";

const ENVS = ["prod", "staging", "dev"];

export function RegisterAppModal({ onClose }: { onClose: () => void }) {
  const [name, setName] = useState("");
  const [env, setEnv] = useState("prod");
  const register = useRegisterApp();
  const defaults = useRetentionDefaults();
  // Starts from the instance's default retention (Settings → Storage) until edited.
  const [edited, setRetention] = useState<Retention | null>(null);
  const retention = edited ?? defaults.data ?? null;
  const created: RegisterAppResponse | undefined = register.data;

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    if (name.trim() && retention && retentionValid(retention)) register.mutate({ name: name.trim(), env, retention });
  };

  return (
    <Dialog title={created ? "Application registered" : "Register application"} onClose={onClose} width={520}>
      {created ? (
        <div className={css.box}>
          <div className={css.text}>
            <b className={css.name}>{created.name}</b> is registered (appId{" "}
            <span className="mono">{created.appId}</span>).
          </div>
          <ConnectionStringOnce value={created.connectionString} label="Connection string" />
          <div className={css.text2}>
            Put it in your app's{" "}
            <span className={`mono ${css.metriqueeSenderConnectionstring}`}>Metriquee:Sender:ConnectionString</span>{" "}
            config. The key works at once; telemetry appears within seconds. Manage keys later from the app's{" "}
            <b>Keys</b> button.
          </div>
          <div className={css.row}>
            <button onClick={onClose} className={`btn btn-primary ${css.done}`}>
              Done
            </button>
          </div>
        </div>
      ) : (
        <form onSubmit={submit} className={css.box}>
          <label htmlFor="app-register-application-name" className={css.label}>
            Application name
          </label>
          <input
            id="app-register-application-name"
            data-autofocus
            value={name}
            maxLength={LIMITS.name}
            onChange={(e) => setName(e.target.value)}
            placeholder="e.g. Orders Service"
            className={css.input}
          />

          <div id="app-register-environment" className={css.label}>
            Environment
          </div>
          <div role="group" aria-labelledby="app-register-environment" className={css.row2}>
            {ENVS.map((v) => {
              const active = env === v;
              return (
                <button
                  type="button"
                  key={v}
                  onClick={() => setEnv(v)}
                  aria-pressed={active}
                  className={`mono ${css.v}`}
                  style={{
                    border: `1px solid ${active ? "var(--accent)" : "var(--border-2)"}`,
                    borderRadius: "var(--r-lg)",
                    background: active ? "var(--accent-soft)" : "var(--surface-2)",
                    color: active ? "var(--accent-2)" : "var(--text-2)",
                  }}
                >
                  {v}
                </button>
              );
            })}
          </div>

          <div id="app-register-data-retention" className={css.label}>
            Data retention
          </div>
          <div role="group" aria-labelledby="app-register-data-retention" className={css.box2}>
            {retention ? (
              <RetentionFields value={retention} onChange={setRetention} />
            ) : defaults.error ? (
              <ProblemBanner error={defaults.error} onRetry={() => defaults.refetch()} />
            ) : (
              <div className={css.loadingDefaults}>Loading defaults…</div>
            )}
          </div>

          {register.error && (
            <div className={css.box3}>
              <ProblemBanner error={register.error} />
            </div>
          )}

          <div className={css.row3}>
            <button type="button" onClick={onClose} className={`btn ${css.cancel}`}>
              Cancel
            </button>
            <button
              type="submit"
              className={`btn btn-primary ${css.done}`}
              disabled={!name.trim() || !retention || !retentionValid(retention) || register.isPending}
            >
              {register.isPending ? "Creating…" : "Create application"}
            </button>
          </div>
        </form>
      )}
    </Dialog>
  );
}
