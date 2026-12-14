import { useState } from "react";
import { useChangePassword, useRevokeSession, useSessions, useSignOutEverywhere } from "../lib/hooks";
import { Badge, Card, ProblemBanner, Skeleton } from "./ui";

// Settings → Account: change password (ends the other sessions) and the list of open sessions.
export function AccountCard() {
  return (
    <Card style={{ padding: "6px 18px", marginBottom: 14 }}>
      <div
        style={{
          padding: "14px 0",
          fontSize: "var(--fs-sm)",
          fontWeight: "var(--fw-bold)",
          borderBottom: "1px solid var(--border)",
        }}
      >
        Account
      </div>
      <PasswordForm />
      <Sessions />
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
    <form onSubmit={submit} style={{ padding: "14px 0", borderBottom: "1px solid var(--border)" }}>
      <div style={{ fontSize: "var(--fs-sm)", fontWeight: "var(--fw-medium)", marginBottom: 10 }}>Change password</div>
      <div style={{ display: "grid", gridTemplateColumns: "1fr 1fr 1fr auto", gap: 8 }}>
        <input
          type="password"
          autoComplete="current-password"
          value={current}
          onChange={(e) => setCurrent(e.target.value)}
          placeholder="Current password"
          style={inputStyle}
        />
        <input
          type="password"
          autoComplete="new-password"
          value={next}
          onChange={(e) => setNext(e.target.value)}
          placeholder="New password"
          style={inputStyle}
        />
        <input
          type="password"
          autoComplete="new-password"
          value={confirm}
          onChange={(e) => setConfirm(e.target.value)}
          placeholder="Repeat new password"
          style={inputStyle}
        />
        <button
          type="submit"
          className="btn btn-primary"
          style={{ padding: "6px 12px", fontSize: "var(--fs-caption)" }}
          disabled={!current || !next || change.isPending}
        >
          {change.isPending ? "Saving…" : "Change"}
        </button>
      </div>
      {(localError || change.error) && (
        <div style={{ paddingTop: 10 }}>
          <ProblemBanner error={localError ? new Error(localError) : change.error} />
        </div>
      )}
      {done && (
        <div style={{ paddingTop: 10, fontSize: "var(--fs-caption)", color: "var(--ok)" }}>
          Password changed. Your other sessions were signed out.
        </div>
      )}
    </form>
  );
}

function Sessions() {
  const sessions = useSessions();
  const revoke = useRevokeSession();
  const everywhere = useSignOutEverywhere();

  return (
    <div style={{ padding: "14px 0" }}>
      <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", marginBottom: 6 }}>
        <div style={{ fontSize: "var(--fs-sm)", fontWeight: "var(--fw-medium)" }}>Signed-in sessions</div>
        <button
          className="btn"
          style={{ padding: "6px 10px", fontSize: "var(--fs-caption)", color: "var(--err)" }}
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
          <div
            key={s.id}
            style={{
              display: "flex",
              alignItems: "center",
              gap: 10,
              padding: "9px 0",
              borderBottom: "1px solid var(--border)",
            }}
          >
            <div style={{ flex: 1, minWidth: 0, fontSize: "var(--fs-caption)" }}>
              <div style={{ overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" }}>
                {s.userAgent || "Unknown browser"}{" "}
                {s.current && (
                  <Badge color="var(--ok)" soft="var(--ok-soft)">
                    this browser
                  </Badge>
                )}
              </div>
              <div style={{ color: "var(--text-3)" }}>
                {s.ip ? `${s.ip} · ` : ""}last active {new Date(s.lastSeenAt).toLocaleString()}
              </div>
            </div>
            {!s.current && (
              <button
                className="btn"
                style={{ padding: "6px 10px", fontSize: "var(--fs-caption)" }}
                onClick={() => revoke.mutate(s.id)}
              >
                Sign out
              </button>
            )}
          </div>
        ))
      )}
      {(revoke.error || everywhere.error) && (
        <div style={{ paddingTop: 10 }}>
          <ProblemBanner error={revoke.error ?? everywhere.error} />
        </div>
      )}
    </div>
  );
}

const inputStyle: React.CSSProperties = { padding: "8px 10px", fontSize: "var(--fs-caption)", minWidth: 0 };
