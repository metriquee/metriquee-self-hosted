import { useState } from "react";
import { Icon } from "./Icon";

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
      <div
        style={{
          display: "flex",
          gap: 8,
          alignItems: "flex-start",
          padding: "9px 12px",
          marginBottom: 10,
          background: "var(--warn-soft)",
          color: "var(--warn-text)",
          borderRadius: "var(--r-lg)",
          fontSize: "var(--fs-caption)",
          lineHeight: 1.5,
        }}
      >
        <Icon name="bell" size={14} strokeWidth={2} />
        <span>
          {note ?? "Copy it now. This is the only time the full key is shown; afterwards only its prefix is visible."}
        </span>
      </div>
      <label
        style={{
          display: "block",
          fontSize: "var(--fs-caption)",
          fontWeight: "var(--fw-bold)",
          letterSpacing: ".04em",
          textTransform: "uppercase",
          color: "var(--text-3)",
          marginBottom: 7,
        }}
      >
        {label}
      </label>
      <div
        style={{
          display: "flex",
          alignItems: "center",
          gap: 8,
          padding: "10px 12px",
          background: "var(--surface-2)",
          border: "1px solid var(--border)",
          borderRadius: "var(--r-lg)",
        }}
      >
        <span
          className="mono"
          style={{ flex: 1, fontSize: "var(--fs-caption)", color: "var(--accent-2)", wordBreak: "break-all" }}
        >
          {value}
        </span>
        <button
          onClick={copy}
          className="btn-ghost"
          style={{
            display: "inline-flex",
            alignItems: "center",
            gap: 5,
            fontSize: "var(--fs-caption)",
            color: copied ? "var(--ok-text)" : "var(--accent-2)",
            flex: "none",
          }}
        >
          <Icon name={copied ? "check" : "copy"} size={13} strokeWidth={2} />
          {copied ? "Copied" : "Copy"}
        </button>
      </div>
    </div>
  );
}
