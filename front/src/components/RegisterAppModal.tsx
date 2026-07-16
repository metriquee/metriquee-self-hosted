import { useState } from "react";
import { useRegisterApp } from "../lib/hooks";
import type { RegisterAppResponse } from "../lib/types";
import { Icon } from "./Icon";
import { ProblemBanner } from "./ui";

const ENVS = ["prod", "staging", "dev"];

export function RegisterAppModal({ onClose }: { onClose: () => void }) {
  const [name, setName] = useState("");
  const [env, setEnv] = useState("prod");
  const [copied, setCopied] = useState(false);
  const register = useRegisterApp();
  const created: RegisterAppResponse | undefined = register.data;

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    if (name.trim()) register.mutate({ name: name.trim(), env });
  };

  const copyKey = () => {
    if (!created) return;
    navigator.clipboard?.writeText(created.connectionString).catch(() => {});
    setCopied(true);
    setTimeout(() => setCopied(false), 1300);
  };

  return (
    <>
      <div onClick={onClose} style={{ position: "fixed", inset: 0, background: "rgba(3,6,10,.55)", zIndex: 90, animation: "mq-fade .15s" }} />
      <div className="card" style={{ position: "fixed", top: "50%", left: "50%", transform: "translate(-50%,-50%)", width: 440, maxWidth: "92vw", border: "1px solid var(--border-2)", borderRadius: 14, boxShadow: "var(--shadow)", zIndex: 91, animation: "mq-fade .15s" }}>
        <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", padding: "16px 18px", borderBottom: "1px solid var(--border)" }}>
          <span style={{ fontSize: 15, fontWeight: 700 }}>{created ? "Application registered" : "Register application"}</span>
          <button onClick={onClose} className="btn" style={{ width: 30, height: 30, display: "flex", alignItems: "center", justifyContent: "center", padding: 0 }}>
            <Icon name="close" size={16} strokeWidth={2} />
          </button>
        </div>

        {created ? (
          <div style={{ padding: 18 }}>
            <div style={{ fontSize: 12.5, color: "var(--text-2)", marginBottom: 14 }}>
              <b style={{ color: "var(--text)" }}>{created.name}</b> is registered. Copy its connection string now — it is shown only once.
            </div>
            <label style={labelStyle}>Connection string (appId {created.appId})</label>
            <div style={{ display: "flex", alignItems: "center", gap: 8, padding: "10px 12px", background: "var(--surface-2)", border: "1px solid var(--border)", borderRadius: 9 }}>
              <span className="mono" style={{ flex: 1, fontSize: 12, color: "var(--accent-2)", wordBreak: "break-all" }}>{created.connectionString}</span>
              <button onClick={copyKey} className="btn-ghost" style={{ display: "inline-flex", alignItems: "center", gap: 5, fontSize: 11, color: copied ? "var(--ok)" : "var(--accent-2)", flex: "none" }}>
                <Icon name={copied ? "check" : "copy"} size={13} strokeWidth={2} />
                {copied ? "Copied" : "Copy"}
              </button>
            </div>
            <div style={{ fontSize: 11, color: "var(--text-3)", marginTop: 8, lineHeight: 1.5 }}>
              Add it to your app's <span className="mono" style={{ color: "var(--text-2)" }}>Metriquee:Sender:ConnectionString</span> config and enable the sender sink. The ingest API accepts the key within ~30s; telemetry appears shortly after.
            </div>
            <div style={{ display: "flex", justifyContent: "flex-end", marginTop: 18 }}>
              <button onClick={onClose} className="btn btn-primary" style={{ padding: "8px 16px" }}>Done</button>
            </div>
          </div>
        ) : (
          <form onSubmit={submit} style={{ padding: 18 }}>
            <label style={labelStyle}>Application name</label>
            <input autoFocus value={name} onChange={(e) => setName(e.target.value)} placeholder="e.g. Orders Service" style={{ width: "100%", padding: "9px 12px", fontSize: 13, marginBottom: 16 }} />

            <label style={labelStyle}>Environment</label>
            <div style={{ display: "flex", gap: 8, marginBottom: 18 }}>
              {ENVS.map((v) => {
                const active = env === v;
                return (
                  <button type="button" key={v} onClick={() => setEnv(v)} className="mono" style={{ flex: 1, padding: "9px 0", border: `1px solid ${active ? "var(--accent)" : "var(--border-2)"}`, borderRadius: 9, background: active ? "var(--accent-soft)" : "var(--surface-2)", color: active ? "var(--accent-2)" : "var(--text-2)", cursor: "pointer", fontSize: 12.5, fontWeight: 600 }}>
                    {v}
                  </button>
                );
              })}
            </div>

            {register.error && <div style={{ marginBottom: 14 }}><ProblemBanner error={register.error} /></div>}

            <div style={{ display: "flex", justifyContent: "flex-end", gap: 9 }}>
              <button type="button" onClick={onClose} className="btn" style={{ padding: "8px 15px" }}>Cancel</button>
              <button type="submit" className="btn btn-primary" disabled={!name.trim() || register.isPending} style={{ padding: "8px 16px" }}>
                {register.isPending ? "Creating…" : "Create application"}
              </button>
            </div>
          </form>
        )}
      </div>
    </>
  );
}

const labelStyle: React.CSSProperties = {
  display: "block",
  fontSize: 11,
  fontWeight: 600,
  letterSpacing: ".04em",
  textTransform: "uppercase",
  color: "var(--text-3)",
  marginBottom: 7,
};
