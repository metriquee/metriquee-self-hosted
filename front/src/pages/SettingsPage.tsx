import { QUERY_API_BASE } from "../lib/auth";
import { useConnection, useRole, useVersion } from "../lib/hooks";
import { UsersCard } from "../components/UsersCard";
import { SsoCard } from "../components/SsoCard";
import { AccountCard } from "../components/AccountCard";
import { DeadLettersCard } from "../components/DeadLettersCard";
import { StorageCard } from "../components/StorageCard";
import { Card, ProblemBanner, Skeleton } from "../components/ui";

export function SettingsPage() {
  const version = useVersion();
  const connection = useConnection();
  const { isSuperAdmin, canEdit } = useRole();

  return (
    <div style={{ padding: "18px 22px 40px", maxWidth: 840 }}>
      <div style={{ marginBottom: 18 }}>
        <h1 style={{ margin: 0, fontSize: "var(--fs-subtitle)", fontWeight: "var(--fw-bold)" }}>Settings</h1>
        <p style={{ margin: "4px 0 0", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
          Instance configuration and, for superadmins, user management.
        </p>
      </div>

      <AccountCard />
      {isSuperAdmin && <UsersCard />}
      {isSuperAdmin && <SsoCard />}
      {canEdit && <DeadLettersCard />}

      <StorageCard />

      <Card style={{ padding: "6px 18px", marginBottom: 14 }}>
        <div
          style={{
            padding: "14px 0",
            fontSize: "var(--fs-sm)",
            fontWeight: "var(--fw-bold)",
            borderBottom: "1px solid var(--border)",
          }}
        >
          Connection
        </div>
        {connection.isLoading ? (
          <div style={{ padding: "14px 0" }}>
            <Skeleton height={24} />
          </div>
        ) : connection.error ? (
          <div style={{ padding: "14px 0" }}>
            <ProblemBanner error={connection.error} onRetry={() => connection.refetch()} />
          </div>
        ) : (
          <>
            <Row label="Ingest address" value={connection.data!.ingestUrl} mono />
            <Row label="Connection string" value={connection.data!.connectionStringFormat} mono />
          </>
        )}
        <Row label="Query API" value={QUERY_API_BASE} mono />
        <div style={{ padding: "13px 0", fontSize: "var(--fs-caption)", color: "var(--text-3)", lineHeight: 1.5 }}>
          An app sends to the ingest address with its own key in place of <span className="mono">&lt;api-key&gt;</span>{" "}
          (each app's string is shown once, when the app or key is created). Put it in{" "}
          <span className="mono">{connection.data?.configKey ?? "Metriquee:Sender:ConnectionString"}</span> or the
          environment variable <span className="mono">Metriquee__Sender__ConnectionString</span>. Capture toggles and
          masked fields are set in the app's SDK options; retention, log levels and search settings per app are on its
          App settings page.
        </div>
      </Card>

      {/* Quote this in a bug report — it identifies the exact build, which a
          version-less install could never do. */}
      <Card style={{ padding: "6px 18px" }}>
        <div
          style={{
            padding: "14px 0",
            fontSize: "var(--fs-sm)",
            fontWeight: "var(--fw-bold)",
            borderBottom: "1px solid var(--border)",
          }}
        >
          Build
        </div>
        {version.isLoading ? (
          <div style={{ padding: "14px 0" }}>
            <Skeleton height={24} />
          </div>
        ) : version.error ? (
          <div style={{ padding: "14px 0" }}>
            <ProblemBanner error={version.error} onRetry={() => version.refetch()} />
          </div>
        ) : (
          <>
            <Row
              label="Version"
              value={version.data!.version === "0.0.0-dev" ? "Unreleased build" : version.data!.version}
              valueColor={version.data!.version === "0.0.0-dev" ? "var(--text-2)" : undefined}
              mono={version.data!.version !== "0.0.0-dev"}
            />
            {version.data!.revision !== "unknown" && (
              <Row label="Commit" value={version.data!.revision.slice(0, 12)} mono />
            )}
            <div style={{ padding: "13px 0", fontSize: "var(--fs-caption)", color: "var(--text-3)", lineHeight: 1.5 }}>
              Reported by the Query API container. Upgrade by changing <span className="mono">METRIQUEE_VERSION</span>{" "}
              in <span className="mono">.env</span>, then{" "}
              <span className="mono">docker compose pull &amp;&amp; docker compose up -d</span>.
            </div>
          </>
        )}
      </Card>
    </div>
  );
}

function Row({
  label,
  value,
  valueColor,
  mono,
}: {
  label: string;
  value: string;
  valueColor?: string;
  mono?: boolean;
}) {
  return (
    <div
      style={{
        display: "flex",
        alignItems: "center",
        justifyContent: "space-between",
        padding: "13px 0",
        borderBottom: "1px solid var(--border)",
        gap: 16,
      }}
    >
      <div style={{ fontSize: "var(--fs-sm)", fontWeight: "var(--fw-medium)" }}>{label}</div>
      <span
        title={value}
        className={mono ? "mono" : undefined}
        style={{
          fontSize: "var(--fs-caption)",
          fontWeight: "var(--fw-bold)",
          color: valueColor ?? "var(--text)",
          padding: "5px 12px",
          borderRadius: "var(--r-lg)",
          background: "var(--surface-2)",
          border: "1px solid var(--border-2)",
          maxWidth: "60%",
          overflow: "hidden",
          textOverflow: "ellipsis",
          whiteSpace: "nowrap",
        }}
      >
        {value}
      </span>
    </div>
  );
}
