// The Node.js part of the end-to-end test: metriquee-sample-node (an Express app with @metriquee/node built
// from ../metriquee-node) sends to the same stack as an app of its own.
//
//   app + log level rule + alert rule → traffic with known counts → the Query API must show the requests,
//   exceptions, logs, metrics, health checks and traces; what is sent last must survive the container's stop.

import { execFileSync } from "node:child_process";
import { join } from "node:path";
import { eventually, log, main, recentWindow, sh } from "../lib/stack.mjs";

const CONTAINER = "metriquee-sample-node";

export class NodeSample {
  constructor(stack, port) {
    this.stack = stack;
    this.address = `http://localhost:${port}`;
    stack.set({ SAMPLE_NODE_PORT: String(port) });
  }

  // The key comes from the environment: the stack's env file holds the key of the .NET sample.
  compose(...args) {
    const dir = join(main, "metriquee-sample-node");
    const options = ["-p", "metriquee-e2e-sample-node", "--project-directory", dir, "--env-file", this.stack.envFile];
    sh("docker", ["compose", ...options, ...args], {
      env: { ...process.env, METRIQUEE_API_KEY: this.key ?? "none" },
    });
  }

  async hit(method, path, body) {
    const res = await fetch(`${this.address}${path}`, {
      method,
      headers: body ? { "content-type": "application/json" } : {},
      body: body ? JSON.stringify(body) : undefined,
    });
    await res.arrayBuffer();
    return res.status;
  }

  async run(api, check) {
    log("---- Node.js sample");
    const app = await api.post("/apps", { name: "sample-node-e2e", env: "test" });
    this.key = new URL(app.connectionString).username;
    const get = (path) => api.get(`/apps/${app.appId}${path}${path.includes("?") ? "&" : "?"}${recentWindow()}`);

    const channel = await api.post("/alerts/channels", {
      type: "webhook",
      name: "node sample webhook",
      enabled: true,
      config: { url: `http://${CONTAINER}:8080/webhooks/alerts` },
    });
    await api.post(`/apps/${app.appId}/alerts/rules`, {
      appId: app.appId,
      name: "new exception",
      enabled: true,
      conditionType: "new-exception-issue",
      severity: "critical",
      channelIds: [channel.id],
    });
    // The SDK reads the rules when it starts: "Order created" (Information) must stay out.
    await api.put(`/apps/${app.appId}/log-levels`, {
      rules: [
        { category: "", level: "Information" },
        { category: "sample", level: "Warning" },
      ],
    });

    this.compose("up", "-d", "--build", "--wait", "--wait-timeout", "300");
    check(!!(await eventually(async () => (await this.hit("GET", "/")) === 200, 60)), "node: the sample is up");

    // ---- traffic with known counts
    const rounds = 6;
    for (let i = 1; i <= rounds; i++) {
      await this.hit("GET", "/api/orders");
      await this.hit("GET", `/api/orders/${i}`);
      await this.hit("GET", `/api/orders/${1000 + i}`);
      await this.hit("POST", "/api/orders", { customer: `Customer ${i}`, amount: i, cardNumber: "4111111111111111" });
      await this.hit("POST", "/api/auth/login", { email: "dev@example.com", password: "secret-word" });
      await this.hit("GET", "/api/demo/error");
      if (i % 2 === 0) await this.hit("GET", "/api/demo/nested-error");
      await this.hit("POST", "/api/demo/checkout", {
        userId: `u-${i}`,
        email: `user${i}@example.com`,
        tenant: "acme",
        amount: i % 2 ? 5000 : 10,
      });
    }
    check((await this.hit("GET", "/api/demo/chain")) === 200, "node: the chained request succeeds");

    // ---- requests
    const find = (list, method, route) => list?.find((e) => e.method === method && e.route === route);
    const endpoints = await eventually(async () => {
      const list = await get("/endpoints");
      return find(list, "GET", "/api/demo/chain") && find(list, "GET", "/api/demo/error")?.count === rounds
        ? list
        : null;
    });
    const routes = endpoints?.map((e) => `${e.method} ${e.route} ×${e.count}`).join(", ");
    check(
      find(endpoints, "GET", "/api/orders/{id}")?.count === rounds * 2,
      "node: requests group by route template",
      routes,
    );
    // One more from the chained request.
    check(
      find(endpoints, "GET", "/api/orders")?.count === rounds + 1,
      "node: GET /api/orders counted once each",
      routes,
    );
    check(
      find(endpoints, "GET", "/api/demo/error")?.statusClasses["5xx"] === rounds,
      "node: thrown errors are 5xx",
      routes,
    );

    const firstBody = async (route) => {
      const page = await get(`/http?route=${encodeURIComponent(route)}&method=POST`);
      return page.items[0] && (await api.get(`/apps/${app.appId}/http/${page.items[0].id}`)).requestBody;
    };
    const login = await firstBody("/api/auth/login");
    check(!!login && !login.includes("secret-word") && login.includes("***"), "node: the password is masked", login);
    const order = await firstBody("/api/orders");
    check(
      !!order && !order.includes("4111111111111111") && order.includes("***"),
      "node: the card number is masked",
      order,
    );
    const byUser = await get("/http?user=user3@example.com&tag=tenant:acme");
    check(byUser.items.length === 1 && byUser.items[0].statusCode === 422, "node: requests filter by user and tag");

    // ---- exceptions: the 404s and 401s of the traffic are not among them
    const groups = await eventually(async () => {
      const { items } = await get("/exceptions");
      return items.length >= 3 && items.reduce((sum, g) => sum + g.count, 0) >= rounds * 2 ? items : null;
    });
    const summary = JSON.stringify(groups?.map((g) => [g.type, g.message, g.count]));
    const detail = async (group) => (await get(`/exceptions/${group.groupId}`)).occurrences[0];
    const byCount = (type, count) => groups?.find((g) => g.type === type && g.count === count);
    const failure = byCount("Error", rounds);
    const nested = byCount("Error", rounds / 2);
    const declined = byCount("PaymentDeclinedError", rounds / 2);
    check(groups?.length === 3 && !!failure && !!nested && !!declined, "node: one group per exception", summary);
    if (nested) check((await detail(nested))?.innerException?.type === "SyntaxError", "node: the cause is kept");
    if (declined) {
      const occ = await detail(declined);
      check(
        occ?.handled === true &&
          occ.user?.id?.startsWith("u-") &&
          occ.tags?.tenant === "acme" &&
          occ.tags?.provider === "sample-pay",
        "node: a captured error has its user, request tag and own tag",
        JSON.stringify(occ),
      );
    }

    // ---- logs, with the levels set on the platform
    const logs = await eventually(async () => {
      const { items } = await get("/logs?category=sample");
      return items.filter((l) => l.message === "Login failed").length === rounds ? items : null;
    });
    const failedLogins = logs?.filter((l) => l.message === "Login failed");
    check(
      !!failedLogins && failedLogins.every((l) => l.level === "Warning" && l.traceId),
      "node: pino logs arrive, linked to their request",
      JSON.stringify(logs),
    );
    check(!!logs && !logs.some((l) => l.message === "Order created"), "node: the platform's log levels apply");

    // ---- metrics and health
    const series = await eventually(async () => {
      const { series } = await get("/metrics?series=cpu,memory,eventloop");
      return ["cpu", "memory", "eventLoopDelay"].every((name) => series[name]?.some((p) => p.v != null))
        ? series
        : null;
    }, 60);
    check(!!series, "node: process and event loop metrics arrive");
    const health = await eventually(async () => {
      const { current } = await get("/health");
      return current?.entries["order-store"] && current.entries["flaky-dependency"] ? current : null;
    }, 60);
    check(
      health?.entries["order-store"].status === "Healthy",
      "node: the health checks arrive",
      JSON.stringify(health),
    );

    // ---- traces
    const traceOf = (route, method, spans) =>
      eventually(async () => {
        const page = await get(`/http?route=${encodeURIComponent(route)}&method=${method}`);
        const trace = await api.get(`/apps/${app.appId}/traces/${page.items[0].traceId}`);
        return trace.spans.length >= spans ? trace : null;
      }, 90);
    const chain = await traceOf("/api/demo/chain", "GET", 5);
    const root = chain?.spans.find((s) => s.kind === "server" && s.parentSpanId === null);
    const calls = chain?.spans.filter((s) => s.kind === "client" && s.parentSpanId === root?.spanId);
    const served = chain?.spans.filter((s) => s.kind === "server" && calls.some((c) => c.spanId === s.parentSpanId));
    check(
      calls?.length === 2 && served.length === 2 && chain.httpEvents.length === 3,
      "node: fetch calls join the trace",
      JSON.stringify(chain?.spans.map((s) => [s.kind, s.name, s.parentSpanId])),
    );
    check(
      root?.service === "metriquee-sample-node" && root.host === "sample-node-docker",
      "node: spans carry the service name and host",
      JSON.stringify(root),
    );
    const checkout = await traceOf("/api/demo/checkout", "POST", 2);
    const charge = checkout?.spans.find((s) => s.name === "charge card");
    check(
      !!charge && checkout.spans.some((s) => s.spanId === charge.parentSpanId && s.kind === "server"),
      "node: the app's own span sits under its request",
      JSON.stringify(checkout?.spans),
    );

    // ---- alert
    const alert = await eventually(async () => {
      const payloads = await (await fetch(`${this.address}/webhooks/alerts`)).json();
      return payloads.some((p) => JSON.stringify(p).includes("Sample failure"));
    }, 90);
    check(!!alert, "node: the new-exception alert reached the webhook");

    // ---- the last request is sent although the container stops right after it
    await this.hit("GET", "/api/demo/big");
    this.compose("stop");
    const state = execFileSync("docker", ["inspect", "-f", "{{.State.ExitCode}}", CONTAINER], { encoding: "utf8" });
    check(state.trim() === "0", "node: the sample ends by itself when it is stopped", `exit code ${state.trim()}`);
    check(
      !!(await eventually(async () => find(await get("/endpoints"), "GET", "/api/demo/big"), 60)),
      "node: the last request before the stop arrives",
    );
  }
}
