// Regenerates the documentation screenshots in ../../docs/screenshots.
//
//   npm run capture
//
// Starts Vite with vite.capture.config.ts (real app, fixture-backed API), drives
// headless Chrome over the DevTools Protocol, and writes one 2880x1800 PNG per
// dashboard surface — 1440x900 CSS pixels at deviceScaleFactor 2, matching the
// framing of the original hand-captured shots.
//
// No npm dependencies: CDP is spoken over Node's global WebSocket, and Chrome is
// whatever is already installed (override with CHROME_PATH).

import { spawn } from "node:child_process";
import { existsSync } from "node:fs";
import { mkdir, mkdtemp, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const HERE = dirname(fileURLToPath(import.meta.url));
const FRONT = resolve(HERE, "..");
const OUT_DIR = resolve(FRONT, "../docs/screenshots");

const PORT = 5399;
const CDP_PORT = 9399;
const ORIGIN = `http://127.0.0.1:${PORT}`;

const VIEWPORT = { width: 1440, height: 900, scale: 2 };

// Must match the ids in fixtures.ts.
const APP = "payments-api";
const EVENT = "01JQ7X9M4KDR2VNPQZ3T8YB6WA";
const TRACE = "4f9c2a10be7d48c3915ab0e6d7f21c84";
const GROUP = "npgsql-timeout-payments-insert";

/** `settle` buys time for React Query + the chart ResizeObserver to paint. */
const SHOTS = [
  { name: "overview", path: `/apps/${APP}/overview`, settle: 900 },
  { name: "requests", path: `/apps/${APP}/requests` },
  { name: "request-detail", path: `/apps/${APP}/requests?req=${EVENT}`, settle: 700 },
  { name: "endpoints", path: `/apps/${APP}/endpoints` },
  { name: "exceptions", path: `/apps/${APP}/exceptions` },
  { name: "exception-detail", path: `/apps/${APP}/exceptions/${GROUP}`, settle: 700 },
  { name: "metrics", path: `/apps/${APP}/metrics`, settle: 900 },
  { name: "health", path: `/apps/${APP}/health`, settle: 700 },
  {
    name: "search",
    path: `/apps/${APP}/search`,
    // The free-text box is debounced at 300ms, so type, then wait it out.
    type: { selector: 'input[placeholder^="Search messages"]', text: "timeout" },
    settle: 900,
  },
  { name: "trace", path: `/apps/${APP}/traces/${TRACE}`, settle: 700 },
  { name: "logs", path: `/apps/${APP}/logs` },
  // Uptime and SLOs open their first row to show its chart.
  { name: "uptime", path: `/apps/${APP}/uptime`, click: "button.row-hover[aria-expanded]", settle: 900 },
  { name: "slos", path: `/apps/${APP}/slos`, click: "button.row-hover[aria-expanded]", settle: 900 },
  { name: "app-settings", path: `/apps/${APP}/settings` },
  { name: "alert-history", path: `/apps/${APP}/alerts/history` },
  { name: "apps", path: "/apps" },
  { name: "alerts", path: "/alerts" },
  { name: "settings", path: "/settings" },
  { name: "system-status", path: "/system", settle: 900 },
  { name: "system-logs", path: "/system/logs" },
  { name: "audit-log", path: "/system/audit" },
];

const CHROME_CANDIDATES = [
  process.env.CHROME_PATH,
  "C:/Program Files/Google/Chrome/Application/chrome.exe",
  "C:/Program Files (x86)/Google/Chrome/Application/chrome.exe",
  "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe",
  "C:/Program Files/Microsoft/Edge/Application/msedge.exe",
  "/usr/bin/google-chrome",
  "/usr/bin/chromium",
  "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
].filter(Boolean);

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

function findChrome() {
  const hit = CHROME_CANDIDATES.find((p) => existsSync(p));
  if (!hit) {
    throw new Error(`No Chrome/Edge found. Tried:\n  ${CHROME_CANDIDATES.join("\n  ")}\nSet CHROME_PATH to override.`);
  }
  return hit;
}

async function waitForHttp(url, timeoutMs, label) {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    try {
      const res = await fetch(url);
      if (res.ok) return await res.json().catch(() => null);
    } catch {
      /* not up yet */
    }
    await sleep(150);
  }
  throw new Error(`Timed out waiting for ${label} at ${url}`);
}

/** Minimal DevTools Protocol client over the global WebSocket. */
class Cdp {
  #ws;
  #next = 1;
  #pending = new Map();
  #listeners = new Map();

  static async connect(wsUrl) {
    const ws = new WebSocket(wsUrl);
    const client = new Cdp(ws);
    await new Promise((res, rej) => {
      ws.addEventListener("open", res, { once: true });
      ws.addEventListener("error", () => rej(new Error("CDP socket failed")), { once: true });
    });
    return client;
  }

  constructor(ws) {
    this.#ws = ws;
    ws.addEventListener("message", (ev) => {
      const msg = JSON.parse(ev.data);
      if (msg.id) {
        const p = this.#pending.get(msg.id);
        if (!p) return;
        this.#pending.delete(msg.id);
        msg.error ? p.reject(new Error(`${msg.error.message} (${JSON.stringify(msg.error)})`)) : p.resolve(msg.result);
      } else if (msg.method) {
        for (const fn of this.#listeners.get(msg.method) ?? []) fn(msg.params);
      }
    });
  }

  send(method, params = {}) {
    const id = this.#next++;
    this.#ws.send(JSON.stringify({ id, method, params }));
    return new Promise((resolve, reject) => this.#pending.set(id, { resolve, reject }));
  }

  once(event) {
    return new Promise((resolve) => {
      const list = this.#listeners.get(event) ?? [];
      const fn = (p) => {
        this.#listeners.set(
          event,
          (this.#listeners.get(event) ?? []).filter((f) => f !== fn),
        );
        resolve(p);
      };
      this.#listeners.set(event, [...list, fn]);
    });
  }

  close() {
    this.#ws.close();
  }
}

async function main() {
  await mkdir(OUT_DIR, { recursive: true });
  const chrome = findChrome();
  const profile = await mkdtemp(join(tmpdir(), "mq-capture-"));

  console.log(`vite    : starting on ${ORIGIN}`);
  // Spawned as a direct node child (not via the npx/.cmd shim) so that killing
  // it in the finally block actually kills it — on Windows the shim's grandchild
  // survives child.kill() and leaves the port bound for the next run.
  const viteBin = resolve(FRONT, "node_modules/vite/bin/vite.js");
  if (!existsSync(viteBin)) throw new Error(`vite not installed at ${viteBin} — run npm ci first`);
  const vite = spawn(
    process.execPath,
    [
      viteBin,
      "--config",
      "vite.capture.config.ts",
      "--port",
      String(PORT),
      "--strictPort",
      // Pinned to IPv4: Vite's default `localhost` binding resolves to ::1 first
      // on Windows, which the 127.0.0.1 readiness probe can never reach.
      "--host",
      "127.0.0.1",
    ],
    { cwd: FRONT, stdio: ["ignore", "pipe", "pipe"] },
  );
  vite.stderr.on("data", (d) => process.stderr.write(`[vite] ${d}`));

  let browser;
  let cdp;
  try {
    await waitForHttp(ORIGIN, 45_000, "vite dev server");
    console.log(`chrome  : ${chrome}`);

    browser = spawn(
      chrome,
      [
        "--headless=new",
        `--remote-debugging-port=${CDP_PORT}`,
        `--user-data-dir=${profile}`,
        `--window-size=${VIEWPORT.width},${VIEWPORT.height}`,
        "--hide-scrollbars",
        "--no-first-run",
        "--no-default-browser-check",
        "--disable-extensions",
        "--disable-background-networking",
        "about:blank",
      ],
      { stdio: "ignore" },
    );

    const targets = await waitForHttp(`http://127.0.0.1:${CDP_PORT}/json/list`, 30_000, "chrome devtools");
    const page = targets.find((t) => t.type === "page");
    if (!page) throw new Error("No page target exposed by Chrome");

    cdp = await Cdp.connect(page.webSocketDebuggerUrl);
    await cdp.send("Page.enable");
    await cdp.send("Runtime.enable");
    await cdp.send("Emulation.setDeviceMetricsOverride", {
      width: VIEWPORT.width,
      height: VIEWPORT.height,
      deviceScaleFactor: VIEWPORT.scale,
      mobile: false,
    });

    // Runs before any app code on every navigation: pins the theme and the
    // selected app, and freezes animations so runs are byte-comparable.
    await cdp.send("Page.addScriptToEvaluateOnNewDocument", {
      source: `
        try {
          localStorage.setItem('metriquee.theme', 'light');
          localStorage.setItem('metriquee.lastApp', ${JSON.stringify(APP)});
          localStorage.setItem('metriquee.range', '24h');
        } catch {}
        document.addEventListener('DOMContentLoaded', () => {
          const s = document.createElement('style');
          s.textContent = '*,*::before,*::after{animation-duration:0s !important;animation-delay:0s !important;transition-duration:0s !important;caret-color:transparent !important}';
          document.head.appendChild(s);
        });
      `,
    });

    for (const shot of SHOTS) {
      const url = ORIGIN + shot.path;
      const loaded = cdp.once("Page.loadEventFired");
      await cdp.send("Page.navigate", { url });
      await loaded;
      await sleep(shot.settle ?? 500);

      if (shot.type) {
        // Native setter + bubbling 'input' so React's onChange actually fires.
        const { result } = await cdp.send("Runtime.evaluate", {
          expression: `(() => {
            const el = document.querySelector(${JSON.stringify(shot.type.selector)});
            if (!el) return 'missing';
            const set = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value').set;
            set.call(el, ${JSON.stringify(shot.type.text)});
            el.dispatchEvent(new Event('input', { bubbles: true }));
            el.blur();
            return 'ok';
          })()`,
          returnByValue: true,
        });
        if (result.value !== "ok") throw new Error(`${shot.name}: input ${shot.type.selector} not found`);
        await sleep(shot.settle ?? 500);
      }

      if (shot.click) {
        const { result } = await cdp.send("Runtime.evaluate", {
          expression: `(() => {
            const el = document.querySelector(${JSON.stringify(shot.click)});
            if (!el) return 'missing';
            el.click();
            return 'ok';
          })()`,
          returnByValue: true,
        });
        if (result.value !== "ok") throw new Error(`${shot.name}: ${shot.click} not found`);
        await sleep(shot.settle ?? 500);
      }

      // Fail loudly rather than shipping a screenshot of an error banner, an
      // empty page, or content clipped by a horizontal overflow.
      const { result: guard } = await cdp.send("Runtime.evaluate", {
        expression: `(() => {
          const t = document.body.innerText || '';
          if (t.includes('No fixture')) return 'missing-fixture';
          if (t.includes('Something went wrong')) return 'error-banner';
          if (document.querySelector('.mq-skel')) return 'still-loading';
          const scroller = document.querySelector('main > div');
          if (scroller && scroller.scrollWidth > scroller.clientWidth + 2) {
            return 'horizontal-overflow (' + scroller.scrollWidth + ' > ' + scroller.clientWidth + ')';
          }
          return 'ok';
        })()`,
        returnByValue: true,
      });
      if (guard.value !== "ok") throw new Error(`${shot.name}: page rendered ${guard.value}`);

      const { data } = await cdp.send("Page.captureScreenshot", {
        format: "png",
        captureBeyondViewport: false,
      });
      const file = join(OUT_DIR, `${shot.name}.png`);
      await writeFile(file, Buffer.from(data, "base64"));
      console.log(`shot    : ${shot.name}.png`);
    }

    console.log(`\nWrote ${SHOTS.length} screenshots to ${OUT_DIR}`);
  } finally {
    cdp?.close();
    browser?.kill();
    vite.kill();
    await rm(profile, { recursive: true, force: true }).catch(() => {});
  }
}

main().catch((err) => {
  console.error(`\ncapture failed: ${err.message}`);
  process.exit(1);
});
