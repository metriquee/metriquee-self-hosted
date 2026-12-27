import { useState } from "react";
import { Icon } from "./Icon";
import css from "./CopyField.module.css";

// A value to paste somewhere else (an address, a command, a config file), with a copy button.
export function CopyField({ label, value }: { label: string; value: string }) {
  const [state, setState] = useState<"idle" | "copied" | "failed">("idle");

  const copy = async () => {
    try {
      // Missing on plain http, where the browser gives pages no clipboard.
      await navigator.clipboard.writeText(value);
      setState("copied");
    } catch {
      setState(copyBySelection(value) ? "copied" : "failed");
    }
    setTimeout(() => setState("idle"), 1600);
  };

  return (
    <div>
      <div className={css.label}>{label}</div>
      <div className={css.row}>
        <pre className={`mono ${css.value}`}>{value}</pre>
        <button type="button" onClick={copy} className={`btn-ghost ${css.button}`} aria-label={`Copy ${label}`}>
          <Icon name={state === "copied" ? "check" : "copy"} size={13} strokeWidth={2} />
          <span aria-live="polite">
            {state === "copied" ? "Copied" : state === "failed" ? "Select and copy" : "Copy"}
          </span>
        </button>
      </div>
    </div>
  );
}

function copyBySelection(value: string): boolean {
  const area = document.createElement("textarea");
  area.value = value;
  area.style.position = "fixed";
  area.style.opacity = "0";
  document.body.appendChild(area);
  area.select();
  try {
    return document.execCommand("copy");
  } catch {
    return false;
  } finally {
    area.remove();
  }
}
