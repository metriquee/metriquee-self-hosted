import type { ExportFormat } from "../lib/hooks";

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
    <div
      style={{ display: "inline-flex", alignItems: "center", gap: 4 }}
      title="Download the list with its current filters (up to 100,000 rows)"
    >
      <span style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>Export</span>
      {(["csv", "json"] as const).map((f) => (
        <button
          key={f}
          type="button"
          className="btn"
          style={{ padding: "5px 9px", fontSize: "var(--fs-caption)" }}
          onClick={() => download(f)}
        >
          {f.toUpperCase()}
        </button>
      ))}
    </div>
  );
}
