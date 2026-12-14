import { useState } from "react";
import {
  useApiTokens,
  useChangePassword,
  useCreateApiToken,
  useRevokeApiToken,
  useRevokeSession,
  useRole,
  useSessions,
  useSignOutEverywhere,
} from "../lib/hooks";
import type { CreatedApiToken } from "../lib/types";
import { ConnectionStringOnce } from "./ConnectionStringOnce";
import { Badge, Card, ProblemBanner, Skeleton } from "./ui";
import css from "./AccountCard.module.css";

// Settings → Account: change password (ends the other sessions), the list of open sessions and
// personal API tokens.
export function AccountCard() {
  return (
    <Card className={css.box}>
      <div className={css.account}>Account</div>
      <PasswordForm />
      <Sessions />
      <ApiTokens />
    </Card>
  );
}

function PasswordForm() {
  const change = useChangePassword();
  const [current, setCurrent] = useState("");
  const [next, setNext] = useState("");
  const [confirm, setConfirm] = useState("");
  const [localError, setLocalError] = useState<string | null>(null);
  const [done, setDone] = useState(false);

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    setLocalError(null);
    setDone(false);
    if (next.length < 8) return setLocalError("The new password must be at least 8 characters.");
    if (next !== confirm) return setLocalError("The new passwords do not match.");
    change.mutate(
      { currentPassword: current, newPassword: next },
      {
        onSuccess: () => {
          setCurrent("");
          setNext("");
          setConfirm("");
          setDone(true);
        },
      },
    );
  };

  return (
    <form onSubmit={submit} className={css.passwordFormBox}>
      <div className={css.passwordFormChangePassword}>Change password</div>
      <div className={css.passwordFormGrid}>
        <input
          type="password"
          autoComplete="current-password"
          value={current}
          onChange={(e) => setCurrent(e.target.value)}
          placeholder="Current password"
          className={css.input}
        />
        <input
          type="password"
          autoComplete="new-password"
          value={next}
          onChange={(e) => setNext(e.target.value)}
          placeholder="New password"
          className={css.input}
        />
        <input
          type="password"
          autoComplete="new-password"
          value={confirm}
          onChange={(e) => setConfirm(e.target.value)}
          placeholder="Repeat new password"
          className={css.input}
        />
        <button
          type="submit"
          className={`btn btn-primary ${css.passwordFormButton}`}

          disabled={!current || !next || change.isPending}
        >
          {change.isPending ? "Saving…" : "Change"}
        </button>
      </div>
      {(localError || change.error) && (
        <div className={css.passwordFormBox2}>
          <ProblemBanner error={localError ? new Error(localError) : change.error} />
        </div>
      )}
      {done && <div className={css.passwordFormText}>Password changed. Your other sessions were signed out.</div>}
    </form>
  );
}

function Sessions() {
  const sessions = useSessions();
  const revoke = useRevokeSession();
  const everywhere = useSignOutEverywhere();

  return (
    <div className={css.sessionsBox}>
      <div className={css.sessionsRow}>
        <div className={css.sessionsSignedInSessions}>Signed-in sessions</div>
        <button
          className={`btn ${css.sessionsSignOutEverywhere}`}

          disabled={everywhere.isPending}
          onClick={() => {
            if (window.confirm("Sign out of every session, this one included?")) everywhere.mutate();
          }}
        >
          Sign out everywhere
        </button>
      </div>
      {sessions.isLoading ? (
        <Skeleton height={40} />
      ) : sessions.error ? (
        <ProblemBanner error={sessions.error} onRetry={() => sessions.refetch()} />
      ) : (
        sessions.data!.map((s) => (
          <div key={s.id} className={css.sessionsRow2}>
            <div className={css.sessionsText}>
              <div className={css.sessionsBox2}>
                {s.userAgent || "Unknown browser"}{" "}
                {s.current && (
                  <Badge color="var(--ok-text)" soft="var(--ok-soft)">
                    this browser
                  </Badge>
                )}
              </div>
              <div className={css.sessionsText2}>
                {s.ip ? `${s.ip} · ` : ""}last active {new Date(s.lastSeenAt).toLocaleString()}
              </div>
            </div>
            {!s.current && (
              <button
                className={`btn ${css.sessionsSignOut}`}

                onClick={() => revoke.mutate(s.id)}
              >
                Sign out
              </button>
            )}
          </div>
        ))
      )}
      {(revoke.error || everywhere.error) && (
        <div className={css.passwordFormBox2}>
          <ProblemBanner error={revoke.error ?? everywhere.error} />
        </div>
      )}
    </div>
  );
}

const EXPIRY: { label: string; days: number | null }[] = [
  { label: "30 days", days: 30 },
  { label: "90 days", days: 90 },
  { label: "1 year", days: 365 },
  { label: "Never", days: null },
];

function ApiTokens() {
  const { role } = useRole();
  const tokens = useApiTokens();
  const create = useCreateApiToken();
  const revoke = useRevokeApiToken();
  const [name, setName] = useState("");
  const [days, setDays] = useState("90");
  const [readOnly, setReadOnly] = useState(true);
  const [created, setCreated] = useState<CreatedApiToken | null>(null);

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    setCreated(null);
    create.mutate(
      { name: name.trim(), expiresInDays: days === "never" ? null : Number(days), readOnly },
      {
        onSuccess: (t) => {
          setCreated(t);
          setName("");
        },
      },
    );
  };

  return (
    <div className={css.apiTokensBox}>
      <div className={css.apiTokensApiTokens}>API tokens</div>
      <div className={css.apiTokensText}>
        For scripts that call the Query API as you: send{" "}
        <span className="mono">Authorization: Bearer &lt;token&gt;</span>. A read-only token can read what a viewer can;
        a full one has your role ({role ?? "…"}).
      </div>
      <form onSubmit={submit} className={css.apiTokensGrid}>
        <input
          value={name}
          onChange={(e) => setName(e.target.value)}
          placeholder="Name, e.g. deploy script"
          aria-label="Token name"
          maxLength={60}
          className={css.input}
        />
        <select value={days} onChange={(e) => setDays(e.target.value)} aria-label="Expires" className={css.input}>
          {EXPIRY.map((o) => (
            <option key={o.label} value={o.days ?? "never"}>
              Expires: {o.label}
            </option>
          ))}
        </select>
        <select
          value={readOnly ? "read" : "full"}
          onChange={(e) => setReadOnly(e.target.value === "read")}
          aria-label="Access"
          className={css.input}
        >
          <option value="read">Read-only</option>
          <option value="full">Full ({role ?? "your role"})</option>
        </select>
        <button
          type="submit"
          className={`btn btn-primary ${css.passwordFormButton}`}

          disabled={!name.trim() || create.isPending}
        >
          {create.isPending ? "Creating…" : "Create"}
        </button>
      </form>

      {created && (
        <div className={css.apiTokensBox2}>
          <ConnectionStringOnce
            value={created.token}
            label={`Token "${created.info.name}"`}
            note="Copy it now. This is the only time the token is shown; it is stored only as a hash."
          />
        </div>
      )}

      {tokens.isLoading ? (
        <div className={css.passwordFormBox2}>
          <Skeleton height={32} />
        </div>
      ) : tokens.error ? (
        <div className={css.passwordFormBox2}>
          <ProblemBanner error={tokens.error} onRetry={() => tokens.refetch()} />
        </div>
      ) : (
        tokens.data!.map((t) => (
          <div key={t.id} className={css.sessionsRow2}>
            <div className={css.sessionsText}>
              <div className={css.sessionsBox2}>
                {t.name}{" "}
                <Badge
                  color={t.readOnly ? "var(--text-2)" : "var(--warn-text)"}
                  soft={t.readOnly ? "var(--surface-2)" : "var(--warn-soft)"}
                >
                  {t.readOnly ? "read-only" : "full"}
                </Badge>
              </div>
              <div className={css.sessionsText2}>
                {t.expiresAt ? `expires ${new Date(t.expiresAt).toLocaleDateString()}` : "never expires"} ·{" "}
                {t.lastUsedAt ? `last used ${new Date(t.lastUsedAt).toLocaleString()}` : "never used"}
              </div>
            </div>
            <button
              className={`btn ${css.sessionsSignOutEverywhere}`}

              disabled={revoke.isPending}
              onClick={() => {
                if (window.confirm(`Revoke "${t.name}"? Scripts using it stop working at once.`)) revoke.mutate(t.id);
              }}
            >
              Revoke
            </button>
          </div>
        ))
      )}
      {(create.error || revoke.error) && (
        <div className={css.passwordFormBox2}>
          <ProblemBanner error={create.error ?? revoke.error} />
        </div>
      )}
    </div>
  );
}
