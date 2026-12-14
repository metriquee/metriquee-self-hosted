import { useMemo, useState } from "react";
import {
  useRole,
  useApps,
  useChannels,
  useCreateChannel,
  useCreateRule,
  useDeleteChannel,
  useDeleteRule,
  useRules,
  useTestChannel,
  useRevealChannelSecrets,
  useUpdateChannel,
  useUpdateRule,
} from "../lib/hooks";
import { ALERT_CONDITIONS, type AlertChannel, type AlertRule } from "../lib/types";
import { Badge, Card, EmptyState, PageHeader, ProblemBanner, Skeleton } from "../components/ui";
import { Dialog } from "../components/Dialog";
import { Icon } from "../components/Icon";
import { LIMITS } from "../lib/limits";

const labelStyle: React.CSSProperties = {
  display: "block",
  fontSize: "var(--fs-caption)",
  fontWeight: "var(--fw-bold)",
  letterSpacing: ".04em",
  textTransform: "uppercase",
  color: "var(--text-3)",
  marginBottom: 7,
};
// text-input — 44px box, matching the pill buttons' effective height.
const inputStyle: React.CSSProperties = {
  width: "100%",
  padding: "11px 12px",
  fontSize: "var(--fs-sm)",
  marginBottom: 14,
};

// platform: about Metriquee itself (System status), not an app, so no app or environment.
const CONDITION_META: Record<
  string,
  { label: string; threshold?: boolean; window?: boolean; unit?: string; platform?: boolean }
> = {
  "new-exception-issue": { label: "New exception issue" },
  "exception-regression": { label: "Exception regression" },
  "health-degraded": { label: "Health degraded" },
  "uptime-down": { label: "Uptime check down" },
  "tls-expiring": { label: "TLS certificate expiring", threshold: true, unit: "days" },
  "slo-burn": { label: "SLO fast burn (1h and 5m)", threshold: true, unit: "× budget" },
  platform: { label: "Metriquee down or host disk full", platform: true },
  "error-rate": { label: "5xx error rate", threshold: true, window: true, unit: "%" },
  "latency-p95": { label: "p95 latency", threshold: true, window: true, unit: "ms" },
  "no-data": { label: "No data (heartbeat)", window: true, unit: "s" },
  cpu: { label: "CPU", threshold: true, window: true, unit: "%" },
  memory: { label: "Memory", threshold: true, window: true, unit: "bytes" },
};

function conditionLabel(t: string) {
  return CONDITION_META[t]?.label ?? t;
}

function severityColor(s: string): { color: string; soft: string } {
  if (s === "critical") return { color: "var(--err-text)", soft: "var(--err-soft)" };
  if (s === "warning") return { color: "var(--warn-text)", soft: "var(--warn-soft)" };
  return { color: "var(--info-text)", soft: "var(--info-soft)" };
}

function typeColor(t: string): { color: string; soft: string } {
  if (t === "telegram") return { color: "var(--info-text)", soft: "var(--info-soft)" };
  return { color: "var(--accent-2)", soft: "var(--accent-soft)" };
}

export function AlertsPage() {
  const channels = useChannels();
  const rules = useRules();
  const [channelModal, setChannelModal] = useState<{ open: boolean; edit?: AlertChannel }>({ open: false });
  const [ruleModal, setRuleModal] = useState<{ open: boolean; edit?: AlertRule }>({ open: false });

  const channelById = useMemo(() => new Map((channels.data ?? []).map((c) => [c.id, c])), [channels.data]);

  return (
    <div style={{ padding: "18px 22px 40px", maxWidth: 920 }}>
      <PageHeader
        title="Alerts"
        subtitle="Notification channels and the rules that fire to them. Delivery runs in the worker."
      />

      {/* Channels */}
      <Card style={{ overflow: "hidden", marginBottom: 20 }}>
        <SectionHeader
          title="Channels"
          hint="Telegram & webhook destinations"
          onAdd={() => setChannelModal({ open: true })}
          addLabel="Add channel"
        />
        {channels.isLoading ? (
          <Loading />
        ) : channels.error ? (
          <div style={{ padding: 16 }}>
            <ProblemBanner error={channels.error} onRetry={() => channels.refetch()} />
          </div>
        ) : (channels.data?.length ?? 0) === 0 ? (
          <EmptyState title="No channels yet" hint="Add a Telegram bot or webhook to start receiving alerts." />
        ) : (
          channels.data!.map((c) => (
            <ChannelRow key={c.id} channel={c} onEdit={() => setChannelModal({ open: true, edit: c })} />
          ))
        )}
      </Card>

      {/* Rules */}
      <Card style={{ overflow: "hidden" }}>
        <SectionHeader
          title="Rules"
          hint="What to watch for, and where to send it"
          onAdd={() => setRuleModal({ open: true })}
          addLabel="Add rule"
        />
        {rules.isLoading ? (
          <Loading />
        ) : rules.error ? (
          <div style={{ padding: 16 }}>
            <ProblemBanner error={rules.error} onRetry={() => rules.refetch()} />
          </div>
        ) : (rules.data?.length ?? 0) === 0 ? (
          <EmptyState title="No rules yet" hint="Create a rule to fire alerts to your channels." />
        ) : (
          rules.data!.map((r) => (
            <RuleRow
              key={r.id}
              rule={r}
              channelById={channelById}
              onEdit={() => setRuleModal({ open: true, edit: r })}
            />
          ))
        )}
      </Card>

      {channelModal.open && <ChannelModal edit={channelModal.edit} onClose={() => setChannelModal({ open: false })} />}
      {ruleModal.open && (
        <RuleModal edit={ruleModal.edit} channels={channels.data ?? []} onClose={() => setRuleModal({ open: false })} />
      )}
    </div>
  );
}

function Loading() {
  return (
    <>
      {Array.from({ length: 2 }).map((_, i) => (
        <div key={i} style={{ padding: "14px 16px", borderBottom: "1px solid var(--border)" }}>
          <Skeleton height={24} />
        </div>
      ))}
    </>
  );
}

function SectionHeader({
  title,
  hint,
  onAdd,
  addLabel,
}: {
  title: string;
  hint: string;
  onAdd: () => void;
  addLabel: string;
}) {
  const { canEdit } = useRole();
  return (
    <div
      style={{
        display: "flex",
        alignItems: "center",
        justifyContent: "space-between",
        padding: "13px 16px",
        borderBottom: "1px solid var(--border)",
        background: "var(--surface-2)",
      }}
    >
      <div>
        <div style={{ fontSize: "var(--fs-sm)", fontWeight: "var(--fw-bold)" }}>{title}</div>
        <div style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)", marginTop: 2 }}>{hint}</div>
      </div>
      {canEdit && (
        <button
          onClick={onAdd}
          className="btn btn-primary"
          style={{
            display: "inline-flex",
            alignItems: "center",
            gap: 6,
            fontSize: "var(--fs-caption)",
            padding: "7px 12px",
          }}
        >
          <Icon name="plus" size={14} strokeWidth={2} />
          {addLabel}
        </button>
      )}
    </div>
  );
}

function ChannelRow({ channel, onEdit }: { channel: AlertChannel; onEdit: () => void }) {
  const update = useUpdateChannel();
  const del = useDeleteChannel();
  const test = useTestChannel();
  const { canEdit } = useRole();
  const tc = typeColor(channel.type);
  const target = channel.type === "telegram" ? channel.config.chatId : channel.config.url;

  const onDelete = () => {
    if (window.confirm(`Delete channel “${channel.name}”? Rules referencing it will stop notifying it.`))
      del.mutate(channel.id);
  };

  return (
    <div
      style={{
        display: "grid",
        gridTemplateColumns: "1fr auto",
        gap: 12,
        alignItems: "center",
        padding: "12px 16px",
        borderBottom: "1px solid var(--border)",
        opacity: channel.enabled ? 1 : 0.6,
      }}
    >
      <div style={{ minWidth: 0 }}>
        <div style={{ display: "flex", alignItems: "center", gap: 8 }}>
          <Badge color={tc.color} soft={tc.soft} mono>
            {channel.type}
          </Badge>
          <span
            style={{
              fontSize: "var(--fs-sm)",
              fontWeight: "var(--fw-bold)",
              whiteSpace: "nowrap",
              overflow: "hidden",
              textOverflow: "ellipsis",
            }}
          >
            {channel.name}
          </span>
        </div>
        <div
          className="mono"
          style={{
            fontSize: "var(--fs-caption)",
            color: "var(--text-3)",
            marginTop: 4,
            whiteSpace: "nowrap",
            overflow: "hidden",
            textOverflow: "ellipsis",
          }}
        >
          {target || "—"}
          {channel.config.botToken && ` · token ${channel.config.botToken}`}
          {channel.config.secret && ` · signed ${channel.config.secret}`}
        </div>
        {test.data && (
          <div
            style={{
              fontSize: "var(--fs-caption)",
              marginTop: 5,
              color: test.data.success ? "var(--ok-text)" : "var(--err-text)",
            }}
          >
            {test.data.success ? "✓ Test sent" : `✗ ${test.data.error ?? "Test failed"}`}
          </div>
        )}
      </div>
      {canEdit && (
        <div style={{ display: "flex", alignItems: "center", gap: 6 }}>
          <button
            onClick={() => test.mutate(channel.id)}
            disabled={test.isPending}
            className="btn"
            style={{ fontSize: "var(--fs-caption)", padding: "6px 10px" }}
          >
            {test.isPending ? "Sending…" : "Test"}
          </button>
          <Toggle
            label={`Channel ${channel.name}`}
            on={channel.enabled}
            pending={update.isPending}
            onChange={(v) => update.mutate({ id: channel.id, body: { enabled: v } })}
          />
          <IconBtn name="edit" onClick={onEdit} title={`Edit channel ${channel.name}`} />
          <IconBtn name="trash" onClick={onDelete} title={`Delete channel ${channel.name}`} danger />
        </div>
      )}
    </div>
  );
}

function RuleRow({
  rule,
  channelById,
  onEdit,
}: {
  rule: AlertRule;
  channelById: Map<string, AlertChannel>;
  onEdit: () => void;
}) {
  const update = useUpdateRule();
  const del = useDeleteRule();
  const { canEdit } = useRole();
  const sc = severityColor(rule.severity);
  const meta = CONDITION_META[rule.conditionType];

  const summary = useMemo(() => {
    let s = conditionLabel(rule.conditionType);
    if (meta?.threshold && rule.threshold != null) s += ` > ${rule.threshold}${meta.unit ?? ""}`;
    if (meta?.window && rule.windowSeconds) s += ` over ${Math.round(rule.windowSeconds / 60) || 1}m`;
    return s;
  }, [rule, meta]);

  const channelNames = rule.channelIds.map((id) => channelById.get(id)?.name ?? "unknown").join(", ");

  const onDelete = () => {
    if (window.confirm(`Delete rule “${rule.name}”?`)) del.mutate(rule.id);
  };

  return (
    <div
      style={{
        display: "grid",
        gridTemplateColumns: "1fr auto",
        gap: 12,
        alignItems: "center",
        padding: "12px 16px",
        borderBottom: "1px solid var(--border)",
        opacity: rule.enabled ? 1 : 0.6,
      }}
    >
      <div style={{ minWidth: 0 }}>
        <div style={{ display: "flex", alignItems: "center", gap: 8, flexWrap: "wrap" }}>
          <Badge color={sc.color} soft={sc.soft} mono>
            {rule.severity}
          </Badge>
          <span style={{ fontSize: "var(--fs-sm)", fontWeight: "var(--fw-bold)" }}>{rule.name}</span>
          <Badge mono>
            {rule.conditionType === "platform" ? "metriquee" : rule.appId === "*" ? "all apps" : rule.appId}
          </Badge>
          {rule.environmentFilter && (
            <Badge mono color="var(--accent-2)" soft="var(--accent-soft)">
              {rule.environmentFilter}
            </Badge>
          )}
        </div>
        <div style={{ fontSize: "var(--fs-caption)", color: "var(--text-2)", marginTop: 4 }}>{summary}</div>
        <div
          className="mono"
          style={{
            fontSize: "var(--fs-caption)",
            color: "var(--text-3)",
            marginTop: 3,
            whiteSpace: "nowrap",
            overflow: "hidden",
            textOverflow: "ellipsis",
          }}
        >
          → {channelNames || "no channels"} · cooldown {Math.round(rule.cooldownSeconds / 60) || 1}m
        </div>
      </div>
      {canEdit && (
        <div style={{ display: "flex", alignItems: "center", gap: 6 }}>
          <Toggle
            label={`Rule ${rule.name}`}
            on={rule.enabled}
            pending={update.isPending}
            onChange={(v) => update.mutate({ id: rule.id, body: { enabled: v } })}
          />
          <IconBtn name="edit" onClick={onEdit} title={`Edit rule ${rule.name}`} />
          <IconBtn name="trash" onClick={onDelete} title={`Delete rule ${rule.name}`} danger />
        </div>
      )}
    </div>
  );
}

function IconBtn({
  name,
  onClick,
  title,
  danger,
}: {
  name: "edit" | "trash";
  onClick: () => void;
  title: string;
  danger?: boolean;
}) {
  return (
    <button
      onClick={onClick}
      title={title}
      aria-label={title}
      className="btn"
      style={{
        width: 30,
        height: 30,
        display: "flex",
        alignItems: "center",
        justifyContent: "center",
        padding: 0,
        color: danger ? "var(--err-text)" : "var(--text-2)",
      }}
    >
      <Icon name={name} size={14} strokeWidth={1.9} />
    </button>
  );
}

function Toggle({
  on,
  onChange,
  pending,
  label,
}: {
  on: boolean;
  onChange: (v: boolean) => void;
  pending?: boolean;
  // What is switched on or off, e.g. "Channel Ops Telegram".
  label: string;
}) {
  return (
    <button
      role="switch"
      aria-checked={on}
      aria-label={label}
      onClick={() => onChange(!on)}
      disabled={pending}
      title={on ? "Enabled — click to disable" : "Disabled — click to enable"}
      style={{
        width: 38,
        height: 22,
        borderRadius: "var(--r-full)",
        border: "none",
        cursor: "pointer",
        padding: 2,
        background: on ? "var(--ok)" : "var(--surface-3)",
        position: "relative",
        transition: "background .15s",
      }}
    >
      <span
        style={{
          display: "block",
          width: 18,
          height: 18,
          borderRadius: "50%",
          background: "#fff",
          transform: on ? "translateX(16px)" : "translateX(0)",
          transition: "transform .15s",
        }}
      />
    </button>
  );
}

// ---------------- Channel modal ----------------
function ChannelModal({ edit, onClose }: { edit?: AlertChannel; onClose: () => void }) {
  const create = useCreateChannel();
  const update = useUpdateChannel();
  const reveal = useRevealChannelSecrets();
  const isEdit = !!edit;
  const [shown, setShown] = useState(false);

  const [type, setType] = useState(edit?.type ?? "telegram");
  const [name, setName] = useState(edit?.name ?? "");
  const [chatId, setChatId] = useState(edit?.config.chatId ?? "");
  const [botToken, setBotToken] = useState("");
  const [url, setUrl] = useState(edit?.config.url ?? "");
  const [secret, setSecret] = useState("");
  const [headers, setHeaders] = useState(
    edit?.config.headers
      ? Object.entries(edit.config.headers)
          .map(([k, v]) => `${k}: ${v}`)
          .join("\n")
      : "",
  );

  const pending = create.isPending || update.isPending;
  const error = create.error || update.error || reveal.error;

  // "Show": put the real values in the fields. Untouched masked values are kept by the server anyway.
  const showSecrets = () =>
    reveal.mutate(edit!.id, {
      onSuccess: (s) => {
        setBotToken(s.botToken ?? "");
        setSecret(s.secret ?? "");
        setHeaders(
          s.headers
            ? Object.entries(s.headers)
                .map(([k, v]) => `${k}: ${v}`)
                .join("\n")
            : "",
        );
        setShown(true);
      },
    });
  const showButton = isEdit && !shown && (edit!.config.botToken || edit!.config.secret || edit!.config.headers) && (
    <button
      type="button"
      className="btn-ghost"
      onClick={showSecrets}
      disabled={reveal.isPending}
      style={{ fontSize: "var(--fs-caption)", color: "var(--accent-2)", marginBottom: 10 }}
    >
      {reveal.isPending ? "Loading…" : "Show secrets"}
    </button>
  );

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    const config =
      type === "telegram"
        ? { chatId: chatId.trim(), botToken: botToken.trim() ? botToken.trim() : null }
        : { url: url.trim(), secret: secret.trim() ? secret.trim() : null, headers: parseHeaders(headers) };

    if (isEdit) {
      update.mutate({ id: edit!.id, body: { name: name.trim(), config } }, { onSuccess: onClose });
    } else {
      create.mutate({ type, name: name.trim(), config }, { onSuccess: onClose });
    }
  };

  return (
    <Modal title={isEdit ? "Edit channel" : "Add channel"} onClose={onClose}>
      <form onSubmit={submit} style={{ padding: 18 }}>
        <div id="alert-type" style={labelStyle}>
          Type
        </div>
        <div role="group" aria-labelledby="alert-type" style={{ display: "flex", gap: 8, marginBottom: 14 }}>
          {["telegram", "webhook"].map((t) => {
            const active = type === t;
            const disabled = isEdit && t !== edit!.type;
            return (
              <button
                type="button"
                key={t}
                disabled={disabled}
                onClick={() => setType(t)}
                aria-pressed={active}
                className="mono"
                // radio-option / radio-option-selected: selection is signalled
                // by a 2px cobalt rule, not by a fill.
                style={{
                  flex: 1,
                  padding: active ? "10px 0" : "11px 0",
                  border: active ? "2px solid var(--mq-primary-deep)" : "1px solid var(--border-2)",
                  borderRadius: "var(--r-lg)",
                  background: "var(--surface)",
                  color: active ? "var(--accent)" : "var(--text-2)",
                  cursor: disabled ? "not-allowed" : "pointer",
                  fontSize: "var(--fs-caption)",
                  fontWeight: "var(--fw-bold)",
                  opacity: disabled ? 0.4 : 1,
                }}
              >
                {t}
              </button>
            );
          })}
        </div>

        <label htmlFor="alert-name" style={labelStyle}>
          Name
        </label>
        <input
          id="alert-name"
          data-autofocus
          value={name}
          maxLength={LIMITS.name}
          onChange={(e) => setName(e.target.value)}
          placeholder="e.g. Ops Telegram"
          style={inputStyle}
        />

        {/* Both types' fields share one grid cell, so switching the type does not resize the dialog. */}
        <div style={{ display: "grid" }}>
          <div style={stackCell(type === "telegram")}>
            <label htmlFor="alert-bot-token" style={labelStyle}>
              Bot token
            </label>
            <input
              id="alert-bot-token"
              value={botToken}
              maxLength={LIMITS.secret}
              onChange={(e) => setBotToken(e.target.value)}
              type={shown ? "text" : "password"}
              placeholder={
                isEdit && edit!.config.botToken ? `${edit!.config.botToken} (leave blank to keep)` : "123456:ABC-DEF…"
              }
              style={inputStyle}
            />
            <label htmlFor="alert-chat-id" style={labelStyle}>
              Chat ID
            </label>
            <input
              id="alert-chat-id"
              value={chatId}
              maxLength={LIMITS.name}
              onChange={(e) => setChatId(e.target.value)}
              className="mono"
              placeholder="-1001234567890 or @channel"
              style={inputStyle}
            />
            {showButton}
          </div>
          <div style={stackCell(type === "webhook")}>
            <label htmlFor="alert-webhook-url" style={labelStyle}>
              Webhook URL
            </label>
            <input
              id="alert-webhook-url"
              value={url}
              maxLength={LIMITS.url}
              onChange={(e) => setUrl(e.target.value)}
              className="mono"
              placeholder="https://example.com/hooks/metriquee"
              style={inputStyle}
            />
            <label htmlFor="alert-signing-secret-optional" style={labelStyle}>
              Signing secret (optional)
            </label>
            <input
              id="alert-signing-secret-optional"
              value={secret}
              maxLength={LIMITS.secret}
              onChange={(e) => setSecret(e.target.value)}
              type={shown ? "text" : "password"}
              placeholder={
                isEdit && edit!.config.secret ? `${edit!.config.secret} (leave blank to keep)` : "HMAC-SHA256 secret"
              }
              style={inputStyle}
            />
            <label htmlFor="alert-headers-one-per-line-key" style={labelStyle}>
              Headers (one per line, “Key: Value”)
            </label>
            <textarea
              id="alert-headers-one-per-line-key"
              value={headers}
              onChange={(e) => setHeaders(e.target.value)}
              className="mono"
              placeholder="Authorization: Bearer …"
              rows={3}
              style={{ ...inputStyle, resize: "vertical" }}
            />
            {showButton}
          </div>
        </div>

        {error && (
          <div style={{ marginBottom: 14 }}>
            <ProblemBanner error={error} />
          </div>
        )}

        <div style={{ display: "flex", justifyContent: "flex-end", gap: 9 }}>
          <button type="button" onClick={onClose} className="btn" style={{ padding: "8px 15px" }}>
            Cancel
          </button>
          <button
            type="submit"
            className="btn btn-primary"
            disabled={!name.trim() || pending}
            style={{ padding: "8px 16px" }}
          >
            {pending ? "Saving…" : isEdit ? "Save" : "Create channel"}
          </button>
        </div>
      </form>
    </Modal>
  );
}

function parseHeaders(text: string): Record<string, string> {
  const out: Record<string, string> = {};
  for (const line of text.split("\n")) {
    const i = line.indexOf(":");
    if (i <= 0) continue;
    const key = line.slice(0, i).trim();
    const value = line.slice(i + 1).trim();
    if (key) out[key] = value;
  }
  return out;
}

// ---------------- Rule modal ----------------
function RuleModal({ edit, channels, onClose }: { edit?: AlertRule; channels: AlertChannel[]; onClose: () => void }) {
  const create = useCreateRule();
  const update = useUpdateRule();
  const apps = useApps();
  const isEdit = !!edit;

  const [name, setName] = useState(edit?.name ?? "");
  const [appId, setAppId] = useState(edit?.appId ?? "*");
  const [conditionType, setConditionType] = useState(edit?.conditionType ?? "error-rate");
  const [threshold, setThreshold] = useState(edit?.threshold != null ? String(edit.threshold) : "");
  const [windowMin, setWindowMin] = useState(edit?.windowSeconds ? String(Math.round(edit.windowSeconds / 60)) : "5");
  const [environmentFilter, setEnvironmentFilter] = useState(edit?.environmentFilter ?? "");
  const [severity, setSeverity] = useState<string>(edit?.severity ?? "warning");
  const [cooldownMin, setCooldownMin] = useState(String(edit ? Math.round(edit.cooldownSeconds / 60) || 5 : 5));
  const [channelIds, setChannelIds] = useState<string[]>(edit?.channelIds ?? []);

  const meta = CONDITION_META[conditionType];
  const pending = create.isPending || update.isPending;
  const error = create.error || update.error;

  const toggleChannel = (id: string) =>
    setChannelIds((cur) => (cur.includes(id) ? cur.filter((x) => x !== id) : [...cur, id]));

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    const window = meta?.window ? Math.max(1, Number(windowMin) || 5) * 60 : null;
    const body = {
      name: name.trim(),
      conditionType,
      threshold: meta?.threshold && threshold.trim() ? Number(threshold) : null,
      windowSeconds: window,
      environmentFilter: environmentFilter.trim() || null,
      severity,
      channelIds,
      cooldownSeconds: Math.max(0, Number(cooldownMin) || 0) * 60,
    };
    if (isEdit) {
      update.mutate({ id: edit!.id, body }, { onSuccess: onClose });
    } else {
      create.mutate({ ...body, appId }, { onSuccess: onClose });
    }
  };

  return (
    <Modal title={isEdit ? "Edit rule" : "Add rule"} onClose={onClose}>
      <form onSubmit={submit} style={{ padding: 18 }}>
        <label htmlFor="alert-name-2" style={labelStyle}>
          Name
        </label>
        <input
          id="alert-name-2"
          data-autofocus
          value={name}
          maxLength={LIMITS.name}
          onChange={(e) => setName(e.target.value)}
          placeholder="e.g. Prod 5xx spike"
          style={inputStyle}
        />

        <div style={{ display: "flex", gap: 12 }}>
          <div style={{ flex: 1 }}>
            <label htmlFor="alert-app" style={labelStyle}>
              App
            </label>
            <select
              id="alert-app"
              value={meta?.platform ? "*" : appId}
              disabled={isEdit || meta?.platform}
              onChange={(e) => setAppId(e.target.value)}
              style={{ ...inputStyle, opacity: isEdit || meta?.platform ? 0.6 : 1 }}
            >
              <option value="*">{meta?.platform ? "Metriquee itself" : "All apps"}</option>
              {(apps.data ?? []).map((a) => (
                <option key={a.appId} value={a.appId}>
                  {a.name}
                </option>
              ))}
            </select>
          </div>
          <div style={{ flex: 1 }}>
            <label htmlFor="alert-severity" style={labelStyle}>
              Severity
            </label>
            <select
              id="alert-severity"
              value={severity}
              onChange={(e) => setSeverity(e.target.value)}
              style={inputStyle}
            >
              <option value="info">info</option>
              <option value="warning">warning</option>
              <option value="critical">critical</option>
            </select>
          </div>
        </div>

        <label htmlFor="alert-condition" style={labelStyle}>
          Condition
        </label>
        <select
          id="alert-condition"
          value={conditionType}
          onChange={(e) => setConditionType(e.target.value)}
          style={inputStyle}
        >
          {ALERT_CONDITIONS.map((c) => (
            <option key={c} value={c}>
              {conditionLabel(c)}
            </option>
          ))}
        </select>

        {meta?.platform && (
          <p style={{ margin: "-6px 0 14px", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
            Fires when a Metriquee service, MongoDB, Elasticsearch or RabbitMQ has been down for over 2 minutes, or the
            host disk is over 90% full, and again when it recovers. See System status.
          </p>
        )}

        {(meta?.threshold || meta?.window) && (
          <div style={{ display: "flex", gap: 12 }}>
            {meta?.threshold && (
              <div style={{ flex: 1 }}>
                <label htmlFor="alert-threshold-meta-unit-meta" style={labelStyle}>
                  Threshold{meta.unit ? ` (${meta.unit})` : ""}
                </label>
                <input
                  id="alert-threshold-meta-unit-meta"
                  value={threshold}
                  onChange={(e) => setThreshold(e.target.value)}
                  type="number"
                  step="any"
                  placeholder="e.g. 5"
                  style={inputStyle}
                />
              </div>
            )}
            {meta?.window && (
              <div style={{ flex: 1 }}>
                <label htmlFor="alert-window-minutes" style={labelStyle}>
                  Window (minutes)
                </label>
                <input
                  id="alert-window-minutes"
                  value={windowMin}
                  onChange={(e) => setWindowMin(e.target.value)}
                  type="number"
                  min="1"
                  style={inputStyle}
                />
              </div>
            )}
          </div>
        )}

        <div style={{ display: "flex", gap: 12 }}>
          <div style={{ flex: 1 }}>
            <label htmlFor="alert-environment-filter-optio" style={labelStyle}>
              Environment filter (optional)
            </label>
            <input
              id="alert-environment-filter-optio"
              value={meta?.platform ? "" : environmentFilter}
              disabled={meta?.platform}
              maxLength={LIMITS.name}
              onChange={(e) => setEnvironmentFilter(e.target.value)}
              className="mono"
              placeholder="prod"
              style={inputStyle}
            />
          </div>
          <div style={{ flex: 1 }}>
            <label htmlFor="alert-cooldown-minutes" style={labelStyle}>
              Cooldown (minutes)
            </label>
            <input
              id="alert-cooldown-minutes"
              value={cooldownMin}
              onChange={(e) => setCooldownMin(e.target.value)}
              type="number"
              min="0"
              style={inputStyle}
            />
          </div>
        </div>

        <div id="alert-channels" style={labelStyle}>
          Channels
        </div>
        <div
          role="group"
          aria-labelledby="alert-channels"
          style={{
            border: "1px solid var(--border)",
            borderRadius: "var(--r-lg)",
            padding: channels.length ? 4 : 12,
            marginBottom: 14,
            maxHeight: 150,
            overflow: "auto",
          }}
        >
          {channels.length === 0 ? (
            <span style={{ fontSize: "var(--fs-caption)", color: "var(--text-3)" }}>
              No channels yet — add one first.
            </span>
          ) : (
            channels.map((c) => (
              <label
                key={c.id}
                style={{
                  display: "flex",
                  alignItems: "center",
                  gap: 9,
                  padding: "6px 8px",
                  cursor: "pointer",
                  fontSize: "var(--fs-caption)",
                }}
              >
                <input type="checkbox" checked={channelIds.includes(c.id)} onChange={() => toggleChannel(c.id)} />
                <Badge color={typeColor(c.type).color} soft={typeColor(c.type).soft} mono>
                  {c.type}
                </Badge>
                <span>{c.name}</span>
              </label>
            ))
          )}
        </div>

        {error && (
          <div style={{ marginBottom: 14 }}>
            <ProblemBanner error={error} />
          </div>
        )}

        <div style={{ display: "flex", justifyContent: "flex-end", gap: 9 }}>
          <button type="button" onClick={onClose} className="btn" style={{ padding: "8px 15px" }}>
            Cancel
          </button>
          <button
            type="submit"
            className="btn btn-primary"
            disabled={!name.trim() || pending}
            style={{ padding: "8px 16px" }}
          >
            {pending ? "Saving…" : isEdit ? "Save" : "Create rule"}
          </button>
        </div>
      </form>
    </Modal>
  );
}

// One of several layers stacked in the same grid cell: the grid takes the tallest one's size,
// and only the active layer is visible (hidden ones are out of the tab order and the a11y tree).
function stackCell(active: boolean): React.CSSProperties {
  return { gridArea: "1 / 1", visibility: active ? "visible" : "hidden" };
}

// ---------------- Modal shell ----------------
function Modal({ title, onClose, children }: { title: string; onClose: () => void; children: React.ReactNode }) {
  return (
    <Dialog title={title} onClose={onClose}>
      {children}
    </Dialog>
  );
}
