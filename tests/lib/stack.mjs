// Shared by tests/e2e and tests/load: a throwaway Metriquee stack in its own compose project,
// a Query API client with the operator's session, and small polling/check helpers.

import { execFileSync } from "node:child_process";
import { randomBytes } from "node:crypto";
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

export const repo = resolve(dirname(fileURLToPath(import.meta.url)), "../..");
export const main = resolve(repo, "..");
export const infra = join(repo, "infrastructure");

export const log = (msg) => console.log(`[${process.env.TEST_NAME ?? "test"}] ${msg}`);
export const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

export function sh(cmd, args, opts = {}) {
  log(`$ ${cmd} ${args.join(" ")}`);
  return execFileSync(cmd, args, { stdio: opts.capture ? "pipe" : "inherit", encoding: "utf8", ...opts });
}

// The memory settings install.sh writes for each resource profile (see instructions/05-deployment.md).
export const PROFILES = {
  small: {
    ES_HEAP: "512m",
    ES_MEM_LIMIT: "1280m",
    MONGO_CACHE_GB: "0.25",
    MONGO_MEM_LIMIT: "768m",
    RABBITMQ_MEM_LIMIT: "384m",
    RABBITMQ_WATERMARK: "200MiB",
    INGEST_MEM_LIMIT: "256m",
    WORKER_MEM_LIMIT: "384m",
    QUERY_MEM_LIMIT: "384m",
    DASHBOARD_MEM_LIMIT: "64m",
  },
  medium: {},
  large: {
    ES_HEAP: "3g",
    ES_MEM_LIMIT: "5g",
    MONGO_CACHE_GB: "2.5",
    MONGO_MEM_LIMIT: "4g",
    RABBITMQ_MEM_LIMIT: "1g",
    RABBITMQ_WATERMARK: "600MiB",
    INGEST_MEM_LIMIT: "512m",
    WORKER_MEM_LIMIT: "1g",
    QUERY_MEM_LIMIT: "1g",
    DASHBOARD_MEM_LIMIT: "128m",
  },
};

// A stack in compose project `project`, built from source unless METRIQUEE_IMAGE_NAMESPACE names
// published images. The stack uses fixed container names, so no other Metriquee stack may run.
export class Stack {
  constructor({ project, port, profile = "small", settings = {} }) {
    this.project = project;
    this.port = port;
    this.prebuilt = !!process.env.METRIQUEE_IMAGE_NAMESPACE;
    this.work = mkdtempSync(join(tmpdir(), `${project}-`));
    this.envFile = join(this.work, "stack.env");
    this.network = `${project}_metriquee-net`;

    const example = readFileSync(join(infra, ".env.example"), "utf8")
      .split(/\r?\n/)
      .filter((l) => l && !l.startsWith("#") && l.includes("="));
    const secret = () => randomBytes(18).toString("hex");
    this.values = {
      ...Object.fromEntries(example.map((l) => [l.slice(0, l.indexOf("=")), l.slice(l.indexOf("=") + 1)])),
      MONGO_PASSWORD: secret(),
      RABBITMQ_PASSWORD: secret(),
      ELASTIC_PASSWORD: secret(),
      ES_WRITER_PASSWORD: secret(),
      ES_READER_PASSWORD: secret(),
      KIBANA_PASSWORD: secret(),
      MONGO_EXPRESS_PASSWORD: secret(),
      SECRETS_ENCRYPTION_KEY: randomBytes(32).toString("hex"),
      METRIQUEE_PORT: String(port),
      ...PROFILES[profile],
      ...(this.prebuilt
        ? {
            METRIQUEE_IMAGE_NAMESPACE: process.env.METRIQUEE_IMAGE_NAMESPACE,
            METRIQUEE_VERSION: process.env.METRIQUEE_VERSION ?? "latest",
          }
        : {}),
      ...settings,
    };
    this.save();
  }

  set(values) {
    Object.assign(this.values, values);
    this.save();
  }

  save() {
    writeFileSync(
      this.envFile,
      Object.entries(this.values)
        .map(([k, v]) => `${k}=${v}`)
        .join("\n") + "\n",
    );
  }

  compose(...args) {
    return [
      "compose",
      "-p",
      this.project,
      "--project-directory",
      infra,
      "--env-file",
      this.envFile,
      "-f",
      join(infra, "docker-compose.yml"),
      ...(this.prebuilt ? [] : ["-f", join(infra, "docker-compose.build.yml")]),
      ...args,
    ];
  }

  up() {
    sh("docker", this.compose("up", "-d", ...(this.prebuilt ? [] : ["--build"]), "--wait", "--wait-timeout", "600"));
  }

  logs(...services) {
    try {
      sh("docker", this.compose("logs", "--tail", "80", ...services));
    } catch {
      /* best-effort */
    }
  }

  // Containers of this project: name, state, restart count and whether the kernel killed it for memory.
  containers() {
    const ids = sh("docker", ["ps", "-aq", "--filter", `label=com.docker.compose.project=${this.project}`], {
      capture: true,
    })
      .split(/\s+/)
      .filter(Boolean);
    if (!ids.length) return [];
    return JSON.parse(sh("docker", ["inspect", ...ids], { capture: true })).map((c) => ({
      name: c.Name.replace(/^\//, ""),
      status: c.State.Status,
      oomKilled: c.State.OOMKilled,
      restarts: c.RestartCount,
    }));
  }

  down(keep) {
    if (keep) {
      log(`stack left running: http://localhost:${this.port}, env file ${this.envFile}`);
      return;
    }
    sh("docker", this.compose("down", "-v"));
    rmSync(this.work, { recursive: true, force: true });
  }
}

// The Query API as the signed-in operator.
export class Api {
  constructor(port) {
    this.base = `http://localhost:${port}/api`;
    this.cookie = "";
  }

  async call(method, path, body) {
    const res = await fetch(`${this.base}${path}`, {
      method,
      headers: { "content-type": "application/json", ...(this.cookie ? { cookie: this.cookie } : {}) },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    const setCookie = res.headers.get("set-cookie");
    if (setCookie) this.cookie = setCookie.split(";")[0];
    const text = await res.text();
    if (!res.ok) throw new Error(`${method} ${path} → ${res.status} ${text.slice(0, 300)}`);
    return text ? JSON.parse(text) : null;
  }

  get = (path) => this.call("GET", path);
  post = (path, body) => this.call("POST", path, body);
  put = (path, body) => this.call("PUT", path, body);

  // The first operator account (the stack is new) and an app; returns the app with its ingest key.
  async setup(appName) {
    await this.post("/auth/register", { email: "test@example.com", password: "test-password-123" });
    const app = await this.post("/apps", { name: appName, env: "test" });
    return { ...app, key: new URL(app.connectionString).username };
  }
}

// from/to covering the last half hour and the next minute.
export function recentWindow() {
  const now = Date.now();
  return `from=${new Date(now - 30 * 60_000).toISOString()}&to=${new Date(now + 60_000).toISOString()}`;
}

// Polls until `probe` returns a truthy value (returned) or the time is up (then undefined).
export async function eventually(probe, seconds = 120) {
  for (const end = Date.now() + seconds * 1000; Date.now() < end; await sleep(2000)) {
    try {
      const value = await probe();
      if (value) return value;
    } catch (e) {
      if (process.env.TEST_DEBUG) log(`(retrying) ${e.message}`);
    }
  }
  return undefined;
}

export class Checks {
  failures = [];

  check(ok, what, detail = "") {
    if (ok) log(`ok   ${what}`);
    else {
      log(`FAIL ${what}${detail ? `: ${detail}` : ""}`);
      this.failures.push(what);
    }
  }
}
