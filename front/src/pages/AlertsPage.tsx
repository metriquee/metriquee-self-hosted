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
import css from "./AlertsPage.module.css";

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
    <div className={css.box}>
      <PageHeader
        title="Alerts"
        subtitle="Notification channels and the rules that fire to them. Delivery runs in the worker."
      />

      {/* Channels */}
      <Card className={css.box2}>
        <SectionHeader
          title="Channels"
          hint="Telegram & webhook destinations"
          onAdd={() => setChannelModal({ open: true })}
          addLabel="Add channel"
        />
        {channels.isLoading ? (
          <Loading />
        ) : channels.error ? (
          <div className={css.box3}>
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
      <Card className={css.box4}>
        <SectionHeader
          title="Rules"
          hint="What to watch for, and where to send it"
          onAdd={() => setRuleModal({ open: true })}
          addLabel="Add rule"
        />
        {rules.isLoading ? (
          <Loading />
        ) : rules.error ? (
          <div className={css.box3}>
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
        <div key={i} className={css.loadingBox}>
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
    <div className={css.sectionHeaderRow}>
      <div>
        <div className={css.sectionHeaderTitle}>{title}</div>
        <div className={css.sectionHeaderHint}>{hint}</div>
      </div>
      {canEdit && (
        <button onClick={onAdd} className={`btn btn-primary ${css.sectionHeaderButton}`}>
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
    <div className={css.channelRowGrid} style={{ opacity: channel.enabled ? 1 : 0.6 }}>
      <div className={css.channelRowBox}>
        <div className={css.channelRowRow}>
          <Badge color={tc.color} soft={tc.soft} mono>
            {channel.type}
          </Badge>
          <span className={css.channelRowName}>{channel.name}</span>
        </div>
        <div className={`mono ${css.channelRowText}`}>
          {target || "—"}
          {channel.config.botToken && ` · token ${channel.config.botToken}`}
          {channel.config.secret && ` · signed ${channel.config.secret}`}
        </div>
        {test.data && (
          <div
            className={css.channelRowText2}
            style={{ color: test.data.success ? "var(--ok-text)" : "var(--err-text)" }}
          >
            {test.data.success ? "✓ Test sent" : `✗ ${test.data.error ?? "Test failed"}`}
          </div>
        )}
      </div>
      {canEdit && (
        <div className={css.channelRowRow2}>
          <button
            onClick={() => test.mutate(channel.id)}
            disabled={test.isPending}
            className={`btn ${css.channelRowButton}`}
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
  const apps = useApps({ includeDeleting: true });
  const sc = severityColor(rule.severity);
  // The app's name, not its 32-character id; the id stays in the tooltip.
  const appName = apps.data?.find((a) => a.appId === rule.appId)?.name;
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
    <div className={css.channelRowGrid} style={{ opacity: rule.enabled ? 1 : 0.6 }}>
      <div className={css.channelRowBox}>
        <div className={css.ruleRowRow}>
          <Badge color={sc.color} soft={sc.soft} mono>
            {rule.severity}
          </Badge>
          <span className={css.sectionHeaderTitle}>{rule.name}</span>
          <span title={rule.appId === "*" ? undefined : rule.appId}>
            <Badge mono>
              {rule.conditionType === "platform"
                ? "metriquee"
                : rule.appId === "*"
                  ? "all apps"
                  : (appName ?? rule.appId)}
            </Badge>
          </span>
          {rule.environmentFilter && (
            <Badge mono color="var(--accent-2)" soft="var(--accent-soft)">
              {rule.environmentFilter}
            </Badge>
          )}
        </div>
        <div className={css.ruleRowSummary}>{summary}</div>
        <div className={`mono ${css.ruleRowText}`}>
          → {channelNames || "no channels"} · cooldown {Math.round(rule.cooldownSeconds / 60) || 1}m
        </div>
      </div>
      {canEdit && (
        <div className={css.channelRowRow2}>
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
      className={`btn ${css.iconBtnButton}`}
      style={{ color: danger ? "var(--err-text)" : "var(--text-2)" }}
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
      className={css.toggleButton}
      style={{ background: on ? "var(--ok)" : "var(--surface-3)" }}
    >
      <span className={css.toggleBox} style={{ transform: on ? "translateX(16px)" : "translateX(0)" }} />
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
      className={`btn-ghost ${css.channelModalButton}`}
      onClick={showSecrets}
      disabled={reveal.isPending}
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
      <form onSubmit={submit} className={css.channelModalBox}>
        <div id="alert-type" className={css.label}>
          Type
        </div>
        <div role="group" aria-labelledby="alert-type" className={css.channelModalRow}>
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
                className={`mono ${css.channelModalT}`}
                // radio-option / radio-option-selected: selection is signalled
                // by a 2px cobalt rule, not by a fill.
                style={{
                  padding: active ? "10px 0" : "11px 0",
                  border: active ? "2px solid var(--mq-primary-deep)" : "1px solid var(--border-2)",
                  borderRadius: "var(--r-lg)",
                  color: active ? "var(--accent)" : "var(--text-2)",
                  cursor: disabled ? "not-allowed" : "pointer",
                  opacity: disabled ? 0.4 : 1,
                }}
              >
                {t}
              </button>
            );
          })}
        </div>

        <label htmlFor="alert-name" className={css.label}>
          Name
        </label>
        <input
          id="alert-name"
          data-autofocus
          value={name}
          maxLength={LIMITS.name}
          onChange={(e) => setName(e.target.value)}
          placeholder="e.g. Ops Telegram"
          className={css.input}
        />

        {/* Both types' fields share one grid cell, so switching the type does not resize the dialog. */}
        <div className={css.channelModalGrid}>
          <div style={stackCell(type === "telegram")}>
            <label htmlFor="alert-bot-token" className={css.label}>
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
              className={css.input}
            />
            <label htmlFor="alert-chat-id" className={css.label}>
              Chat ID
            </label>
            <input
              id="alert-chat-id"
              value={chatId}
              maxLength={LIMITS.name}
              onChange={(e) => setChatId(e.target.value)}
              className={`mono ${css.input}`}
              placeholder="-1001234567890 or @channel"
            />
            {showButton}
          </div>
          <div style={stackCell(type === "webhook")}>
            <label htmlFor="alert-webhook-url" className={css.label}>
              Webhook URL
            </label>
            <input
              id="alert-webhook-url"
              value={url}
              maxLength={LIMITS.url}
              onChange={(e) => setUrl(e.target.value)}
              className={`mono ${css.input}`}
              placeholder="https://example.com/hooks/metriquee"
            />
            <label htmlFor="alert-signing-secret-optional" className={css.label}>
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
              className={css.input}
            />
            <label htmlFor="alert-headers-one-per-line-key" className={css.label}>
              Headers (one per line, “Key: Value”)
            </label>
            <textarea
              id="alert-headers-one-per-line-key"
              value={headers}
              onChange={(e) => setHeaders(e.target.value)}
              className={`mono ${css.input} ${css.channelModalInput}`}
              placeholder="Authorization: Bearer …"
              rows={3}
            />
            {showButton}
          </div>
        </div>

        {error && (
          <div className={css.channelModalBox2}>
            <ProblemBanner error={error} />
          </div>
        )}

        <div className={css.channelModalRow2}>
          <button type="button" onClick={onClose} className={`btn ${css.channelModalCancel}`}>
            Cancel
          </button>
          <button
            type="submit"
            className={`btn btn-primary ${css.channelModalButton2}`}
            disabled={!name.trim() || pending}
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
      <form onSubmit={submit} className={css.channelModalBox}>
        <label htmlFor="alert-name-2" className={css.label}>
          Name
        </label>
        <input
          id="alert-name-2"
          data-autofocus
          value={name}
          maxLength={LIMITS.name}
          onChange={(e) => setName(e.target.value)}
          placeholder="e.g. Prod 5xx spike"
          className={css.input}
        />

        <div className={css.ruleModalRow}>
          <div className={css.ruleModalBox}>
            <label htmlFor="alert-app" className={css.label}>
              App
            </label>
            <select
              id="alert-app"
              value={meta?.platform ? "*" : appId}
              disabled={isEdit || meta?.platform}
              onChange={(e) => setAppId(e.target.value)}
              className={css.input}
              style={{ opacity: isEdit || meta?.platform ? 0.6 : 1 }}
            >
              <option value="*">{meta?.platform ? "Metriquee itself" : "All apps"}</option>
              {(apps.data ?? []).map((a) => (
                <option key={a.appId} value={a.appId}>
                  {a.name}
                </option>
              ))}
            </select>
          </div>
          <div className={css.ruleModalBox}>
            <label htmlFor="alert-severity" className={css.label}>
              Severity
            </label>
            <select
              id="alert-severity"
              value={severity}
              onChange={(e) => setSeverity(e.target.value)}
              className={css.input}
            >
              <option value="info">info</option>
              <option value="warning">warning</option>
              <option value="critical">critical</option>
            </select>
          </div>
        </div>

        <label htmlFor="alert-condition" className={css.label}>
          Condition
        </label>
        <select
          id="alert-condition"
          value={conditionType}
          onChange={(e) => setConditionType(e.target.value)}
          className={css.input}
        >
          {ALERT_CONDITIONS.map((c) => (
            <option key={c} value={c}>
              {conditionLabel(c)}
            </option>
          ))}
        </select>

        {meta?.platform && (
          <p className={css.ruleModalText}>
            Fires when a Metriquee service, MongoDB, Elasticsearch or RabbitMQ has been down for over 2 minutes, or the
            host disk is over 90% full, and again when it recovers. See System status.
          </p>
        )}

        {(meta?.threshold || meta?.window) && (
          <div className={css.ruleModalRow}>
            {meta?.threshold && (
              <div className={css.ruleModalBox}>
                <label htmlFor="alert-threshold-meta-unit-meta" className={css.label}>
                  Threshold{meta.unit ? ` (${meta.unit})` : ""}
                </label>
                <input
                  id="alert-threshold-meta-unit-meta"
                  value={threshold}
                  onChange={(e) => setThreshold(e.target.value)}
                  type="number"
                  step="any"
                  placeholder="e.g. 5"
                  className={css.input}
                />
              </div>
            )}
            {meta?.window && (
              <div className={css.ruleModalBox}>
                <label htmlFor="alert-window-minutes" className={css.label}>
                  Window (minutes)
                </label>
                <input
                  id="alert-window-minutes"
                  value={windowMin}
                  onChange={(e) => setWindowMin(e.target.value)}
                  type="number"
                  min="1"
                  className={css.input}
                />
              </div>
            )}
          </div>
        )}

        <div className={css.ruleModalRow}>
          <div className={css.ruleModalBox}>
            <label htmlFor="alert-environment-filter-optio" className={css.label}>
              Environment filter (optional)
            </label>
            <input
              id="alert-environment-filter-optio"
              value={meta?.platform ? "" : environmentFilter}
              disabled={meta?.platform}
              maxLength={LIMITS.name}
              onChange={(e) => setEnvironmentFilter(e.target.value)}
              className={`mono ${css.input}`}
              placeholder="prod"
            />
          </div>
          <div className={css.ruleModalBox}>
            <label htmlFor="alert-cooldown-minutes" className={css.label}>
              Cooldown (minutes)
            </label>
            <input
              id="alert-cooldown-minutes"
              value={cooldownMin}
              onChange={(e) => setCooldownMin(e.target.value)}
              type="number"
              min="0"
              className={css.input}
            />
          </div>
        </div>

        <div id="alert-channels" className={css.label}>
          Channels
        </div>
        <div
          role="group"
          aria-labelledby="alert-channels"
          className={css.ruleModalBox2}
          style={{ padding: channels.length ? 4 : 12 }}
        >
          {channels.length === 0 ? (
            <span className={css.ruleModalText2}>No channels yet — add one first.</span>
          ) : (
            channels.map((c) => (
              <label key={c.id} className={css.ruleModalLabel}>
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
          <div className={css.channelModalBox2}>
            <ProblemBanner error={error} />
          </div>
        )}

        <div className={css.channelModalRow2}>
          <button type="button" onClick={onClose} className={`btn ${css.channelModalCancel}`}>
            Cancel
          </button>
          <button
            type="submit"
            className={`btn btn-primary ${css.channelModalButton2}`}
            disabled={!name.trim() || pending}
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
