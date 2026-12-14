import { useState } from "react";
import { useRenameApp } from "../lib/hooks";
import type { AppSummary } from "../lib/types";
import { Dialog } from "./Dialog";
import { ProblemBanner } from "./ui";
import { LIMITS } from "../lib/limits";
import css from "./EditAppModal.module.css";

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
      <form onSubmit={submit} className={css.box}>
        <label htmlFor="app-edit-application-name" className={css.label}>
          Application name
        </label>
        <input
          id="app-edit-application-name"
          data-autofocus
          value={name}
          maxLength={LIMITS.name}
          onChange={(e) => setName(e.target.value)}
          placeholder="e.g. Orders Service"
          className={css.input}
        />
        <div className={css.text}>
          Only the display name changes — the connection string and <span className={`mono ${css.appid}`}>appId</span>{" "}
          stay the same.
        </div>

        {rename.error && (
          <div className={css.box2}>
            <ProblemBanner error={rename.error} />
          </div>
        )}

        <div className={css.row}>
          <button type="button" onClick={onClose} className={`btn ${css.cancel}`}>
            Cancel
          </button>
          <button
            type="submit"
            className={`btn btn-primary ${css.button}`}
            disabled={!trimmed || unchanged || rename.isPending}
          >
            {rename.isPending ? "Saving…" : "Save changes"}
          </button>
        </div>
      </form>
    </Dialog>
  );
}
