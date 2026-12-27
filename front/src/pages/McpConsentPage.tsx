import { useEffect, useState } from "react";
import { useSearchParams } from "react-router-dom";
import { useDecideMcpConsent, useMcpConsent, useMe } from "../lib/hooks";
import { forgetConsent } from "../lib/mcpConnect";
import { Card, ProblemBanner, Spinner } from "../components/ui";
import css from "./McpConsentPage.module.css";

// An assistant asks to connect (OAuth): say who asks, and let the person decide how much it gets.
export function McpConsentPage() {
  const [params] = useSearchParams();
  const request = Object.fromEntries(params);
  const me = useMe();
  const consent = useMcpConsent(request);
  const decide = useDecideMcpConsent();
  const [readOnly, setReadOnly] = useState(true);

  useEffect(() => forgetConsent(), []);

  // The request cannot be granted; the server says where the assistant is told so.
  const invalid = consent.data?.redirectUrl;
  useEffect(() => {
    if (invalid) window.location.replace(invalid);
  }, [invalid]);

  const answer = (approve: boolean) =>
    decide.mutate(
      { request, approve, readOnly },
      { onSuccess: ({ redirectUrl }) => window.location.assign(redirectUrl) },
    );

  const view = consent.data;
  return (
    <main className={css.page}>
      <Card className={css.card}>
        {consent.error ? (
          <>
            <h1 className={css.title}>This connection request cannot be used</h1>
            <ProblemBanner error={consent.error} />
            <p className={css.text}>Start again from the assistant.</p>
          </>
        ) : !view || invalid ? (
          <Spinner size={22} />
        ) : decide.isSuccess ? (
          <>
            <h1 className={css.title}>Returning to {view.clientName}…</h1>
            <p className={css.text}>You can close this page if nothing else happens.</p>
          </>
        ) : (
          <>
            <h1 className={css.title}>{view.clientName} wants to connect to Metriquee</h1>
            <dl className={css.facts}>
              <dt>Your account</dt>
              <dd>{me.data?.email}</dd>
              <dt>Identified by</dt>
              <dd>{view.clientHost ?? "Only its own word: the name is not verified"}</dd>
              <dt>Returns to</dt>
              <dd>{view.redirectHost}</dd>
            </dl>

            <fieldset className={css.choices}>
              <legend className={css.legend}>What it may do as you</legend>
              <label className={css.choice}>
                <input type="radio" name="access" checked={readOnly} onChange={() => setReadOnly(true)} />
                <span>
                  Read only
                  <span className={css.hint}>Errors, logs, requests, metrics and uptime of your apps.</span>
                </span>
              </label>
              <label className={css.choice}>
                <input
                  type="radio"
                  name="access"
                  checked={!readOnly}
                  disabled={!view.canWrite}
                  onChange={() => setReadOnly(false)}
                />
                <span>
                  Read and make changes
                  <span className={css.hint}>
                    {view.canWrite
                      ? "Also update issues, comment on them and change log levels."
                      : "Needs the admin role, and tools that make changes turned on for this instance."}
                  </span>
                </span>
              </label>
            </fieldset>

            <p className={css.text}>
              What it reads is sent to the assistant&apos;s provider. Connect only if you started this yourself. You can
              disconnect it any time on the Connect AI page.
            </p>
            {decide.error && <ProblemBanner error={decide.error} />}
            <div className={css.actions}>
              <button type="button" className="btn" onClick={() => answer(false)} disabled={decide.isPending}>
                Cancel
              </button>
              <button
                type="button"
                className="btn btn-primary"
                onClick={() => answer(true)}
                disabled={decide.isPending}
              >
                {decide.isPending ? "Connecting…" : "Allow"}
              </button>
            </div>
          </>
        )}
      </Card>
    </main>
  );
}
