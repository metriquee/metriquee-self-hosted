// Records the short product-tour videos for the website (metriquee-site, landing page).
//
//   node capture/record.mjs --out <folder> [--only overview,errors] [--theme light|dark]
//
// Same setup as capture.mjs: Vite with vite.capture.config.ts (the real app, fixture-backed
// API) and headless Chrome over the DevTools Protocol. Each tour step is a short scripted
// scene: a drawn cursor moves, hovers charts, clicks rows and types, while Chrome streams
// frames (Page.startScreencast). The frames are encoded with ffmpeg into
//   <out>/<step>-<theme>.mp4   H.264, 2560x1600 source scaled to 2048x1280, no audio
//   <out>/<step>-<theme>.jpg   the first frame, used as the poster
// ffmpeg runs from PATH when it is installed, else in Docker (linuxserver/ffmpeg).
//
// No npm dependencies, like capture.mjs.

import { spawn, spawnSync } from "node:child_process";
import { existsSync } from "node:fs";
import { mkdir, mkdtemp, rm, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

const HERE = dirname(fileURLToPath(import.meta.url));
const FRONT = resolve(HERE, "..");

const args = Object.fromEntries(
  process.argv
    .slice(2)
    .join(" ")
    .split("--")
    .filter(Boolean)
    .map((a) => {
      const [k, ...v] = a.trim().split(" ");
      return [k, v.join(" ")];
    }),
);
if (!args.out) {
  console.error("usage: node capture/record.mjs --out <folder> [--only a,b] [--theme light|dark]");
  process.exit(2);
}
const OUT_DIR = resolve(process.cwd(), args.out);
const ONLY = args.only ? new Set(args.only.split(",")) : null;
const THEMES = args.theme ? [args.theme] : ["light", "dark"];

const PORT = 5398;
const CDP_PORT = 9398;
const ORIGIN = `http://127.0.0.1:${PORT}`;
// 1280x800 CSS pixels: the dashboard reads larger in the site's frame than at 1440x900.
const VIEWPORT = { width: 1280, height: 800, scale: 2 };
const FPS = 30;

// Must match the ids in fixtures.ts.
const APP = "payments-api";
const EVENT = "01JQ7X9M4KDR2VNPQZ3T8YB6WA";
const GROUP = "npgsql-timeout-payments-insert";

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

/* ------------------------------------------------------------------ scenes */
// Each scene starts on `path` (loaded before recording starts) and runs `play(s)`.
// Keep every scene 7–10 seconds: the site loops them.
const SCENES = [
  {
    name: "overview",
    path: `/apps/${APP}/overview`,
    async play(s) {
      await s.wait(600);
      // .u-over 0 and 1 are the KPI sparklines; 2 is Requests, 3 is Latency.
      await s.moveTo({ chart: 2, fx: 0.04, fy: 0.5 }, 900);
      await s.sweep({ chart: 2 }, 0.04, 0.96, 3200);
      await s.moveTo({ chart: 3, fx: 0.08, fy: 0.45 }, 900);
      await s.sweep({ chart: 3 }, 0.08, 0.92, 2400);
      await s.wait(500);
    },
  },
  {
    name: "errors",
    path: `/apps/${APP}/exceptions`,
    async play(s) {
      await s.wait(500);
      await s.moveTo({ selector: "button.row-hover", index: 0, fx: 0.3 }, 1000);
      await s.wait(350);
      await s.click();
      await s.wait(1100);
      await s.moveTo({ text: "Resolve" }, 1000);
      await s.wait(700);
      await s.moveTo({ text: "Ignore" }, 600);
      await s.wait(500);
      await s.moveTo({ point: [760, 560] }, 700);
      await s.scroll(360, 1100);
      await s.wait(700);
    },
  },
  {
    name: "logs",
    path: `/apps/${APP}/search`,
    async play(s) {
      await s.wait(500);
      await s.moveTo({ selector: 'input[placeholder^="Search messages"]', fx: 0.2 }, 1000);
      await s.click();
      await s.wait(250);
      await s.type("timeout", 120);
      await s.wait(1300);
      await s.moveTo({ point: [760, 470] }, 900);
      await s.wait(500);
      await s.scroll(300, 1200);
      await s.wait(1100);
    },
  },
  {
    name: "traces",
    path: `/apps/${APP}/requests?req=${EVENT}`,
    async play(s) {
      await s.wait(600);
      await s.moveTo({ text: "TraceId", partial: true, fx: 0.5 }, 1100);
      await s.wait(300);
      await s.click();
      await s.wait(1200);
      await s.moveTo({ point: [560, 300] }, 900);
      await s.moveTo({ point: [860, 330] }, 1300);
      await s.moveTo({ point: [900, 390] }, 900);
      await s.wait(1100);
    },
  },
  {
    name: "uptime",
    path: `/apps/${APP}/uptime`,
    async play(s) {
      await s.wait(500);
      await s.moveTo({ selector: "button.row-hover[aria-expanded]", index: 0, fx: 0.3 }, 1000);
      await s.click();
      await s.wait(900);
      await s.moveTo({ chart: 0, fx: 0.06, fy: 0.5 }, 800);
      await s.sweep({ chart: 0 }, 0.06, 0.94, 2600);
      await s.moveTo({ text: "SLOs", in: "nav" }, 1000);
      await s.click();
      await s.wait(1300);
    },
  },
  {
    name: "alerts",
    path: "/alerts",
    async play(s) {
      await s.wait(500);
      await s.moveTo({ text: "Test", index: 0 }, 1000);
      await s.wait(500);
      await s.moveTo({ text: "Add rule" }, 1000);
      await s.click();
      await s.wait(900);
      await s.moveTo({ label: "Condition" }, 1000);
      await s.wait(600);
      await s.moveTo({ label: "Threshold (%)" }, 700);
      await s.wait(500);
      await s.moveTo({ label: "Cooldown (minutes)" }, 700);
      await s.wait(1000);
    },
  },
  {
    name: "team",
    path: "/system/audit",
    async play(s) {
      await s.wait(600);
      await s.moveTo({ point: [700, 300] }, 900);
      await s.moveTo({ point: [700, 420] }, 900);
      await s.moveTo({ point: [700, 540] }, 900);
      await s.wait(300);
      await s.moveTo({ text: "Settings", in: "nav" }, 1000);
      await s.click();
      await s.wait(700);
      await s.moveTo({ point: [700, 460] }, 700);
      await s.scroll(560, 1400);
      await s.wait(1200);
    },
  },
  {
    // Not a dashboard page: capture/ai-chat.html, a plain chat window where an assistant answers
    // from Metriquee over MCP (fixture data only).
    name: "ai",
    path: "/capture/ai-chat.html",
    // The empty chat says nothing: the poster is the finished answer.
    poster: "last",
    async play(s) {
      await s.wait(500);
      await s.moveTo({ selector: "#q", fx: 0.2 }, 900);
      await s.click();
      await s.wait(200);
      await s.type("What broke in payments-api today?", 55);
      await s.wait(250);
      await s.moveTo({ selector: "button[type=submit]" }, 600);
      await s.click();
      await s.moveTo({ point: [1080, 560] }, 1200);
      await s.until("window.__chat.done");
      await s.wait(1600);
    },
  },
];

/* --------------------------------------------------------------- the cursor */
// A drawn cursor: headless Chrome draws none. Injected on every document.
const CURSOR_SCRIPT = `
(() => {
  const install = () => {
    if (document.getElementById('__rec_cursor')) return;
    const c = document.createElement('div');
    c.id = '__rec_cursor';
    c.innerHTML = '<svg width="22" height="22" viewBox="0 0 22 22"><path d="M3 2l14 8.2-6.1 1.4L8 18z" fill="#111" stroke="#fff" stroke-width="1.6" stroke-linejoin="round"/></svg>';
    c.style.cssText = 'position:fixed;left:0;top:0;z-index:2147483647;pointer-events:none;transform:translate(-100px,-100px);filter:drop-shadow(0 1px 2px rgba(0,0,0,.35))';
    const r = document.createElement('div');
    r.id = '__rec_ripple';
    r.style.cssText = 'position:fixed;left:0;top:0;width:34px;height:34px;margin:-17px 0 0 -17px;border-radius:50%;z-index:2147483646;pointer-events:none;background:rgba(43,130,240,.35);opacity:0;transform:scale(.3)';
    document.documentElement.append(r, c);
  };
  window.__rec = {
    at(x, y) { install(); document.getElementById('__rec_cursor').style.transform = 'translate(' + (x - 3) + 'px,' + (y - 2) + 'px)'; },
    ripple(x, y) {
      install();
      const r = document.getElementById('__rec_ripple');
      r.style.left = x + 'px'; r.style.top = y + 'px';
      r.animate([{ opacity: .9, transform: 'scale(.3)' }, { opacity: 0, transform: 'scale(1.4)' }], { duration: 450, easing: 'ease-out' });
    },
  };
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', install); else install();
})();
`;

/* ------------------------------------------------------------------ CDP */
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
        msg.error ? p.reject(new Error(`${msg.error.message}`)) : p.resolve(msg.result);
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

  on(event, fn) {
    this.#listeners.set(event, [...(this.#listeners.get(event) ?? []), fn]);
    return () =>
      this.#listeners.set(
        event,
        (this.#listeners.get(event) ?? []).filter((f) => f !== fn),
      );
  }

  once(event) {
    return new Promise((resolve) => {
      const off = this.on(event, (p) => {
        off();
        resolve(p);
      });
    });
  }

  close() {
    this.#ws.close();
  }
}

async function evaluate(cdp, expression) {
  const { result, exceptionDetails } = await cdp.send("Runtime.evaluate", {
    expression,
    returnByValue: true,
    awaitPromise: true,
  });
  if (exceptionDetails) throw new Error(exceptionDetails.exception?.description ?? exceptionDetails.text);
  return result.value;
}

/* ---------------------------------------------------------------- the stage */
function stage(cdp) {
  let pos = { x: VIEWPORT.width / 2, y: VIEWPORT.height + 40 };
  const ease = (t) => (t < 0.5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2);

  // Resolves a target to a point in CSS pixels.
  async function locate(t) {
    if (t.point) return { x: t.point[0], y: t.point[1] };
    const spec = JSON.stringify(t);
    const p = await evaluate(
      cdp,
      `(() => {
        const t = ${spec};
        let el = null;
        if (t.chart !== undefined) el = document.querySelectorAll('.u-over')[t.chart];
        else if (t.selector) el = document.querySelectorAll(t.selector)[t.index ?? 0];
        else if (t.label) {
          const l = [...document.querySelectorAll('label')].find((l) => l.textContent.trim().startsWith(t.label));
          el = l && (l.control || l.querySelector('input,select,textarea') || l);
        } else if (t.text) {
          const scope = t.in ? document.querySelector(t.in) : document;
          const all = [...scope.querySelectorAll('a,button,[role=button],label')].filter((e) => {
            const s = e.textContent.trim().replace(/\\s+/g, ' ');
            return t.partial ? s.toLowerCase().includes(t.text.toLowerCase()) : s === t.text;
          });
          el = all[t.index ?? 0];
        }
        if (!el) return null;
        el.scrollIntoView({ block: 'nearest' });
        const r = el.getBoundingClientRect();
        return { x: r.left + r.width * (t.fx ?? 0.5), y: r.top + r.height * (t.fy ?? 0.5), w: r.width, l: r.left };
      })()`,
    );
    if (!p) throw new Error(`target not found: ${spec}`);
    return p;
  }

  async function mouse(x, y) {
    pos = { x, y };
    await cdp.send("Input.dispatchMouseEvent", { type: "mouseMoved", x, y });
    await evaluate(cdp, `window.__rec && window.__rec.at(${x}, ${y})`);
  }

  async function glide(to, ms, easing = ease) {
    const from = { ...pos };
    const steps = Math.max(1, Math.round(ms / (1000 / 60)));
    const t0 = Date.now();
    for (let i = 1; i <= steps; i++) {
      const k = easing(i / steps);
      await mouse(from.x + (to.x - from.x) * k, from.y + (to.y - from.y) * k);
      const due = t0 + (ms * i) / steps;
      const wait = due - Date.now();
      if (wait > 0) await sleep(wait);
    }
  }

  return {
    wait: sleep,
    async place(x, y) {
      await mouse(x, y);
    },
    async moveTo(target, ms) {
      await glide(await locate(target), ms);
    },
    async sweep(target, fromFx, toFx, ms) {
      const p = await locate({ ...target, fx: 0 });
      const y = pos.y;
      const a = { x: p.l + p.w * fromFx, y };
      const b = { x: p.l + p.w * toFx, y };
      if (Math.abs(pos.x - a.x) > 2) await glide(a, 300);
      await glide(b, ms, (t) => t);
    },
    async click() {
      await evaluate(cdp, `window.__rec && window.__rec.ripple(${pos.x}, ${pos.y})`);
      await cdp.send("Input.dispatchMouseEvent", {
        type: "mousePressed",
        x: pos.x,
        y: pos.y,
        button: "left",
        clickCount: 1,
      });
      await sleep(70);
      await cdp.send("Input.dispatchMouseEvent", {
        type: "mouseReleased",
        x: pos.x,
        y: pos.y,
        button: "left",
        clickCount: 1,
      });
      // A click can navigate: the new document gets a fresh cursor at the same spot.
      await sleep(60);
      await evaluate(cdp, `window.__rec && window.__rec.at(${pos.x}, ${pos.y})`).catch(() => {});
    },
    // Waits for a promise the page exposes (expression evaluated in the page).
    async until(expression) {
      await evaluate(cdp, `Promise.resolve(${expression}).then(() => true)`);
    },
    async type(text, perChar) {
      for (const ch of text) {
        await cdp.send("Input.dispatchKeyEvent", { type: "keyDown", text: ch, key: ch, unmodifiedText: ch });
        await cdp.send("Input.dispatchKeyEvent", { type: "keyUp", key: ch });
        await sleep(perChar);
      }
    },
    async scroll(dy, ms) {
      const steps = Math.max(1, Math.round(ms / (1000 / 60)));
      let done = 0;
      for (let i = 1; i <= steps; i++) {
        const target = Math.round(dy * ease(i / steps));
        const delta = target - done;
        done = target;
        if (delta)
          await cdp.send("Input.dispatchMouseEvent", {
            type: "mouseWheel",
            x: pos.x,
            y: pos.y,
            deltaX: 0,
            deltaY: delta,
          });
        await sleep(1000 / 60);
      }
    },
  };
}

/* ------------------------------------------------------------- recording */
async function recordScene(cdp, scene, theme, framesDir) {
  // Load the start page with the theme set, let it settle, park the cursor.
  const loaded = cdp.once("Page.loadEventFired");
  await cdp.send("Page.navigate", { url: ORIGIN + scene.path });
  await loaded;
  await sleep(1200);
  const guard = await evaluate(
    cdp,
    `(() => {
      const t = document.body.innerText || '';
      if (t.includes('No fixture')) return 'missing-fixture';
      if (t.includes('Something went wrong')) return 'error-banner';
      if (document.documentElement.dataset.theme !== undefined && document.documentElement.dataset.theme !== ${JSON.stringify(theme)}) return 'theme ' + document.documentElement.dataset.theme;
      return 'ok';
    })()`,
  );
  if (guard !== "ok") throw new Error(`${scene.name}/${theme}: start page rendered ${guard}`);

  const s = stage(cdp);
  await s.place(VIEWPORT.width * 0.62, VIEWPORT.height * 0.72);

  const frames = [];
  const off = cdp.on("Page.screencastFrame", async (f) => {
    frames.push({ data: f.data, t: f.metadata.timestamp });
    cdp.send("Page.screencastFrameAck", { sessionId: f.sessionId }).catch(() => {});
  });
  await cdp.send("Page.startScreencast", {
    format: "jpeg",
    quality: 94,
    maxWidth: VIEWPORT.width * VIEWPORT.scale,
    maxHeight: VIEWPORT.height * VIEWPORT.scale,
    everyNthFrame: 1,
  });
  // Nudge one frame out so the clip starts on the settled page.
  await s.place(VIEWPORT.width * 0.62 + 1, VIEWPORT.height * 0.72);
  const t0 = Date.now() / 1000;
  await scene.play(s);
  const t1 = Date.now() / 1000;
  await cdp.send("Page.stopScreencast");
  off();

  if (frames.length < 10) throw new Error(`${scene.name}/${theme}: only ${frames.length} frames`);
  // ffmpeg concat list: each frame lasts until the next one; the last one until t1.
  await rm(framesDir, { recursive: true, force: true });
  await mkdir(framesDir, { recursive: true });
  const lines = [];
  for (let i = 0; i < frames.length; i++) {
    const file = `f${String(i).padStart(5, "0")}.jpg`;
    await writeFile(join(framesDir, file), Buffer.from(frames[i].data, "base64"));
    const end = i + 1 < frames.length ? frames[i + 1].t : Math.max(t1, frames[i].t + 1 / FPS);
    const start = i === 0 ? Math.min(frames[0].t, t0) : frames[i].t;
    lines.push(`file '${file}'`, `duration ${Math.max(1 / FPS, end - start).toFixed(4)}`);
  }
  lines.push(`file 'f${String(frames.length - 1).padStart(5, "0")}.jpg'`);
  await writeFile(join(framesDir, "list.txt"), lines.join("\n") + "\n");
  return { frames: frames.length, seconds: t1 - t0 };
}

function ffmpeg(dir, ffArgs) {
  const local = spawnSync("ffmpeg", ["-version"], { stdio: "ignore" });
  const cmd = local.status === 0 ? "ffmpeg" : "docker";
  const full =
    cmd === "ffmpeg"
      ? ffArgs
      : ["run", "--rm", "-v", `${dir}:/work`, "-w", "/work", "linuxserver/ffmpeg:latest", ...ffArgs];
  const r = spawnSync(cmd, full, {
    cwd: dir,
    stdio: ["ignore", "ignore", "pipe"],
    env: { ...process.env, MSYS_NO_PATHCONV: "1" },
  });
  if (r.status !== 0) throw new Error(`ffmpeg failed: ${r.stderr?.toString().slice(-800)}`);
}

async function encode(scene, theme, framesDir, frames) {
  const base = `${scene.name}-${theme}`;
  ffmpeg(framesDir, [
    "-y",
    "-f",
    "concat",
    "-safe",
    "0",
    "-i",
    "list.txt",
    "-vf",
    `fps=${FPS},scale=2048:1280:flags=lanczos,format=yuv420p`,
    "-c:v",
    "libx264",
    "-preset",
    "slow",
    "-crf",
    "21",
    "-tune",
    "animation",
    "-movflags",
    "+faststart",
    "-an",
    `${base}.mp4`,
  ]);
  const poster = scene.poster === "last" ? `f${String(frames - 1).padStart(5, "0")}.jpg` : "f00000.jpg";
  ffmpeg(framesDir, ["-y", "-i", poster, "-vf", "scale=2048:1280:flags=lanczos", "-q:v", "3", `${base}.jpg`]);
  const { copyFile } = await import("node:fs/promises");
  await copyFile(join(framesDir, `${base}.mp4`), join(OUT_DIR, `${base}.mp4`));
  await copyFile(join(framesDir, `${base}.jpg`), join(OUT_DIR, `${base}.jpg`));
}

/* ------------------------------------------------------------------- main */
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

async function main() {
  await mkdir(OUT_DIR, { recursive: true });
  const chrome = CHROME_CANDIDATES.find((p) => existsSync(p));
  if (!chrome) throw new Error("No Chrome/Edge found; set CHROME_PATH.");
  const profile = await mkdtemp(join(tmpdir(), "mq-record-"));
  const work = await mkdtemp(join(tmpdir(), "mq-frames-"));

  const viteBin = resolve(FRONT, "node_modules/vite/bin/vite.js");
  if (!existsSync(viteBin)) throw new Error(`vite not installed at ${viteBin} — run npm ci first`);
  const vite = spawn(
    process.execPath,
    [viteBin, "--config", "vite.capture.config.ts", "--port", String(PORT), "--strictPort", "--host", "127.0.0.1"],
    { cwd: FRONT, stdio: ["ignore", "pipe", "pipe"] },
  );
  vite.stderr.on("data", (d) => process.stderr.write(`[vite] ${d}`));

  let browser;
  let cdp;
  try {
    await waitForHttp(ORIGIN, 45_000, "vite dev server");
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
        "--force-device-scale-factor=2",
        "about:blank",
      ],
      { stdio: "ignore" },
    );
    const targets = await waitForHttp(`http://127.0.0.1:${CDP_PORT}/json/list`, 30_000, "chrome devtools");
    const page = targets.find((t) => t.type === "page");
    cdp = await Cdp.connect(page.webSocketDebuggerUrl);
    await cdp.send("Page.enable");
    await cdp.send("Runtime.enable");
    await cdp.send("Emulation.setDeviceMetricsOverride", {
      width: VIEWPORT.width,
      height: VIEWPORT.height,
      deviceScaleFactor: VIEWPORT.scale,
      mobile: false,
    });
    await cdp.send("Page.addScriptToEvaluateOnNewDocument", { source: CURSOR_SCRIPT });

    for (const theme of THEMES) {
      const themeScript = await cdp.send("Page.addScriptToEvaluateOnNewDocument", {
        source: `try {
          localStorage.setItem('metriquee.theme', ${JSON.stringify(theme)});
          localStorage.setItem('metriquee.lastApp', ${JSON.stringify(APP)});
          localStorage.setItem('metriquee.range', '24h');
        } catch {}`,
      });
      for (const scene of SCENES) {
        if (ONLY && !ONLY.has(scene.name)) continue;
        const dir = join(work, `${scene.name}-${theme}`);
        const { frames, seconds } = await recordScene(cdp, scene, theme, dir);
        await encode(scene, theme, dir, frames);
        console.log(`video   : ${scene.name}-${theme}.mp4  ${seconds.toFixed(1)} s, ${frames} frames`);
      }
      await cdp.send("Page.removeScriptToEvaluateOnNewDocument", { identifier: themeScript.identifier });
    }
    console.log(`\nWrote videos to ${OUT_DIR}`);
  } finally {
    cdp?.close();
    browser?.kill();
    vite.kill();
    await rm(profile, { recursive: true, force: true }).catch(() => {});
    await rm(work, { recursive: true, force: true }).catch(() => {});
  }
}

main().catch((err) => {
  console.error(`\nrecord failed: ${err.message}`);
  process.exit(1);
});
