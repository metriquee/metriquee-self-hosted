// Connecting AI assistants over MCP: ready-made setup per assistant, and carrying a waiting
// consent request across a sign-in.

export const CONSENT_PATH = "/connect/authorize";
const PENDING_KEY = "mq.pendingConsent";
const PENDING_FOR_MS = 10 * 60_000;

// Remembers the consent page's address while the person signs in: single sign-on leaves the
// dashboard and comes back to "/".
export function rememberConsent(location: Location = window.location, storage: Storage = sessionStorage): void {
  if (location.pathname !== CONSENT_PATH) return;
  storage.setItem(PENDING_KEY, JSON.stringify({ search: location.search, at: Date.now() }));
}

export function pendingConsent(storage: Storage = sessionStorage): string | null {
  try {
    const saved = JSON.parse(storage.getItem(PENDING_KEY) ?? "null") as { search: string; at: number } | null;
    return saved && Date.now() - saved.at < PENDING_FOR_MS ? CONSENT_PATH + saved.search : null;
  } catch {
    return null;
  }
}

export function forgetConsent(storage: Storage = sessionStorage): void {
  storage.removeItem(PENDING_KEY);
}

export interface Assistant {
  key: string;
  name: string;
  cloud: boolean; // connects from the provider's servers, not from this computer
  steps: string[];
  snippet?: { label: string; code: string };
  tokenSnippet?: { label: string; code: string }; // the same with an API token, without a browser
}

const TOKEN = "YOUR_API_TOKEN";

function cursorConfig(url: string, headers?: Record<string, string>): string {
  return JSON.stringify({ mcpServers: { metriquee: { url, ...(headers && { headers }) } } }, null, 2);
}

export function assistants(url: string): Assistant[] {
  return [
    {
      key: "claude",
      name: "Claude",
      cloud: true,
      steps: [
        "In Claude, open Settings → Connectors. On Team and Enterprise plans an owner does this in Organization settings → Connectors.",
        "Choose Add, then the custom connector option (type Web).",
        "Name it Metriquee, paste the URL above and add it. Keep the detected sign-in option.",
        "Press Connect, sign in to Metriquee and choose what Claude may do.",
      ],
    },
    {
      key: "chatgpt",
      name: "ChatGPT",
      cloud: true,
      steps: [
        "In ChatGPT on the web, open Plugins, press + and choose Add custom MCP server. In a managed workspace an admin may have to allow this first.",
        "Name it Metriquee and paste the URL above under Connection.",
        "Choose OAuth as the authentication, accept the warning and create it.",
        "Sign in to Metriquee when asked and choose what ChatGPT may do.",
      ],
    },
    {
      key: "cursor",
      name: "Cursor",
      cloud: false,
      steps: [
        "Add this to ~/.cursor/mcp.json, or to .cursor/mcp.json in a project.",
        "Open Cursor's MCP settings and sign in next to metriquee.",
        "Choose in the browser what Cursor may do.",
      ],
      snippet: { label: "mcp.json", code: cursorConfig(url) },
      tokenSnippet: { label: "mcp.json", code: cursorConfig(url, { Authorization: `Bearer ${TOKEN}` }) },
    },
    {
      key: "claude-code",
      name: "Claude Code",
      cloud: false,
      steps: [
        "Run this command in a terminal.",
        "In Claude Code, type /mcp, choose metriquee and authenticate.",
        "Choose in the browser what Claude Code may do.",
      ],
      snippet: { label: "Command", code: `claude mcp add --transport http metriquee ${url}` },
      tokenSnippet: {
        label: "Command",
        code: `claude mcp add --transport http metriquee ${url} --header "Authorization: Bearer ${TOKEN}"`,
      },
    },
  ];
}

// Whether the assistants' own servers could reach this address at all: https, and not a name or
// address that only exists on a private network.
export function reachableFromInternet(url: string): boolean {
  let host: string;
  try {
    const parsed = new URL(url);
    if (parsed.protocol !== "https:") return false;
    host = parsed.hostname;
  } catch {
    return false;
  }
  if (host.startsWith("[")) return !/^\[(::1\]|f[cd]|fe[89ab])/i.test(host);
  if (!host.includes(".") || /\.(local|localhost|internal|lan|home|test)$/i.test(host)) return false;
  return !/^(10\.|127\.|192\.168\.|169\.254\.|172\.(1[6-9]|2\d|3[01])\.)/.test(host);
}
