import { useMcpConnections, useRevokeMcpConnection } from "../lib/hooks";
import type { McpConnection } from "../lib/types";
import { fmtDateTime, relTime } from "../lib/format";
import { Badge, ProblemBanner, Skeleton } from "./ui";
import css from "./McpConnections.module.css";

// Assistants connected over MCP, with a way to cut each off. "all" also lists the personal API
// tokens that were used with MCP; "own" is only what the signed-in user connected.
export function McpConnections({ scope, empty }: { scope: "all" | "own"; empty: string }) {
  const connections = useMcpConnections(scope);
  const revoke = useRevokeMcpConnection(scope);

  if (connections.isLoading) return <Skeleton height={32} />;
  if (connections.error) return <ProblemBanner error={connections.error} onRetry={() => connections.refetch()} />;

  const disconnect = (c: McpConnection) => {
    const what =
      c.kind === "token"
        ? `Revoke the API token "${c.name}"? Everything that uses it stops working, not only MCP.`
        : `Disconnect ${c.name}? It will have to ask for access again.`;
    if (window.confirm(what)) revoke.mutate(c);
  };

  return (
    <>
      {connections.data!.length === 0 && <div className={css.empty}>{empty}</div>}
      {connections.data!.map((c) => (
        <div key={`${c.kind}/${c.id}`} className={css.row}>
          <div className={css.who}>
            <div className={css.name}>
              {c.name} <Badge>{c.readOnly ? "read-only" : "can make changes"}</Badge>{" "}
              {c.kind === "token" && <Badge>API token</Badge>}
            </div>
            <div className={css.meta}>
              {scope === "all" && `${c.email} · `}
              {c.redirectHost && `${c.redirectHost} · `}
              <span title={fmtDateTime(c.createdAt)}>connected {relTime(c.createdAt)}</span> ·{" "}
              <span title={fmtDateTime(c.lastUsedAt)}>
                {c.lastUsedAt ? `last used ${relTime(c.lastUsedAt)}` : "not used yet"}
              </span>
            </div>
          </div>
          <button
            type="button"
            className={`btn ${css.revoke}`}
            onClick={() => disconnect(c)}
            disabled={revoke.isPending}
            aria-label={`${c.kind === "token" ? "Revoke" : "Disconnect"} ${c.name}`}
          >
            {c.kind === "token" ? "Revoke" : "Disconnect"}
          </button>
        </div>
      ))}
      {revoke.error && <ProblemBanner error={revoke.error} />}
    </>
  );
}
