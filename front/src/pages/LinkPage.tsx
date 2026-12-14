import { useState } from "react";
import { useAcceptInvite, useInviteInfo } from "../lib/hooks";
import { Icon } from "../components/Icon";
import { ProblemBanner, Skeleton } from "../components/ui";
import { focusOnMount } from "../lib/focus";
import css from "./LinkPage.module.css";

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
    <div className={css.row}>
      <form onSubmit={submit} className={`card ${css.box}`}>
        <div className={css.text}>{info.data?.kind === "password-reset" ? "Set a new password" : "Join Metriquee"}</div>

        {info.isLoading ? (
          <Skeleton height={60} />
        ) : info.error ? (
          <>
            <div className={css.text2}>
              This link is invalid, was already used, or has expired. Ask a superadmin for a new one.
            </div>
            <button type="button" className="btn" onClick={leave}>
              Go to sign in
            </button>
          </>
        ) : (
          <>
            <div className={css.text3}>
              {info.data!.kind === "password-reset" ? "For " : "You are invited as "}
              {info.data!.kind !== "password-reset" && <b>{info.data!.role}</b>}
              {info.data!.kind !== "password-reset" && " with "}
              <span className="mono">{info.data!.email}</span>. This link works once, until{" "}
              {new Date(info.data!.expiresAt).toLocaleString()}.
            </div>

            <label htmlFor="link-password" className={css.label}>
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
              className={css.input}
            />
            <label htmlFor="link-confirm-password" className={css.label}>
              Confirm password
            </label>
            <input
              id="link-confirm-password"
              type="password"
              autoComplete="new-password"
              value={confirm}
              onChange={(e) => setConfirm(e.target.value)}
              placeholder="Re-enter password"
              className={css.input2}
            />

            {(localError || accept.error) && (
              <div className={css.box2}>
                <ProblemBanner error={localError ? new Error(localError) : accept.error} />
              </div>
            )}

            <button type="submit" className={`btn btn-primary ${css.button}`} disabled={!password || accept.isPending}>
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
