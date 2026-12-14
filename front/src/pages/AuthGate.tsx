import { useState } from "react";
import { useAuthStatus, useLogin, useRegister, useSsoStatus } from "../lib/hooks";
import { QUERY_API_BASE } from "../lib/auth";
import { Icon } from "../components/Icon";
import { ProblemBanner } from "../components/ui";
import { LIMITS } from "../lib/limits";
import { focusOnMount } from "../lib/focus";
import css from "./AuthGate.module.css";

type Mode = "login" | "register";

export function AuthGate() {
  const [chosenMode, setMode] = useState<Mode>("login");
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [confirm, setConfirm] = useState("");
  const [localError, setLocalError] = useState<string | null>(null);

  const login = useLogin();
  const register = useRegister();
  const status = useAuthStatus();
  const sso = useSsoStatus();
  // A failed SSO sign-in comes back as ?sso_error=…; show it once and tidy the address bar.
  const [ssoError] = useState(() => {
    const params = new URLSearchParams(window.location.search);
    const message = params.get("sso_error");
    if (message) {
      params.delete("sso_error");
      const rest = params.toString();
      window.history.replaceState(null, "", window.location.pathname + (rest ? `?${rest}` : ""));
    }
    return message;
  });
  const registrationOpen = status.data?.registrationOpen ?? false;
  const setupRequired = status.data?.setupRequired ?? false;

  // First run: only "Create account". Once registration is closed, only sign-in is offered.
  const mode: Mode = setupRequired ? "register" : registrationOpen ? chosenMode : "login";

  const active = mode === "login" ? login : register;
  const isRegister = mode === "register";

  const switchMode = (next: Mode) => {
    setMode(next);
    setLocalError(null);
    login.reset();
    register.reset();
  };

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    setLocalError(null);
    if (!email.trim() || !password) return;
    if (isRegister) {
      if (password.length < 8) {
        setLocalError("Password must be at least 8 characters.");
        return;
      }
      if (password !== confirm) {
        setLocalError("Passwords do not match.");
        return;
      }
      register.mutate({ email: email.trim(), password });
    } else {
      login.mutate({ email: email.trim(), password });
    }
  };

  return (
    <div className={css.row}>
      <form onSubmit={submit} className={`card ${css.box}`}>
        <div className={css.row2}>
          <div className={css.row3}>
            <svg
              width="18"
              height="18"
              viewBox="0 0 24 24"
              fill="none"
              stroke="#fff"
              strokeWidth={2.2}
              strokeLinecap="round"
              strokeLinejoin="round"
            >
              <path d="M3 13h3l2 5 4-13 2 8h2" />
              <circle cx="20" cy="13" r="1.4" fill="#fff" stroke="none" />
            </svg>
          </div>
          <div className={css.box2}>
            <div className={css.metriquee}>Metriquee</div>
            <div className={css.selfHosted}>Self-hosted</div>
          </div>
        </div>

        {/* mode tabs — pill-tab group; hidden once registration is closed */}
        {registrationOpen && (
          <div className={css.row4}>
            {(["login", "register"] as Mode[]).map((m) => {
              const on = mode === m;
              return (
                <button
                  type="button"
                  key={m}
                  onClick={() => switchMode(m)}
                  className={css.button}
                  style={{
                    background: on ? "var(--mq-ink-deep)" : "transparent",
                    color: on ? "var(--mq-canvas)" : "var(--text-3)",
                  }}
                >
                  {m === "login" ? "Sign in" : "Create account"}
                </button>
              );
            })}
          </div>
        )}

        {ssoError && (
          <div className={css.box3}>
            <ProblemBanner error={new Error(ssoError)} />
          </div>
        )}

        {!isRegister && sso.data?.enabled && (
          <>
            <a href={`${QUERY_API_BASE}/api/auth/sso/start`} className={`btn ${css.link}`}>
              Sign in with {sso.data.displayName}
            </a>
            <div className={css.text}>or with email and password</div>
          </>
        )}

        <label htmlFor="auth-email" className={css.label}>
          Email
        </label>
        <input
          id="auth-email"
          ref={focusOnMount}
          type="email"
          value={email}
          maxLength={LIMITS.email}
          onChange={(e) => setEmail(e.target.value)}
          placeholder="you@example.com"
          className={css.input}
        />

        <label htmlFor="auth-password" className={css.label}>
          Password
        </label>
        <input
          id="auth-password"
          type="password"
          value={password}
          maxLength={LIMITS.password}
          onChange={(e) => setPassword(e.target.value)}
          placeholder={isRegister ? "At least 8 characters" : "Your password"}
          className={css.input2}
          style={{ marginBottom: isRegister ? 14 : 16 }}
        />

        {isRegister && (
          <>
            <label htmlFor="auth-confirm-password" className={css.label}>
              Confirm password
            </label>
            <input
              id="auth-confirm-password"
              type="password"
              value={confirm}
              onChange={(e) => setConfirm(e.target.value)}
              placeholder="Re-enter password"
              className={css.input3}
            />
          </>
        )}

        {(localError || active.error) && (
          <div className={css.box3}>
            {localError ? <ProblemBanner error={new Error(localError)} /> : <ProblemBanner error={active.error} />}
          </div>
        )}

        <button
          type="submit"
          className={`btn btn-primary ${css.button2}`}
          disabled={!email.trim() || !password || active.isPending}
        >
          <Icon name="arrowRight" size={15} stroke="#fff" strokeWidth={2.2} />
          {active.isPending ? (isRegister ? "Creating…" : "Signing in…") : isRegister ? "Create account" : "Sign in"}
        </button>

        <div className={css.text2}>
          {isRegister
            ? setupRequired
              ? "First-time setup: this account becomes the superadmin. Registration closes after it."
              : "Anyone with access to this instance can create an operator account."
            : "Your session ends after 24 hours without activity, and after 7 days at most."}
        </div>
      </form>
    </div>
  );
}
