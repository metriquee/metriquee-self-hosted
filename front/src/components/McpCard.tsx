import { useState } from "react";
import { Link } from "react-router-dom";
import { useApps, useMcpSettings, useSaveMcpSettings } from "../lib/hooks";
import type { McpSettings, McpSettingsBody, McpTool } from "../lib/types";
import { CopyField } from "./CopyField";
import { McpConnections } from "./McpConnections";
import { Card, ProblemBanner, Skeleton } from "./ui";
import css from "./McpCard.module.css";

// Settings → AI assistants (superadmins): the MCP server, what it may show and who is connected.
export function McpCard() {
  const settings = useMcpSettings();
  return (
    <Card className={css.card}>
      <h2 className={css.title}>AI assistants (MCP)</h2>
      {settings.error ? (
        <div className={css.section}>
          <ProblemBanner error={settings.error} onRetry={() => settings.refetch()} />
        </div>
      ) : !settings.data ? (
        <div className={css.section}>
          <Skeleton height={120} />
        </div>
      ) : (
        <>
          {/* Keyed by the save time, so a save (here or elsewhere) starts the form from the stored values. */}
          <McpForm key={settings.data.updatedAt ?? "new"} current={settings.data} />
          <div className={css.section}>
            <div className={css.heading}>Connected clients</div>
            <McpConnections scope="all" empty="Nothing has connected yet." />
          </div>
          <div className={css.section}>
            <div className={css.heading}>Activity</div>
            <p className={css.text}>
              Every call an assistant makes is in the <Link to="/system/audit?action=mcp">audit log</Link>, with the
              person and the client it was made for.
            </p>
          </div>
        </>
      )}
    </Card>
  );
}

function McpForm({ current }: { current: McpSettings }) {
  const save = useSaveMcpSettings();
  const apps = useApps();
  const [form, setForm] = useState<McpSettingsBody>(() => ({
    enabled: current.enabled,
    disabledTools: current.tools.filter((t) => !t.enabled).map((t) => t.name),
    allApps: current.allApps,
    appIds: current.appIds,
    callsPerMinute: current.callsPerMinute,
    maxRows: current.maxRows,
  }));

  const set = <K extends keyof McpSettingsBody>(key: K, value: McpSettingsBody[K]) =>
    setForm((f) => ({ ...f, [key]: value }));
  const without = (list: string[], item: string) => list.filter((x) => x !== item);
  const setTools = (names: string[], on: boolean) =>
    set(
      "disabledTools",
      on ? form.disabledTools.filter((n) => !names.includes(n)) : [...new Set([...form.disabledTools, ...names])],
    );

  const readTools = current.tools.filter((t) => !t.write);
  const writeTools = current.tools.filter((t) => t.write);

  const submit = (e: React.FormEvent) => {
    e.preventDefault();
    save.mutate(form);
  };

  return (
    <form onSubmit={submit}>
      <div className={css.section}>
        <p className={css.text}>
          Lets people connect Claude, ChatGPT, Cursor and other MCP clients to this instance and ask about its
          telemetry. Each connection acts as the person who made it and never sees more than they do.
        </p>
        <label className={css.check}>
          <input type="checkbox" checked={form.enabled} onChange={(e) => set("enabled", e.target.checked)} />
          Turn on the MCP server
        </label>
        <div className={css.warning}>
          What an assistant reads here (log messages, exceptions, request details) is sent to its provider, for example
          Anthropic or OpenAI. Masked fields stay masked.
        </div>
        {current.enabled && (
          <>
            <CopyField label="MCP server URL" value={current.url} />
            <p className={css.text}>
              Steps for each assistant are on the <Link to="/connect">Connect AI</Link> page, which everyone can open.
            </p>
          </>
        )}
      </div>

      <div className={css.section}>
        <div className={css.heading}>Tools</div>
        <label className={css.check}>
          <input
            type="checkbox"
            checked={writeTools.some((t) => !form.disabledTools.includes(t.name))}
            onChange={(e) =>
              setTools(
                writeTools.map((t) => t.name),
                e.target.checked,
              )
            }
          />
          Allow tools that make changes (off: this server is read-only for everyone)
        </label>
        <div className={css.tools}>
          <ToolList title="Read" tools={readTools} disabled={form.disabledTools} onChange={setTools} />
          <ToolList title="Make changes" tools={writeTools} disabled={form.disabledTools} onChange={setTools} />
        </div>
      </div>

      <fieldset className={`${css.section} ${css.fieldset}`}>
        <legend className={css.heading}>Apps</legend>
        <label className={css.check}>
          <input type="radio" name="mcp-apps" checked={form.allApps} onChange={() => set("allApps", true)} />
          All apps, including new ones
        </label>
        <label className={css.check}>
          <input type="radio" name="mcp-apps" checked={!form.allApps} onChange={() => set("allApps", false)} />
          Only these
        </label>
        {!form.allApps && (
          <div className={css.apps}>
            {apps.data?.map((a) => (
              <label key={a.appId} className={css.check}>
                <input
                  type="checkbox"
                  checked={form.appIds.includes(a.appId)}
                  onChange={(e) =>
                    set("appIds", e.target.checked ? [...form.appIds, a.appId] : without(form.appIds, a.appId))
                  }
                />
                {a.name}
              </label>
            ))}
            {form.appIds.length === 0 && (
              <div className={css.text}>With none selected, assistants see no app at all.</div>
            )}
          </div>
        )}
      </fieldset>

      <div className={css.section}>
        <div className={css.heading}>Limits</div>
        <div className={css.limits}>
          <label className={css.limit}>
            Calls per minute, per person
            <input
              type="number"
              min={1}
              max={600}
              required
              value={form.callsPerMinute}
              onChange={(e) => set("callsPerMinute", e.target.valueAsNumber)}
              className={css.input}
            />
          </label>
          <label className={css.limit}>
            Most rows in one answer
            <input
              type="number"
              min={10}
              max={200}
              required
              value={form.maxRows}
              onChange={(e) => set("maxRows", e.target.valueAsNumber)}
              className={css.input}
            />
          </label>
        </div>

        {save.error && <ProblemBanner error={save.error} />}
        <div className={css.actions}>
          <button type="submit" className={`btn btn-primary ${css.save}`} disabled={save.isPending}>
            {save.isPending ? "Saving…" : "Save"}
          </button>
          {current.updatedAt && (
            <span className={css.changed}>
              Last changed by {current.updatedBy ?? "unknown"} on {new Date(current.updatedAt).toLocaleString()}
            </span>
          )}
        </div>
      </div>
    </form>
  );
}

function ToolList({
  title,
  tools,
  disabled,
  onChange,
}: {
  title: string;
  tools: McpTool[];
  disabled: string[];
  onChange: (names: string[], on: boolean) => void;
}) {
  return (
    <div role="group" aria-label={`${title} tools`}>
      <div className={css.toolsTitle}>{title}</div>
      {tools.map((t) => (
        <label key={t.name} className={css.tool} title={t.name}>
          <input
            type="checkbox"
            checked={!disabled.includes(t.name)}
            onChange={(e) => onChange([t.name], e.target.checked)}
          />
          {t.title}
          {t.requiredRole !== "viewer" && <span className={css.role}>{t.requiredRole}+</span>}
        </label>
      ))}
    </div>
  );
}
