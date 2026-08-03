import { QUERY_API_BASE } from "../lib/auth";
import { useRetention } from "../lib/hooks";
import { Card, ProblemBanner, Skeleton } from "../components/ui";

export function SettingsPage() {
  const { data, isLoading, error, refetch } = useRetention();

  return (
    <div style={{ padding: "18px 22px 40px", maxWidth: 840 }}>
      <div style={{ marginBottom: 18 }}>
        <h1 style={{ margin: 0, fontSize: "var(--fs-subtitle)", fontWeight: "var(--fw-bold)" }}>Settings</h1>
        <p style={{ margin: "4px 0 0", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>Read-only ingest API configuration exposed by the Query API.</p>
      </div>

      <Card style={{ padding: "6px 18px", marginBottom: 14 }}>
        <div style={{ padding: "14px 0", fontSize: "var(--fs-sm)", fontWeight: "var(--fw-bold)", borderBottom: "1px solid var(--border)" }}>Data retention</div>
        {isLoading ? (
          <div style={{ padding: "14px 0" }}><Skeleton height={48} /></div>
        ) : error ? (
          <div style={{ padding: "14px 0" }}><ProblemBanner error={error} onRetry={() => refetch()} /></div>
        ) : (
          <>
            <Row label="Managed retention" value={data!.managed ? "Enabled" : "Not configured"} valueColor={data!.managed ? "var(--ok)" : "var(--text-2)"} />
            <Row label="Max query range" value={`${data!.maxQueryRangeDays} days`} />
            <div style={{ padding: "13px 0", fontSize: "var(--fs-caption)", color: "var(--text-3)", lineHeight: 1.5 }}>{data!.note}</div>
          </>
        )}
      </Card>

      <Card style={{ padding: "6px 18px" }}>
        <div style={{ padding: "14px 0", fontSize: "var(--fs-sm)", fontWeight: "var(--fw-bold)", borderBottom: "1px solid var(--border)" }}>Connection</div>
        <Row label="Query API" value={QUERY_API_BASE} mono />
        <div style={{ padding: "13px 0", fontSize: "var(--fs-caption)", color: "var(--text-3)", lineHeight: 1.5 }}>
          Capture/privacy toggles, masked-field patterns, and team management are not exposed by the Query API and are intentionally omitted from this read-only dashboard.
        </div>
      </Card>
    </div>
  );
}

function Row({ label, value, valueColor, mono }: { label: string; value: string; valueColor?: string; mono?: boolean }) {
  return (
    <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", padding: "13px 0", borderBottom: "1px solid var(--border)", gap: 16 }}>
      <div style={{ fontSize: "var(--fs-sm)", fontWeight: "var(--fw-medium)" }}>{label}</div>
      <span className={mono ? "mono" : undefined} style={{ fontSize: "var(--fs-caption)", fontWeight: "var(--fw-bold)", color: valueColor ?? "var(--text)", padding: "5px 12px", borderRadius: "var(--r-lg)", background: "var(--surface-2)", border: "1px solid var(--border-2)", maxWidth: "60%", overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" }}>
        {value}
      </span>
    </div>
  );
}
