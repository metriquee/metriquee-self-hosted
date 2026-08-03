import { useDeleteApp } from "../lib/hooks";
import type { AppSummary } from "../lib/types";
import { Icon } from "./Icon";
import { ProblemBanner } from "./ui";

export function DeleteAppDialog({ app, onClose }: { app: AppSummary; onClose: () => void }) {
  const del = useDeleteApp();

  const confirm = () => del.mutate(app.appId, { onSuccess: onClose });

  return (
    <>
      <div onClick={onClose} style={{ position: "fixed", inset: 0, background: "rgba(10,19,23,.55)", zIndex: 90, animation: "mq-fade .15s" }} />
      <div className="card" style={{ position: "fixed", top: "50%", left: "50%", transform: "translate(-50%,-50%)", width: 440, maxWidth: "92vw", border: "1px solid var(--border-2)", borderRadius: "var(--r-xl)", boxShadow: "var(--shadow)", zIndex: 91, animation: "mq-fade .15s" }}>
        <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", padding: "16px 18px", borderBottom: "1px solid var(--border)" }}>
          <span style={{ fontSize: "var(--fs-body)", fontWeight: "var(--fw-bold)" }}>Delete application</span>
          <button onClick={onClose} className="btn" style={{ width: 30, height: 30, display: "flex", alignItems: "center", justifyContent: "center", padding: 0 }}>
            <Icon name="close" size={16} strokeWidth={2} />
          </button>
        </div>

        <div style={{ padding: 18 }}>
          <div style={{ fontSize: "var(--fs-caption)", color: "var(--text-2)", lineHeight: 1.55, marginBottom: 16 }}>
            Delete <b style={{ color: "var(--text)" }}>{app.name}</b>? Its connection string stops working
            immediately and the app disappears from this list. Telemetry already collected is left to age
            out on its own. This can't be undone.
          </div>

          {del.error && <div style={{ marginBottom: 14 }}><ProblemBanner error={del.error} /></div>}

          <div style={{ display: "flex", justifyContent: "flex-end", gap: 9 }}>
            <button type="button" onClick={onClose} className="btn" style={{ padding: "8px 15px" }}>Cancel</button>
            <button type="button" onClick={confirm} className="btn btn-danger" disabled={del.isPending} style={{ padding: "8px 16px" }}>
              {del.isPending ? "Deleting…" : "Delete application"}
            </button>
          </div>
        </div>
      </div>
    </>
  );
}
