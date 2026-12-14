import { useState } from "react";
import { useAuthStatus, useLogin, useRegister, useSsoStatus } from "../lib/hooks";
import { QUERY_API_BASE } from "../lib/auth";
import { Icon } from "../components/Icon";
import { ProblemBanner } from "../components/ui";
import { LIMITS } from "../lib/limits";
import { focusOnMount } from "../lib/focus";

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
        <div style={{ display: "flex", alignItems: "center", gap: 11, marginBottom: 20 }}>
          <div
            style={{
              width: 34,
              height: 34,
              borderRadius: "var(--r-lg)",
              background: "var(--accent)",
              display: "flex",
              alignItems: "center",
              justifyContent: "center",
            }}
          >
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
          <div style={{ lineHeight: 1.1 }}>
            <div style={{ fontWeight: "var(--fw-bold)", fontSize: "var(--fs-body)" }}>Metriquee</div>
            <div
              style={{
                fontSize: "var(--fs-caption)",
                color: "var(--text-3)",
                letterSpacing: ".06em",
                textTransform: "uppercase",
              }}
            >
              Self-hosted
            </div>
          </div>
        </div>

        {/* mode tabs — pill-tab group; hidden once registration is closed */}
        {registrationOpen && (
          <div
            style={{
              display: "flex",
              gap: 2,
              background: "var(--surface-2)",
              border: "1px solid var(--border)",
              borderRadius: "var(--r-full)",
              padding: 3,
              marginBottom: 18,
            }}
          >
            {(["login", "register"] as Mode[]).map((m) => {
              const on = mode === m;
              return (
                <button
                  type="button"
                  key={m}
                  onClick={() => switchMode(m)}
                  style={{
                    flex: 1,
                    padding: "9px 0",
                    border: "none",
                    borderRadius: "var(--r-full)",
                    cursor: "pointer",
                    font: "inherit",
                    fontSize: "var(--fs-caption)",
                    fontWeight: "var(--fw-bold)",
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
          <div style={{ marginBottom: 14 }}>
            <ProblemBanner error={new Error(ssoError)} />
          </div>
        )}

        {!isRegister && sso.data?.enabled && (
          <>
            <a
              href={`${QUERY_API_BASE}/api/auth/sso/start`}
              className="btn"
              style={{
                width: "100%",
                display: "flex",
                alignItems: "center",
                justifyContent: "center",
                gap: 8,
                padding: "10px 0",
                marginBottom: 14,
                textDecoration: "none",
                boxSizing: "border-box",
              }}
            >
              Sign in with {sso.data.displayName}
            </a>
            <div
              style={{
                textAlign: "center",
                fontSize: "var(--fs-caption)",
                color: "var(--text-3)",
                marginBottom: 14,
              }}
            >
              or with email and password
            </div>
          </>
        )}

        <label htmlFor="auth-email" style={labelStyle}>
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
          style={{ width: "100%", padding: "11px 12px", fontSize: "var(--fs-sm)", marginBottom: 14 }}
        />

        <label htmlFor="auth-password" style={labelStyle}>
          Password
        </label>
        <input
          id="auth-password"
          type="password"
          value={password}
          maxLength={LIMITS.password}
          onChange={(e) => setPassword(e.target.value)}
          placeholder={isRegister ? "At least 8 characters" : "Your password"}
          style={{ width: "100%", padding: "11px 12px", fontSize: "var(--fs-sm)", marginBottom: isRegister ? 14 : 16 }}
        />

        {isRegister && (
          <>
            <label htmlFor="auth-confirm-password" style={labelStyle}>
              Confirm password
            </label>
            <input
              id="auth-confirm-password"
              type="password"
              value={confirm}
              onChange={(e) => setConfirm(e.target.value)}
              placeholder="Re-enter password"
              style={{ width: "100%", padding: "11px 12px", fontSize: "var(--fs-sm)", marginBottom: 16 }}
            />
          </>
        )}

        {(localError || active.error) && (
          <div style={{ marginBottom: 14 }}>
            {localError ? <ProblemBanner error={new Error(localError)} /> : <ProblemBanner error={active.error} />}
          </div>
        )}

        <button
          type="submit"
          className="btn btn-primary"
          disabled={!email.trim() || !password || active.isPending}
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
          {active.isPending ? (isRegister ? "Creating…" : "Signing in…") : isRegister ? "Create account" : "Sign in"}
        </button>

        <div style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)", marginTop: 14, lineHeight: 1.5 }}>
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

const labelStyle: React.CSSProperties = {
  display: "block",
  fontSize: "var(--fs-caption)",
  fontWeight: "var(--fw-bold)",
  letterSpacing: ".04em",
  textTransform: "uppercase",
  color: "var(--text-3)",
  marginBottom: 7,
};
