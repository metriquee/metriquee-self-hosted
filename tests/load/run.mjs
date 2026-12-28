#!/usr/bin/env node
// Load test of a resource profile: starts a stack with that profile's memory limits, sends SDK-shaped
// batches with k6 (tests/load/ingest.js, run in the grafana/k6 image on the stack's network), then checks:
//
//   - k6's thresholds: under 1% failed batches, p95 under 500 ms, no dropped iterations;
//   - the worker stores every accepted http event within DRAIN_SECONDS of the end;
//   - no container was killed for memory or restarted.
//
//   node tests/load/run.mjs                 small profile, 20 batches/s × 50 events for 2 minutes
//   LOAD_PROFILE=medium LOAD_RATE=60 node tests/load/run.mjs
//   node tests/load/run.mjs --keep          leave the stack running afterwards
//
// Environment: LOAD_PROFILE (small), LOAD_RATE (20), LOAD_DURATION (2m), LOAD_EVENTS (50),
// DRAIN_SECONDS (180), LOAD_PORT (18490). Needs Docker and Node 20+; not part of the per-PR CI
// (the nightly load workflow runs it).

process.env.TEST_NAME = "load";

import { readFileSync } from "node:fs";
import { join } from "node:path";
import { Api, Checks, Stack, eventually, log, repo, sh } from "../lib/stack.mjs";

const keep = process.argv.includes("--keep");
const profile = process.env.LOAD_PROFILE ?? "small";
const rate = Number(process.env.LOAD_RATE ?? 20);
const duration = process.env.LOAD_DURATION ?? "2m";
const events = Number(process.env.LOAD_EVENTS ?? 50);
const drainSeconds = Number(process.env.DRAIN_SECONDS ?? 180);
const port = Number(process.env.LOAD_PORT ?? 18490);

const stack = new Stack({
  project: "metriquee-load",
  port,
  profile,
  // The per-key limit protects a real install from one noisy app; here one key carries the whole load.
  settings: { INGEST_RATE_LIMIT_PER_SECOND: String(rate * 3) },
});
// The k6 image runs as its own user, and on Linux that user can't write the summary into the work folder: it
// belongs to us and is closed to others because it holds the stack's secrets. Docker Desktop has no such limit.
const asCurrentUser = process.getuid ? ["--user", `${process.getuid()}:${process.getgid()}`] : [];
const checks = new Checks();
let exitCode = 0;

try {
  stack.up();
  const api = new Api(port);
  const app = await api.setup("load-test");
  const startedAt = new Date(Date.now() - 60_000).toISOString();

  log(`profile ${profile}: ${rate} batches/s × ${events} http events for ${duration}`);
  let k6Failed = false;
  try {
    sh("docker", [
      "run",
      "--rm",
      ...asCurrentUser,
      "--network",
      stack.network,
      "-v",
      `${join(repo, "tests", "load")}:/scripts`,
      "-v",
      `${stack.work}:/out`,
      "-e",
      "BASE_URL=http://metriquee-dashboard:8080",
      "-e",
      `API_KEY=${app.key}`,
      "-e",
      `RATE=${rate}`,
      "-e",
      `DURATION=${duration}`,
      "-e",
      `EVENTS=${events}`,
      "-e",
      "SUMMARY_FILE=/out/summary.json",
      "grafana/k6:2.4.0",
      "run",
      "--quiet",
      "/scripts/ingest.js",
    ]);
  } catch {
    k6Failed = true;
  }
  checks.check(!k6Failed, "k6 thresholds (failures < 1%, p95 < 500 ms, no dropped iterations)");

  const summary = JSON.parse(readFileSync(join(stack.work, "summary.json"), "utf8"));
  const accepted = summary.metrics.http_events_accepted?.values.count ?? 0;

  const sentAt = Date.now();
  const stored = await eventually(async () => {
    const to = new Date(Date.now() + 60_000).toISOString();
    const overview = await api.get(`/apps/${app.appId}/overview?from=${startedAt}&to=${to}`);
    const count = overview.http?.count ?? 0;
    if (process.env.TEST_DEBUG) log(`stored ${count}/${accepted}`);
    return count >= accepted ? count : null;
  }, drainSeconds);
  checks.check(
    !!stored && stored === accepted,
    `every accepted event stored (drained in ${((Date.now() - sentAt) / 1000).toFixed(0)} s)`,
    `stored ${stored}, accepted ${accepted}`,
  );

  for (const c of stack.containers()) {
    checks.check(!c.oomKilled && c.restarts === 0, `${c.name}: not killed for memory, no restarts`, JSON.stringify(c));
  }
  sh("docker", ["stats", "--no-stream", "--format", "table {{.Name}}\t{{.MemUsage}}\t{{.MemPerc}}\t{{.CPUPerc}}"]);

  if (checks.failures.length) {
    log(`${checks.failures.length} check(s) failed`);
    exitCode = 1;
  } else log(`profile ${profile} holds ${rate * events} http events/s`);
} catch (e) {
  log(`error: ${e.stack ?? e}`);
  exitCode = 1;
}

if (exitCode !== 0) stack.logs("ingest-api", "worker-service", "rabbitmq");
stack.down(keep);
process.exit(exitCode);
