import { useState } from "react";
import {
  useCancelInvite,
  useCreateInvite,
  useCreateResetLink,
  useDeleteUser,
  useMe,
  useUpdateUser,
  useUsers,
} from "../lib/hooks";
import type { CreatedLink, OperatorRole } from "../lib/types";
import { Badge, Card, ProblemBanner, Skeleton } from "./ui";
import { Icon } from "./Icon";
import { LIMITS } from "../lib/limits";

const ROLES: OperatorRole[] = ["viewer", "admin", "superadmin"];

// Settings → Users (superadmin only): invite with a one-time link, change roles, deactivate, delete.
export function UsersCard() {
  const me = useMe().data;
  const users = useUsers(true);
  const update = useUpdateUser();
  const remove = useDeleteUser();
  const cancel = useCancelInvite();
  const resetLink = useCreateResetLink();
  const mutationError = update.error ?? remove.error ?? cancel.error ?? resetLink.error;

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
        Users
      </div>

      {users.isLoading ? (
        <div style={{ padding: "14px 0" }}>
          <Skeleton height={64} />
        </div>
      ) : users.error ? (
        <div style={{ padding: "14px 0" }}>
          <ProblemBanner error={users.error} onRetry={() => users.refetch()} />
        </div>
      ) : (
        <>
          {mutationError && (
            <div style={{ paddingTop: 12 }}>
              <ProblemBanner error={mutationError} />
            </div>
          )}
          {resetLink.data && (
            <div style={{ paddingBottom: 12 }}>
              <OneTimeLink link={resetLink.data} />
            </div>
          )}

          {users.data!.users.map((u) => {
            const self = u.email === me?.email;
            return (
              <div key={u.email} style={rowStyle}>
                <div style={{ flex: 1, minWidth: 0 }}>
                  <div
                    className="mono"
                    style={{ fontSize: "var(--fs-caption)", overflow: "hidden", textOverflow: "ellipsis" }}
                  >
                    {u.email} {self && <span style={{ color: "var(--text-3)" }}>(you)</span>}
                  </div>
                  {u.disabled && (
                    <Badge color="var(--warn-text)" soft="var(--warn-soft)">
                      deactivated
                    </Badge>
                  )}
                </div>
                <select
                  value={u.role}
                  onChange={(e) => update.mutate({ email: u.email, role: e.target.value as OperatorRole })}
                  style={{ padding: "6px 8px", fontSize: "var(--fs-caption)" }}
                >
                  {ROLES.map((r) => (
                    <option key={r} value={r}>
                      {r}
                    </option>
                  ))}
                </select>
                <button
                  className="btn"
                  style={smallBtn}
                  title="A 1-hour link that sets a new password"
                  onClick={() => resetLink.mutate(u.email)}
                >
                  Reset link
                </button>
                <button
                  className="btn"
                  style={smallBtn}
                  onClick={() => update.mutate({ email: u.email, disabled: !u.disabled })}
                >
                  {u.disabled ? "Activate" : "Deactivate"}
                </button>
                <button
                  className="btn"
                  style={{ ...smallBtn, color: "var(--err-text)" }}
                  disabled={self}
                  title={self ? "You cannot delete your own account" : undefined}
                  onClick={() => {
                    if (window.confirm(`Delete ${u.email}? They are signed out and cannot sign in again.`))
                      remove.mutate(u.email);
                  }}
                >
                  Delete
                </button>
              </div>
            );
          })}

          {users.data!.invites.length > 0 && (
            <>
              <div
                style={{
                  padding: "14px 0 4px",
                  fontSize: "var(--fs-caption)",
                  fontWeight: "var(--fw-bold)",
                  color: "var(--text-3)",
                  textTransform: "uppercase",
                  letterSpacing: ".04em",
                }}
              >
                Pending invites
              </div>
              {users.data!.invites.map((i) => (
                <div key={i.id} style={rowStyle}>
                  <div style={{ flex: 1, minWidth: 0, fontSize: "var(--fs-caption)" }}>
                    <span className="mono">{i.email}</span> · {i.role}
                    <div style={{ color: "var(--text-3)" }}>expires {new Date(i.expiresAt).toLocaleString()}</div>
                  </div>
                  <button className="btn" style={smallBtn} onClick={() => cancel.mutate(i.id)}>
                    Cancel
                  </button>
                </div>
              ))}
            </>
          )}

          <InviteForm />
        </>
      )}
    </Card>
  );
}

function InviteForm() {
  const create = useCreateInvite();
  const [email, setEmail] = useState("");
  const [role, setRole] = useState<OperatorRole>("viewer");
  const [link, setLink] = useState<CreatedLink | null>(null);

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    if (!email.trim()) return;
    create.mutate(
      { email: email.trim(), role },
      {
        onSuccess: (created) => {
          setLink(created);
          setEmail("");
        },
      },
    );
  };

  return (
    <div style={{ padding: "14px 0" }}>
      <form onSubmit={submit} style={{ display: "flex", gap: 8, alignItems: "center" }}>
        <input
          type="email"
          value={email}
          maxLength={LIMITS.email}
          onChange={(e) => setEmail(e.target.value)}
          placeholder="Invite by email"
          style={{ flex: 1, padding: "8px 10px", fontSize: "var(--fs-caption)" }}
        />
        <select
          value={role}
          onChange={(e) => setRole(e.target.value as OperatorRole)}
          style={{ padding: "8px", fontSize: "var(--fs-caption)" }}
        >
          {ROLES.map((r) => (
            <option key={r} value={r}>
              {r}
            </option>
          ))}
        </select>
        <button type="submit" className="btn btn-primary" style={smallBtn} disabled={!email.trim() || create.isPending}>
          {create.isPending ? "Creating…" : "Create link"}
        </button>
      </form>
      {create.error && (
        <div style={{ paddingTop: 10 }}>
          <ProblemBanner error={create.error} />
        </div>
      )}
      {link && <OneTimeLink link={link} />}
    </div>
  );
}

// Metriquee sends no email: the superadmin passes the link on. It is shown only here, once.
export function OneTimeLink({ link }: { link: CreatedLink }) {
  const [copied, setCopied] = useState(false);
  const path = link.kind === "password-reset" ? "reset" : "invite";
  const url = `${window.location.origin}/${path}/${link.token}`;

  const copy = () => {
    navigator.clipboard?.writeText(url).catch(() => {});
    setCopied(true);
    setTimeout(() => setCopied(false), 1300);
  };

  return (
    <div style={{ marginTop: 12 }}>
      <div style={{ fontSize: "var(--fs-caption)", color: "var(--text-2)", lineHeight: 1.5, marginBottom: 7 }}>
        Send this link to <span className="mono">{link.email}</span>. It works once, until{" "}
        {new Date(link.expiresAt).toLocaleString()}, and is not shown again.
      </div>
      <div
        style={{
          display: "flex",
          alignItems: "center",
          gap: 8,
          padding: "10px 12px",
          background: "var(--surface-2)",
          border: "1px solid var(--border)",
          borderRadius: "var(--r-lg)",
        }}
      >
        <span
          className="mono"
          style={{ flex: 1, fontSize: "var(--fs-caption)", color: "var(--accent-2)", wordBreak: "break-all" }}
        >
          {url}
        </span>
        <button
          onClick={copy}
          className="btn-ghost"
          style={{
            display: "inline-flex",
            alignItems: "center",
            gap: 5,
            fontSize: "var(--fs-caption)",
            color: copied ? "var(--ok-text)" : "var(--accent-2)",
            flex: "none",
          }}
        >
          <Icon name={copied ? "check" : "copy"} size={13} strokeWidth={2} />
          {copied ? "Copied" : "Copy"}
        </button>
      </div>
    </div>
  );
}

const rowStyle: React.CSSProperties = {
  display: "flex",
  alignItems: "center",
  gap: 8,
  padding: "11px 0",
  borderBottom: "1px solid var(--border)",
};

const smallBtn: React.CSSProperties = { padding: "6px 10px", fontSize: "var(--fs-caption)" };
