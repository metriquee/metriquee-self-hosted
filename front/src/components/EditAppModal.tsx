import { useState } from "react";
import { useRenameApp } from "../lib/hooks";
import type { AppSummary } from "../lib/types";
import { Dialog } from "./Dialog";
import { ProblemBanner } from "./ui";
import { LIMITS } from "../lib/limits";

export function EditAppModal({ app, onClose }: { app: AppSummary; onClose: () => void }) {
  const [name, setName] = useState(app.name);
  const rename = useRenameApp();
  const trimmed = name.trim();
  const unchanged = trimmed === app.name;

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!trimmed || unchanged) return;
    rename.mutate({ appId: app.appId, name: trimmed }, { onSuccess: onClose });
  };

  return (
    <Dialog title="Rename application" onClose={onClose} width={440}>
      <form onSubmit={submit} style={{ padding: 18 }}>
        <label htmlFor="app-edit-application-name" style={labelStyle}>
          Application name
        </label>
        <input
          id="app-edit-application-name"
          data-autofocus
          value={name}
          maxLength={LIMITS.name}
          onChange={(e) => setName(e.target.value)}
          placeholder="e.g. Orders Service"
          style={{ width: "100%", padding: "9px 12px", fontSize: "var(--fs-sm)", marginBottom: 8 }}
        />
        <div style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)", marginBottom: 16, lineHeight: 1.5 }}>
          Only the display name changes — the connection string and{" "}
          <span className="mono" style={{ color: "var(--text-2)" }}>
            appId
          </span>{" "}
          stay the same.
        </div>

        {rename.error && (
          <div style={{ marginBottom: 14 }}>
            <ProblemBanner error={rename.error} />
          </div>
        )}

        <div style={{ display: "flex", justifyContent: "flex-end", gap: 9 }}>
          <button type="button" onClick={onClose} className="btn" style={{ padding: "8px 15px" }}>
            Cancel
          </button>
          <button
            type="submit"
            className="btn btn-primary"
            disabled={!trimmed || unchanged || rename.isPending}
            style={{ padding: "8px 16px" }}
          >
            {rename.isPending ? "Saving…" : "Save changes"}
          </button>
        </div>
      </form>
    </Dialog>
  );
}

const labelStyle: React.CSSProperties = {
  display: "block",
  fontSize: "var(--fs-caption)",
  fontWeight: "var(--fw-bold)",
  letterSpacing: ".04em",
  textTransform: "uppercase",
  color: "var(--text-3)",
  marginBottom: 7,
};
