import { useMemo, useState } from "react";
import { Navigate, useSearchParams } from "react-router-dom";
import { useAuditLog, useRole, type AuditFilters } from "../lib/hooks";
import { fmtDateTime, fmtNum } from "../lib/format";
import { useDebounced } from "../lib/useDebounced";
import type { AuditEntry } from "../lib/types";
import { Icon, SearchIcon } from "../components/Icon";
import { Card, EmptyState, ProblemBanner, Segmented, Skeleton } from "../components/ui";
import css from "./AuditLogPage.module.css";

const PERIODS: Record<string, number> = { "24h": 1, "7d": 7, "30d": 30, "90d": 90, "1y": 365 };
const GROUPS = ["All", "auth", "user", "app", "settings", "alert", "mcp"];

// Plain words for the stored action names.
const ACTION_LABELS: Record<string, string> = {
  "auth.login": "Signed in",
  "auth.login_failed": "Sign-in failed",
  "auth.logout": "Signed out",
  "auth.registered": "Account created",
  "auth.password_changed": "Password changed",
  "auth.sessions_revoked": "Sessions revoked",
  "auth.invite_accepted": "Invite accepted",
  "auth.password_reset": "Password reset",
  "auth.token_created": "API token created",
  "auth.token_revoked": "API token revoked",
  "user.invited": "User invited",
  "user.invite_cancelled": "Invite cancelled",
  "user.reset_link_created": "Reset link created",
  "user.role_changed": "Role changed",
  "user.deactivated": "User deactivated",
  "user.reactivated": "User reactivated",
  "user.deleted": "User deleted",
  "app.created": "App created",
  "app.deleted": "App deleted",
  "app.key_created": "API key created",
  "app.key_revoked": "API key revoked",
  "app.retention_changed": "App retention changed",
  "settings.retention_defaults_changed": "Default retention changed",
  "settings.sso_changed": "SSO settings changed",
  "alert.channel_secrets_viewed": "Channel secrets viewed",
  "mcp.tool_call": "AI assistant call",
  "mcp.settings_changed": "AI assistant settings changed",
  "mcp.client_connected": "AI assistant connected",
  "mcp.client_revoked": "AI assistant disconnected",
};

function actionLabel(action: string): string {
  return ACTION_LABELS[action] ?? action;
}

function actionColor(action: string): string {
  if (action === "auth.login_failed" || action.endsWith(".deleted") || action.endsWith("_revoked")) return "var(--err)";
  if (action === "alert.channel_secrets_viewed" || action === "user.role_changed") return "var(--warn)";
  return "var(--text)";
}

// Who did what on the platform (superadmins): sign-ins, accounts, apps, keys, retention and
// secret reveals, kept one year.
export function AuditLogPage() {
  const { role, isSuperAdmin } = useRole();
  const [period, setPeriod] = useState("7d");
  // Settings links here with ?action=mcp for what AI assistants did.
  const [params] = useSearchParams();
  const [group, setGroup] = useState(() => GROUPS.find((g) => g === params.get("action")) ?? "All");
  const [actorInput, setActorInput] = useState("");
  const [open, setOpen] = useState<string | null>(null);
  const actor = useDebounced(actorInput.trim());

  const filters: AuditFilters = {
    days: PERIODS[period],
    actor: actor || undefined,
    action: group === "All" ? undefined : group,
  };
  const query = useAuditLog(filters, isSuperAdmin);
  const rows = useMemo(() => query.data?.pages.flatMap((p) => p.items) ?? [], [query.data]);

  if (role && !isSuperAdmin) return <Navigate to="/" replace />;

  const clearFilters = () => {
    setGroup("All");
    setActorInput("");
  };
  const hasFilter = group !== "All" || !!actor;

  return (
    <div className={css.box}>
      <div className={css.box2}>
        <h1 className={css.auditLog}>Audit log</h1>
        <p className={css.text}>
          Sign-ins, accounts, apps, keys, retention and secret reveals, newest first, kept one year ·{" "}
          {fmtNum(rows.length)} loaded
          {query.hasNextPage ? "+" : ""}
        </p>
      </div>

      <div className={css.row}>
        <Segmented options={Object.keys(PERIODS)} value={period} onChange={setPeriod} />
        <Segmented options={GROUPS} value={group} onChange={setGroup} />
        <div className={css.box3}>
          <SearchIcon style={{ position: "absolute", left: 10, top: "50%", transform: "translateY(-50%)" }} />
          <input
            value={actorInput}
            onChange={(e) => setActorInput(e.target.value)}
            placeholder="Who (exact email)"
            aria-label="Actor email"
            className={css.input}
          />
        </div>
        {hasFilter && (
          <button onClick={clearFilters} className={`btn-ghost ${css.clear}`}>
            Clear
          </button>
        )}
      </div>

      <Card className={css.table}>
        <div className={`mono ${css.grid} ${css.cols}`}>
          <span>Time</span>
          <span>Who</span>
          <span>Action</span>
          <span>Target</span>
          <span />
        </div>

        {query.isLoading ? (
          Array.from({ length: 10 }).map((_, i) => (
            <div key={i} className={css.box5}>
              <Skeleton height={16} />
            </div>
          ))
        ) : query.error ? (
          <div className={css.box6}>
            <ProblemBanner error={query.error} onRetry={() => query.refetch()} />
          </div>
        ) : rows.length === 0 ? (
          <EmptyState
            title={hasFilter ? "No entries match your filters" : "Nothing recorded in this period"}
            action={
              hasFilter ? (
                <button onClick={clearFilters} className={`btn-ghost ${css.clear}`}>
                  Clear filters
                </button>
              ) : undefined
            }
          />
        ) : (
          rows.map((r) => (
            <AuditRow
              key={r.id}
              r={r}
              open={open === r.id}
              onToggle={() => setOpen((o) => (o === r.id ? null : r.id))}
            />
          ))
        )}

        {query.hasNextPage && (
          <div className={css.box7}>
            <button
              onClick={() => query.fetchNextPage()}
              disabled={query.isFetchingNextPage}
              className={`btn ${css.clear}`}
            >
              {query.isFetchingNextPage ? "Loading…" : "Load more"}
            </button>
          </div>
        )}
      </Card>
    </div>
  );
}

const cell = {
  fontSize: "var(--fs-caption)",
  whiteSpace: "nowrap",
  overflow: "hidden",
  textOverflow: "ellipsis",
  paddingRight: 10,
} as const;

function AuditRow({ r, open, onToggle }: { r: AuditEntry; open: boolean; onToggle: () => void }) {
  const details = Object.entries(r.details ?? {});
  const summary = details.map(([k, v]) => `${k}: ${v ?? "—"}`).join(" · ");
  return (
    <div className={css.auditRowBox}>
      <button
        onClick={onToggle}
        aria-expanded={open}
        className={`row-hover ${css.auditRowButton} ${css.cols}`}
        style={{ background: open ? "var(--surface-2)" : "none" }}
      >
        <span className={`mono ${css.auditRowAt}`}>{fmtDateTime(r.at)}</span>
        <span className={`mono ${css.auditRowText}`} title={r.actor ?? undefined} style={{ ...cell }}>
          {r.actor ?? "—"}
        </span>
        <span title={r.action} className={css.auditRowAction} style={{ ...cell, color: actionColor(r.action) }}>
          {actionLabel(r.action)}
        </span>
        <span style={cell}>
          <span className="mono">{r.target ?? ""}</span>
          {summary && <span className={css.auditRowText2}> · {summary}</span>}
        </span>
        <Icon name={open ? "chevronDown" : "chevronRight"} size={14} stroke="var(--text-3)" strokeWidth={2} />
      </button>

      {open && (
        <div className={css.auditRowText3}>
          <dl className={css.auditRowGrid}>
            <Meta k="Action" v={r.action} />
            {r.actor && <Meta k="Who" v={r.actor} />}
            {r.target && <Meta k="Target" v={r.target} />}
            {details.map(([k, v]) => (
              <Meta key={k} k={k} v={v ?? "—"} />
            ))}
            {r.ip && <Meta k="IP" v={r.ip} />}
            {r.userAgent && <Meta k="Browser" v={r.userAgent} />}
          </dl>
        </div>
      )}
    </div>
  );
}

function Meta({ k, v }: { k: string; v: string }) {
  return (
    <>
      <dt className={`mono ${css.auditRowText2}`}>{k}</dt>
      <dd className={`mono ${css.metaV}`}>{v}</dd>
    </>
  );
}
