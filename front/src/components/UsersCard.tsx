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
import css from "./UsersCard.module.css";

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
    <Card className={css.box}>
      <div className={css.users}>Users</div>

      {users.isLoading ? (
        <div className={css.box2}>
          <Skeleton height={64} />
        </div>
      ) : users.error ? (
        <div className={css.box2}>
          <ProblemBanner error={users.error} onRetry={() => users.refetch()} />
        </div>
      ) : (
        <>
          {mutationError && (
            <div className={css.box3}>
              <ProblemBanner error={mutationError} />
            </div>
          )}
          {resetLink.data && (
            <div className={css.box4}>
              <OneTimeLink link={resetLink.data} />
            </div>
          )}

          {users.data!.users.map((u) => {
            const self = u.email === me?.email;
            return (
              <div key={u.email} className={css.row}>
                <div className={css.box5}>
                  <div className={`mono ${css.text}`}>
                    {u.email} {self && <span className={css.you}>(you)</span>}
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
                  className={css.input}
                >
                  {ROLES.map((r) => (
                    <option key={r} value={r}>
                      {r}
                    </option>
                  ))}
                </select>
                <button
                  className={`btn ${css.smallBtn}`}

                  title="A 1-hour link that sets a new password"
                  onClick={() => resetLink.mutate(u.email)}
                >
                  Reset link
                </button>
                <button
                  className={`btn ${css.smallBtn}`}

                  onClick={() => update.mutate({ email: u.email, disabled: !u.disabled })}
                >
                  {u.disabled ? "Activate" : "Deactivate"}
                </button>
                <button
                  className={`btn ${css.smallBtn} ${css.delete}`}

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
              <div className={css.pendingInvites}>Pending invites</div>
              {users.data!.invites.map((i) => (
                <div key={i.id} className={css.row}>
                  <div className={css.text2}>
                    <span className="mono">{i.email}</span> · {i.role}
                    <div className={css.you}>expires {new Date(i.expiresAt).toLocaleString()}</div>
                  </div>
                  <button className={`btn ${css.smallBtn}`} onClick={() => cancel.mutate(i.id)}>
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
    <div className={css.box2}>
      <form onSubmit={submit} className={css.inviteFormRow}>
        <input
          type="email"
          value={email}
          maxLength={LIMITS.email}
          onChange={(e) => setEmail(e.target.value)}
          placeholder="Invite by email"
          className={css.inviteFormInput}
        />
        <select value={role} onChange={(e) => setRole(e.target.value as OperatorRole)} className={css.inviteFormInput2}>
          {ROLES.map((r) => (
            <option key={r} value={r}>
              {r}
            </option>
          ))}
        </select>
        <button
          type="submit"
          className={`btn btn-primary ${css.smallBtn}`}
          disabled={!email.trim() || create.isPending}
        >
          {create.isPending ? "Creating…" : "Create link"}
        </button>
      </form>
      {create.error && (
        <div className={css.inviteFormBox}>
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
    <div className={css.oneTimeLinkBox}>
      <div className={css.oneTimeLinkText}>
        Send this link to <span className="mono">{link.email}</span>. It works once, until{" "}
        {new Date(link.expiresAt).toLocaleString()}, and is not shown again.
      </div>
      <div className={css.oneTimeLinkRow}>
        <span className={`mono ${css.oneTimeLinkUrl}`}>{url}</span>
        <button
          onClick={copy}
          className={`btn-ghost ${css.oneTimeLinkButton}`}
          style={{ color: copied ? "var(--ok-text)" : "var(--accent-2)" }}
        >
          <Icon name={copied ? "check" : "copy"} size={13} strokeWidth={2} />
          {copied ? "Copied" : "Copy"}
        </button>
      </div>
    </div>
  );
}
