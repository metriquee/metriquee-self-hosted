import { useState } from "react";
import { useAcceptInvite, useInviteInfo } from "../lib/hooks";
import { Icon } from "../components/Icon";
import { ProblemBanner, Skeleton } from "../components/ui";
import { focusOnMount } from "../lib/focus";

// Opened from a one-time link (/invite/<token>): shows who the link is for, then asks for a password.
// Accepting creates the account with the invited role and signs it in.
export function LinkPage({ token }: { token: string }) {
  const info = useInviteInfo(token);
  const accept = useAcceptInvite(token);
  const [password, setPassword] = useState("");
  const [confirm, setConfirm] = useState("");
  const [localError, setLocalError] = useState<string | null>(null);

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    setLocalError(null);
    if (password.length < 8) return setLocalError("Password must be at least 8 characters.");
    if (password !== confirm) return setLocalError("Passwords do not match.");
    accept.mutate(password);
  };

  const leave = () => {
    window.history.replaceState(null, "", "/");
    window.location.reload();
  };

  return (
    <div
      style={{
        height: "100vh",
        display: "flex",
        alignItems: "center",
        justifyContent: "center",
        background: "var(--bg)",
      }}
    >
      <form onSubmit={submit} className="card" style={{ width: 400, maxWidth: "92vw", padding: 28 }}>
        <div style={{ fontWeight: "var(--fw-bold)", fontSize: "var(--fs-body)", marginBottom: 6 }}>
          {info.data?.kind === "password-reset" ? "Set a new password" : "Join Metriquee"}
        </div>

        {info.isLoading ? (
          <Skeleton height={60} />
        ) : info.error ? (
          <>
            <div style={{ fontSize: "var(--fs-sm)", color: "var(--text-2)", lineHeight: 1.5, marginBottom: 16 }}>
              This link is invalid, was already used, or has expired. Ask a superadmin for a new one.
            </div>
            <button type="button" className="btn" onClick={leave}>
              Go to sign in
            </button>
          </>
        ) : (
          <>
            <div style={{ fontSize: "var(--fs-caption)", color: "var(--text-2)", lineHeight: 1.5, marginBottom: 18 }}>
              {info.data!.kind === "password-reset" ? "For " : "You are invited as "}
              {info.data!.kind !== "password-reset" && <b>{info.data!.role}</b>}
              {info.data!.kind !== "password-reset" && " with "}
              <span className="mono">{info.data!.email}</span>. This link works once, until{" "}
              {new Date(info.data!.expiresAt).toLocaleString()}.
            </div>

            <label htmlFor="link-password" style={labelStyle}>
              Password
            </label>
            <input
              id="link-password"
              ref={focusOnMount}
              type="password"
              autoComplete="new-password"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              placeholder="At least 8 characters"
              style={{ width: "100%", padding: "11px 12px", fontSize: "var(--fs-sm)", marginBottom: 14 }}
            />
            <label htmlFor="link-confirm-password" style={labelStyle}>
              Confirm password
            </label>
            <input
              id="link-confirm-password"
              type="password"
              autoComplete="new-password"
              value={confirm}
              onChange={(e) => setConfirm(e.target.value)}
              placeholder="Re-enter password"
              style={{ width: "100%", padding: "11px 12px", fontSize: "var(--fs-sm)", marginBottom: 16 }}
            />

            {(localError || accept.error) && (
              <div style={{ marginBottom: 14 }}>
                <ProblemBanner error={localError ? new Error(localError) : accept.error} />
              </div>
            )}

            <button
              type="submit"
              className="btn btn-primary"
              disabled={!password || accept.isPending}
              style={{
                width: "100%",
                display: "flex",
                alignItems: "center",
                justifyContent: "center",
                gap: 8,
                padding: "10px 0",
              }}
            >
              <Icon name="arrowRight" size={15} stroke="#fff" strokeWidth={2.2} />
              {accept.isPending ? "Saving…" : info.data!.kind === "password-reset" ? "Set password" : "Create account"}
            </button>
          </>
        )}
      </form>
    </div>
  );
}

// The token of a one-time link in the current URL, or null.
export function linkTokenFromLocation(): string | null {
  const match = /^\/(invite|reset)\/([A-Za-z0-9]+)\/?$/.exec(window.location.pathname);
  return match ? match[2] : null;
}

const labelStyle: React.CSSProperties = {
  display: "block",
  fontSize: "var(--fs-caption)",
  fontWeight: "var(--fw-bold)",
  letterSpacing: ".04em",
  textTransform: "uppercase",
  color: "var(--text-3)",
  marginBottom: 7,
};
