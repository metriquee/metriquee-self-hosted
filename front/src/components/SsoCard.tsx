import { useState } from "react";
import { useSaveSsoSettings, useSsoSettings } from "../lib/hooks";
import type { SsoSettings } from "../lib/types";
import { Card, ProblemBanner, Skeleton } from "./ui";
import css from "./SsoCard.module.css";

type Form = Omit<SsoSettings, "redirectUri" | "updatedAt" | "updatedBy">;

// Settings → Single sign-on (superadmins): one OpenID Connect provider.
export function SsoCard() {
  const settings = useSsoSettings(true);
  return (
    <Card className={css.box}>
      <div className={css.singleSignOn}>Single sign-on</div>
      {settings.error ? (
        <div className={css.box2}>
          <ProblemBanner error={settings.error} onRetry={() => settings.refetch()} />
        </div>
      ) : !settings.data ? (
        <div className={css.box2}>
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
    <form onSubmit={submit} className={css.ssoFormText}>
      <p className={css.ssoFormText2}>
        Let people sign in with an OpenID Connect provider (Google, Microsoft Entra, Keycloak, Authentik…). Register
        this redirect URI with the provider:{" "}
        <span className={`mono ${css.ssoFormRedirectUri}`}>{current.redirectUri}</span>
      </p>

      <label className={css.check}>
        <input type="checkbox" checked={form.enabled} onChange={(e) => set("enabled", e.target.checked)} />
        Turn on single sign-on
      </label>

      <div className={css.grid}>
        <Field label="Button text">
          <input
            value={form.displayName}
            maxLength={64}
            onChange={(e) => set("displayName", e.target.value)}
            placeholder="Google"
            className={css.input}
          />
        </Field>
        <Field label="Issuer URL">
          <input
            value={form.authority}
            onChange={(e) => set("authority", e.target.value)}
            placeholder="https://accounts.google.com"
            className={css.input}
          />
        </Field>
        <Field label="Client ID">
          <input value={form.clientId} onChange={(e) => set("clientId", e.target.value)} className={css.input} />
        </Field>
        <Field label="Client secret">
          <input
            type="password"
            autoComplete="off"
            value={form.clientSecret ?? ""}
            onChange={(e) => set("clientSecret", e.target.value)}
            placeholder="Stored encrypted"
            className={css.input}
          />
        </Field>
      </div>

      <Field label="New people">
        <select
          value={form.newUsers}
          onChange={(e) => set("newUsers", e.target.value as Form["newUsers"])}
          className={css.input}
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
            className={css.input}
          />
          {!domains.trim() && (
            <div className={css.ssoFormText3}>
              With no domains, anyone with an account at the provider (e.g. any Google account) can join as a viewer.
            </div>
          )}
        </Field>
      )}

      <label className={css.check}>
        <input
          type="checkbox"
          checked={!form.passwordForEveryone}
          onChange={(e) => set("passwordForEveryone", !e.target.checked)}
        />
        Only superadmins may still sign in with a password (the fallback if the provider is down)
      </label>

      {save.error && (
        <div className={css.ssoFormBox}>
          <ProblemBanner error={save.error} />
        </div>
      )}
      <div className={css.ssoFormRow}>
        <button
          type="submit"
          className={`btn btn-primary ${css.ssoFormButton}`}

          disabled={save.isPending}
        >
          {save.isPending ? "Checking the provider…" : "Save"}
        </button>
        {saved && <span className={css.ssoFormSaved}>Saved.</span>}
        {current.updatedBy && (
          <span className={css.ssoFormText4}>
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
    <label className={css.fieldLabel}>
      <span className={css.fieldLabel2}>{label}</span>
      {children}
    </label>
  );
}
