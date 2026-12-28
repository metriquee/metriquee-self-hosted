#!/usr/bin/env node
// End-to-end test of the whole platform with the sample apps, metriquee-sample (.NET) and metriquee-sample-node:
//
//   stack up (own compose project) → operator account → app + webhook channel + alert rule
//   → the sample API sends telemetry through the real SDK → traffic with known counts
//   → the Query API must show exact request counts per route, masked bodies and exception groups,
//     and the alert must reach the sample's webhook
//   → the same with the Node.js sample as a second app (node-sample.mjs).
//
// Needs Docker, Node 20+ and the main folder layout:
//   <main>/metriquee-self-hosted   (this repo)
//   <main>/metriquee-netcore       (the SDK, packed into the sample image)
//   <main>/metriquee-sample
//   <main>/metriquee-node          (the Node.js SDK, built into its sample's image)
//   <main>/metriquee-sample-node
//
//   node tests/e2e/run.mjs           build the images from source and run
//   node tests/e2e/run.mjs --keep    leave the stacks running afterwards (to look around)
//
// Environment: E2E_PORT (18480), E2E_SAMPLE_PORT (15080), E2E_SAMPLE_NODE_PORT (15081). With
// METRIQUEE_IMAGE_NAMESPACE (and METRIQUEE_VERSION) set, those platform images are used instead of a source build. The stack uses
// fixed container names, so another Metriquee stack on the machine must be stopped first.

process.env.TEST_NAME = "e2e";

import { join } from "node:path";
import { NodeSample } from "./node-sample.mjs";
import { Api, Checks, Stack, eventually, log, main, recentWindow, sh } from "../lib/stack.mjs";

const keep = process.argv.includes("--keep");
const port = Number(process.env.E2E_PORT ?? 18480);
const samplePort = Number(process.env.E2E_SAMPLE_PORT ?? 15080);
const sample = `http://localhost:${samplePort}`;
const sampleDir = join(main, "metriquee-sample");

const stack = new Stack({ project: "metriquee-e2e", port, profile: "small" });
stack.set({ METRIQUEE_NETWORK: stack.network, SAMPLE_API_PORT: String(samplePort) });
const nodeSample = new NodeSample(stack, Number(process.env.E2E_SAMPLE_NODE_PORT ?? 15081));
const sampleCompose = (...args) => [
  "compose",
  "-p",
  "metriquee-e2e-sample",
  "--project-directory",
  sampleDir,
  "--env-file",
  stack.envFile,
  ...args,
];
const checks = new Checks();
const check = (...args) => checks.check(...args);

async function hit(method, path, body) {
  const res = await fetch(`${sample}${path}`, {
    method,
    headers: body ? { "content-type": "application/json" } : {},
    body: body ? JSON.stringify(body) : undefined,
  });
  await res.arrayBuffer();
  return res.status;
}

async function run() {
  stack.up();

  // ---- operator, app, alerting
  const api = new Api(port);
  const app = await api.setup("sample-e2e");
  log(`app ${app.appId} registered`);
  stack.set({ METRIQUEE_API_KEY: app.key });

  const channel = await api.post("/alerts/channels", {
    type: "webhook",
    name: "sample webhook",
    enabled: true,
    config: { url: "http://metriquee-sample-api:8080/webhooks/alerts" },
  });
  await api.post(`/apps/${app.appId}/alerts/rules`, {
    appId: app.appId,
    name: "new exception",
    enabled: true,
    conditionType: "new-exception-issue",
    severity: "critical",
    channelIds: [channel.id],
  });

  // ---- the sample, sending to the stack's ingest API
  sh("docker", sampleCompose("up", "-d", "--build", "--wait", "--wait-timeout", "300"));
  check(!!(await eventually(async () => (await hit("GET", "/")) === 200, 60)), "sample API is up");

  // ---- traffic with known counts
  const rounds = 10;
  for (let i = 1; i <= rounds; i++) {
    await hit("GET", "/api/orders");
    await hit("GET", `/api/orders/${i}`);
    await hit("POST", "/api/orders", { customer: `Customer ${i}`, amount: 10 * i, cardNumber: "4111111111111111" });
    await hit("POST", "/api/auth/login", { email: "dev@example.com", password: "letmein" });
    await hit("GET", "/api/demo/error");
    if (i % 2 === 0) await hit("GET", "/api/demo/nested-error");
    // IMetriquee: user + tag on every checkout, a handled exception on the declined (odd) ones.
    await hit("POST", "/api/demo/checkout", {
      userId: `u-${i}`,
      email: `user${i}@example.com`,
      tenant: "acme",
      amount: i % 2 ? 5000 : 10,
    });
  }
  log(`sent ${rounds * 6 + rounds / 2} requests`);

  // ---- what the platform shows
  const endpoint = (list, method, route) => list.find((e) => e.method === method && e.route === route);
  const endpoints = await eventually(async () => {
    const list = await api.get(`/apps/${app.appId}/endpoints?${recentWindow()}`);
    const errors = endpoint(list, "GET", "/api/demo/error");
    const nested = endpoint(list, "GET", "/api/demo/nested-error");
    return errors?.count === rounds && nested?.count === rounds / 2 ? list : null;
  });
  check(!!endpoints, "every request arrived");
  if (endpoints) {
    const routes = endpoints.map((e) => `${e.method} ${e.route} ×${e.count}`).join(", ");
    check(endpoint(endpoints, "GET", "/api/orders/{id}")?.count === rounds, "requests group by route template", routes);
    check(endpoint(endpoints, "GET", "/api/orders")?.count === rounds, "GET /api/orders counted once each", routes);
    check(endpoint(endpoints, "POST", "/api/orders")?.count === rounds, "POST /api/orders counted once each", routes);
    check(endpoint(endpoints, "GET", "/api/demo/error")?.statusClasses["5xx"] === rounds, "unhandled exceptions are 5xx");
    check(!endpoints.some((e) => /\/api\/orders\/\d/.test(e.route)), "no per-id routes", routes);
  }

  const firstBody = async (route, method) => {
    const page = await api.get(
      `/apps/${app.appId}/http?${recentWindow()}&route=${encodeURIComponent(route)}&method=${method}`,
    );
    return page.items[0] && (await api.get(`/apps/${app.appId}/http/${page.items[0].id}`)).requestBody;
  };
  const login = await firstBody("/api/auth/login", "POST");
  check(!!login && !login.includes("letmein") && login.includes("***"), "the password is masked", login);
  const order = await firstBody("/api/orders", "POST");
  check(!!order && !order.includes("4111111111111111") && order.includes("***"), "the card number is masked", order);

  const groups = await eventually(async () => {
    const page = await api.get(`/apps/${app.appId}/exceptions?${recentWindow()}`);
    return page.items.length >= 3 ? page.items : null;
  });
  const invalidOp = groups?.find((g) => g.type === "System.InvalidOperationException");
  const nested = groups?.find((g) => g.type === "System.ApplicationException");
  check(invalidOp?.count === rounds, "one group per exception, with every occurrence", JSON.stringify(invalidOp));
  check(nested?.count === rounds / 2, "the nested exception has its own group");
  if (nested) {
    const detail = await api.get(`/apps/${app.appId}/exceptions/${nested.groupId}?${recentWindow()}`);
    check(detail.occurrences[0]?.innerException?.type === "System.FormatException", "the inner exception is kept");
  }

  // 3.1 IMetriquee: the handled exception carries the request's user and tags; requests filter by them.
  const declined = groups?.find((g) => g.type.endsWith("PaymentDeclinedException"));
  check(declined?.count === rounds / 2, "CaptureException sends handled exceptions", JSON.stringify(declined));
  if (declined) {
    const occ = (await api.get(`/apps/${app.appId}/exceptions/${declined.groupId}?${recentWindow()}`)).occurrences[0];
    check(
      occ?.handled === true && occ.user?.id?.startsWith("u-") && occ.tags?.tenant === "acme" && occ.tags?.provider === "sample-pay",
      "a captured exception has its user, request tag and own tag",
      JSON.stringify(occ),
    );
  }
  const tagged = await api.get(`/apps/${app.appId}/http?${recentWindow()}&tag=tenant:acme`);
  check(tagged.items.length === rounds, "requests filter by tag", tagged.items.length);
  const byUser = await api.get(`/apps/${app.appId}/http?${recentWindow()}&user=user3@example.com`);
  check(byUser.items.length === 1 && byUser.items[0].statusCode === 422, "requests filter by user");

  // 3.3 OpenTelemetry: the SDK's spans arrive over OTLP and join the trace of the request's HTTP events.
  check((await hit("GET", "/api/demo/chain")) === 200, "the chained request succeeds");
  const traceOf = async (route, method, minSpans) =>
    eventually(async () => {
      const page = await api.get(
        `/apps/${app.appId}/http?${recentWindow()}&route=${encodeURIComponent(route)}&method=${method}`,
      );
      const traceId = page.items[0]?.traceId;
      if (!traceId) return null;
      const trace = await api.get(`/apps/${app.appId}/traces/${traceId}`).catch(() => null);
      return trace && trace.spans.length >= minSpans ? trace : null;
    }, 90);
  const chain = await traceOf("/api/demo/chain", "GET", 5);
  check(!!chain, "OpenTelemetry spans arrive over OTLP", JSON.stringify(chain?.spans?.map((s) => s.name)));
  if (chain) {
    const root = chain.spans.find((s) => s.kind === "server" && s.parentSpanId === null);
    const calls = chain.spans.filter((s) => s.kind === "client" && s.parentSpanId === root?.spanId);
    const served = chain.spans.filter((s) => s.kind === "server" && calls.some((c) => c.spanId === s.parentSpanId));
    check(root?.name === "GET /api/demo/chain", "the request is the root span", root?.name);
    check(calls.length === 2 && served.length === 2, "HttpClient calls propagate traceparent to the called requests",
      JSON.stringify(chain.spans.map((s) => [s.kind, s.name, s.parentSpanId])));
    check(chain.httpEvents.length === 3, "the trace joins the three requests' HTTP events", chain.httpEvents.length);
    check(chain.spans.every((s) => s.service === "metriquee-sample-api" && s.host === "sample-api-docker"),
      "spans carry the service name and host", JSON.stringify(chain.spans[0]));
  }
  const checkout = await traceOf("/api/demo/checkout", "POST", 2);
  const charge = checkout?.spans.find((s) => s.name === "charge card");
  check(!!charge && checkout.spans.some((s) => s.spanId === charge.parentSpanId && s.kind === "server"),
    "the app's own ActivitySource span sits under its request", JSON.stringify(checkout?.spans));

  const received = await eventually(async () => {
    const payloads = await (await fetch(`${sample}/webhooks/alerts`)).json();
    return payloads.find((p) => p.includes("InvalidOperationException"));
  }, 90);
  check(!!received, "the new-exception alert reached the webhook");
  const history = await api.get(`/apps/${app.appId}/alerts/history?${recentWindow()}`);
  check(
    history.items.some((h) => h.deliveries.some((d) => d.success)),
    "the alert history shows the delivery",
    JSON.stringify(history.items[0]?.deliveries),
  );

  await nodeSample.run(api, check);

  // The platform watching itself: System status and System logs (the operator is the superadmin).
  const status = await eventually(async () => {
    const s = await api.get("/system/status");
    return s.services.every((svc) => svc.status === "ok") && s.host.now ? s : null;
  }, 90);
  check(!!status, "System status shows every service operational and host readings", JSON.stringify(status));
  if (status) {
    check(
      [status.mongo, status.elasticsearch, status.rabbitMq].every((d) => d.status === "ok"),
      "System status shows MongoDB, Elasticsearch and RabbitMQ ok",
      JSON.stringify(status.problems),
    );
    const worker = status.services.find((svc) => svc.name === "worker-service").instances[0];
    check(!!worker.version && !!worker.lastProcessedAt, "a worker reports its version and last batch");
  }
  const systemLogs = await api.get(`/system/logs?${recentWindow()}&service=worker-service`);
  check(systemLogs.items.length > 0, "System logs hold the worker's own log entries");
}

let exitCode = 0;
try {
  await run();
  if (checks.failures.length) {
    log(`${checks.failures.length} check(s) failed`);
    exitCode = 1;
  } else log("all checks passed");
} catch (e) {
  log(`error: ${e.stack ?? e}`);
  exitCode = 1;
}

if (exitCode !== 0) {
  // Every container, storage included: a dependency that never became healthy is the usual cause.
  stack.logs();
  for (const logs of [() => sh("docker", sampleCompose("logs", "--tail", "80")), () => nodeSample.compose("logs", "--tail", "80")]) {
    try {
      logs();
    } catch {
      /* best-effort */
    }
  }
}
if (!keep) {
  for (const down of [() => sh("docker", sampleCompose("down", "-v")), () => nodeSample.compose("down", "-v")]) {
    try {
      down();
    } catch {
      /* not started */
    }
  }
}
stack.down(keep);
process.exit(exitCode);
