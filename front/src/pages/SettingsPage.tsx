import { QUERY_API_BASE } from "../lib/auth";
import { useConnection, useRole, useVersion } from "../lib/hooks";
import { UsersCard } from "../components/UsersCard";
import { SsoCard } from "../components/SsoCard";
import { McpCard } from "../components/McpCard";
import { AccountCard } from "../components/AccountCard";
import { DeadLettersCard } from "../components/DeadLettersCard";
import { StorageCard } from "../components/StorageCard";
import { Card, ProblemBanner, Skeleton } from "../components/ui";
import { cx } from "../lib/cx";
import css from "./SettingsPage.module.css";

export function SettingsPage() {
  const version = useVersion();
  const connection = useConnection();
  const { isSuperAdmin, canEdit } = useRole();

  return (
    <div className={css.box}>
      <div className={css.box2}>
        <h1 className={css.settings}>Settings</h1>
        <p className={css.text}>Instance configuration and, for superadmins, user management.</p>
      </div>

      <AccountCard />
      {isSuperAdmin && <UsersCard />}
      {isSuperAdmin && <SsoCard />}
      {isSuperAdmin && <McpCard />}
      {canEdit && <DeadLettersCard />}

      <StorageCard />

      <Card className={css.box3}>
        <div className={css.connection}>Connection</div>
        {connection.isLoading ? (
          <div className={css.box4}>
            <Skeleton height={24} />
          </div>
        ) : connection.error ? (
          <div className={css.box4}>
            <ProblemBanner error={connection.error} onRetry={() => connection.refetch()} />
          </div>
        ) : (
          <>
            <Row label="Ingest address" value={connection.data!.ingestUrl} mono />
            <Row label="Connection string" value={connection.data!.connectionStringFormat} mono />
          </>
        )}
        <Row label="Query API" value={QUERY_API_BASE} mono />
        <div className={css.text2}>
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
      <Card className={css.box5}>
        <div className={css.connection}>Build</div>
        {version.isLoading ? (
          <div className={css.box4}>
            <Skeleton height={24} />
          </div>
        ) : version.error ? (
          <div className={css.box4}>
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
            <div className={css.text2}>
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
    <div className={css.rowRow}>
      <div className={css.rowLabel}>{label}</div>
      <span
        title={value}
        className={cx(mono ? "mono" : undefined, css.rowValue)}
        style={{ color: valueColor ?? "var(--text)" }}
      >
        {value}
      </span>
    </div>
  );
}
