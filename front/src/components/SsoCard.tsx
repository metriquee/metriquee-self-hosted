import { useState } from "react";
import { useSaveSsoSettings, useSsoSettings } from "../lib/hooks";
import type { SsoSettings } from "../lib/types";
import { Card, ProblemBanner, Skeleton } from "./ui";

type Form = Omit<SsoSettings, "redirectUri" | "updatedAt" | "updatedBy">;

// Settings → Single sign-on (superadmins): one OpenID Connect provider.
export function SsoCard() {
  const settings = useSsoSettings(true);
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
        Single sign-on
      </div>
      {settings.error ? (
        <div style={{ padding: "14px 0" }}>
          <ProblemBanner error={settings.error} onRetry={() => settings.refetch()} />
        </div>
      ) : !settings.data ? (
        <div style={{ padding: "14px 0" }}>
          <Skeleton height={120} />
        </div>
      ) : (
        // Keyed by the save time, so a save (here or elsewhere) starts the form from the stored values.
        <SsoForm key={settings.data.updatedAt ?? "new"} current={settings.data} />
      )}
    </Card>
  );
}

function SsoForm({ current }: { current: SsoSettings }) {
  const save = useSaveSsoSettings();
  const [form, setForm] = useState<Form>(() => {
    const { redirectUri: _r, updatedAt: _u, updatedBy: _b, ...rest } = current;
    return rest;
  });
  const [domains, setDomains] = useState(current.allowedDomains.join(", "));
  const [saved, setSaved] = useState(false);

  const set = <K extends keyof Form>(key: K, value: Form[K]) => {
    setSaved(false);
    setForm((f) => ({ ...f, [key]: value }));
  };

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    setSaved(false);
    const allowedDomains = domains
      .split(/[\s,]+/)
      .map((d) => d.trim())
      .filter(Boolean);
    save.mutate({ ...form, allowedDomains }, { onSuccess: () => setSaved(true) });
  };

  return (
    <form onSubmit={submit} style={{ padding: "14px 0", fontSize: "var(--fs-caption)" }}>
      <p style={{ margin: "0 0 12px", color: "var(--text-2)", lineHeight: 1.5 }}>
        Let people sign in with an OpenID Connect provider (Google, Microsoft Entra, Keycloak, Authentik…). Register
        this redirect URI with the provider:{" "}
        <span className="mono" style={{ color: "var(--text)", wordBreak: "break-all" }}>
          {current.redirectUri}
        </span>
      </p>

      <label style={checkStyle}>
        <input type="checkbox" checked={form.enabled} onChange={(e) => set("enabled", e.target.checked)} />
        Turn on single sign-on
      </label>

      <div style={gridStyle}>
        <Field label="Button text">
          <input
            value={form.displayName}
            maxLength={64}
            onChange={(e) => set("displayName", e.target.value)}
            placeholder="Google"
            style={inputStyle}
          />
        </Field>
        <Field label="Issuer URL">
          <input
            value={form.authority}
            onChange={(e) => set("authority", e.target.value)}
            placeholder="https://accounts.google.com"
            style={inputStyle}
          />
        </Field>
        <Field label="Client ID">
          <input value={form.clientId} onChange={(e) => set("clientId", e.target.value)} style={inputStyle} />
        </Field>
        <Field label="Client secret">
          <input
            type="password"
            autoComplete="off"
            value={form.clientSecret ?? ""}
            onChange={(e) => set("clientSecret", e.target.value)}
            placeholder="Stored encrypted"
            style={inputStyle}
          />
        </Field>
      </div>

      <Field label="New people">
        <select
          value={form.newUsers}
          onChange={(e) => set("newUsers", e.target.value as Form["newUsers"])}
          style={inputStyle}
        >
          <option value="invited">Only invited emails (they get the invite's role)</option>
          <option value="viewer">Anyone the provider signs in becomes a viewer</option>
        </select>
      </Field>
      {form.newUsers === "viewer" && (
        <Field label="Allowed email domains">
          <input
            value={domains}
            onChange={(e) => {
              setSaved(false);
              setDomains(e.target.value);
            }}
            placeholder="example.com, example.org"
            style={inputStyle}
          />
          {!domains.trim() && (
            <div style={{ color: "var(--warn-text)", marginTop: 6 }}>
              With no domains, anyone with an account at the provider (e.g. any Google account) can join as a viewer.
            </div>
          )}
        </Field>
      )}

      <label style={checkStyle}>
        <input
          type="checkbox"
          checked={!form.passwordForEveryone}
          onChange={(e) => set("passwordForEveryone", !e.target.checked)}
        />
        Only superadmins may still sign in with a password (the fallback if the provider is down)
      </label>

      {save.error && (
        <div style={{ marginBottom: 10 }}>
          <ProblemBanner error={save.error} />
        </div>
      )}
      <div style={{ display: "flex", alignItems: "center", gap: 10 }}>
        <button
          type="submit"
          className="btn btn-primary"
          style={{ padding: "6px 12px", fontSize: "var(--fs-caption)" }}
          disabled={save.isPending}
        >
          {save.isPending ? "Checking the provider…" : "Save"}
        </button>
        {saved && <span style={{ color: "var(--ok-text)" }}>Saved.</span>}
        {current.updatedBy && (
          <span style={{ color: "var(--text-3)" }}>
            Last changed by {current.updatedBy}
            {current.updatedAt ? ` on ${new Date(current.updatedAt).toLocaleString()}` : ""}
          </span>
        )}
      </div>
    </form>
  );
}

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <label style={{ display: "block", marginBottom: 12 }}>
      <span style={{ display: "block", color: "var(--text-3)", marginBottom: 5 }}>{label}</span>
      {children}
    </label>
  );
}

const gridStyle: React.CSSProperties = { display: "grid", gridTemplateColumns: "1fr 1fr", columnGap: 12 };
const checkStyle: React.CSSProperties = { display: "flex", alignItems: "center", gap: 8, marginBottom: 12 };
const inputStyle: React.CSSProperties = {
  width: "100%",
  padding: "8px 10px",
  fontSize: "var(--fs-caption)",
  boxSizing: "border-box",
};
