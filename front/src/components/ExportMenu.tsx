import type { ExportFormat } from "../lib/hooks";
import css from "./ExportMenu.module.css";

// "Export CSV / JSON" for a list, with its current filters. The browser downloads the file directly.
export function ExportMenu({ url }: { url: (format: ExportFormat) => string }) {
  const download = (format: ExportFormat) => {
    const a = document.createElement("a");
    a.href = url(format);
    a.rel = "noopener";
    document.body.appendChild(a);
    a.click();
    a.remove();
  };
  return (
    <div className={css.row} title="Download the list with its current filters (up to 100,000 rows)">
      <span className={css.export}>Export</span>
      {(["csv", "json"] as const).map((f) => (
        <button
          key={f}
          type="button"
          className={`btn ${css.button}`}

          onClick={() => download(f)}
        >
          {f.toUpperCase()}
        </button>
      ))}
    </div>
  );
}
