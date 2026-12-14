import { useState } from "react";
import { Icon } from "./Icon";
import css from "./ConnectionStringOnce.module.css";

// A freshly created connection string. It holds the full ingest key, which the server never returns
// again, so the operator has to copy it now.
export function ConnectionStringOnce({ value, label, note }: { value: string; label: string; note?: string }) {
  const [copied, setCopied] = useState(false);

  const copy = () => {
    navigator.clipboard?.writeText(value).catch(() => {});
    setCopied(true);
    setTimeout(() => setCopied(false), 1300);
  };

  return (
    <div>
      <div className={css.row}>
        <Icon name="bell" size={14} strokeWidth={2} />
        <span>
          {note ?? "Copy it now. This is the only time the full key is shown; afterwards only its prefix is visible."}
        </span>
      </div>
      <label className={css.label}>{label}</label>
      <div className={css.row2}>
        <span className={`mono ${css.value}`}>{value}</span>
        <button
          onClick={copy}
          className={`btn-ghost ${css.button}`}
          style={{ color: copied ? "var(--ok-text)" : "var(--accent-2)" }}
        >
          <Icon name={copied ? "check" : "copy"} size={13} strokeWidth={2} />
          {copied ? "Copied" : "Copy"}
        </button>
      </div>
    </div>
  );
}
