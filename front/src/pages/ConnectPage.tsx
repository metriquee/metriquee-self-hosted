import { useState } from "react";
import { Link } from "react-router-dom";
import { useMcpInfo, useRole } from "../lib/hooks";
import { assistants, reachableFromInternet } from "../lib/mcpConnect";
import { CopyField } from "../components/CopyField";
import { McpConnections } from "../components/McpConnections";
import { Card, EmptyState, ProblemBanner, Segmented, Skeleton } from "../components/ui";
import css from "./ConnectPage.module.css";

// Connect AI: the address to give an assistant, and what to do with it in each one.
export function ConnectPage() {
  const info = useMcpInfo();
  const { isSuperAdmin } = useRole();

  return (
    <div className={css.page}>
      <h1 className={css.title}>Connect AI</h1>
      <p className={css.subtitle}>
        Ask Claude, ChatGPT or your editor about your errors, logs and requests, straight from this instance.
      </p>
      {info.error ? (
        <ProblemBanner error={info.error} onRetry={() => info.refetch()} />
      ) : !info.data ? (
        <Skeleton height={220} />
      ) : !info.data.enabled ? (
        <Card>
          <EmptyState
            title="AI assistants are turned off on this instance"
            hint={
              isSuperAdmin
                ? "Turn on the MCP server in Settings to connect one."
                : "A superadmin can turn on the MCP server in Settings."
            }
            action={
              isSuperAdmin ? (
                <Link to="/settings" className="btn btn-primary">
                  Open Settings
                </Link>
              ) : undefined
            }
          />
        </Card>
      ) : (
        <Setup url={info.data.url} />
      )}
    </div>
  );
}

function Setup({ url }: { url: string }) {
  const list = assistants(url);
  const [name, setName] = useState(list[0].name);
  const chosen = list.find((a) => a.name === name)!;

  return (
    <>
      <Card className={css.card}>
        <CopyField label="MCP server URL" value={url} />
      </Card>

      <Card className={css.card}>
        <Segmented options={list.map((a) => a.name)} value={name} onChange={setName} />
        {chosen.cloud && !reachableFromInternet(url) && (
          <div className={css.warning}>
            {chosen.name} connects from its provider&apos;s servers, so it needs an https address that is open to the
            internet. This one does not look like that. Cursor and Claude Code run on your computer and work with it.
          </div>
        )}
        <ol className={css.steps}>
          {chosen.steps.map((step) => (
            <li key={step}>{step}</li>
          ))}
        </ol>
        {chosen.snippet && <CopyField label={chosen.snippet.label} value={chosen.snippet.code} />}
        {chosen.tokenSnippet && (
          <details className={css.details}>
            <summary>Use an API token instead of signing in</summary>
            <p className={css.text}>
              Create a token in <Link to="/settings">Settings → Account</Link> (read-only is enough for questions) and
              put it in place of <span className="mono">YOUR_API_TOKEN</span>.
            </p>
            <CopyField label={chosen.tokenSnippet.label} value={chosen.tokenSnippet.code} />
          </details>
        )}
        <p className={css.text}>
          Then ask, for example: <em>What are the most frequent errors in my app today, and what causes them?</em>
        </p>
      </Card>

      <Card className={css.card}>
        <h2 className={css.heading}>Your connections</h2>
        <McpConnections scope="own" empty="You have not connected an assistant yet." />
      </Card>
    </>
  );
}
