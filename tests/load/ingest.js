// k6 load test of the ingest path: SDK-shaped batches posted to /ingest/api/logs at a fixed rate.
// Run by tests/load/run.mjs, which starts a stack, creates the app key and checks that the worker
// stored every accepted event. To run it alone against any stack:
//
//   k6 run -e BASE_URL=http://localhost:8380 -e API_KEY=<ingest key> tests/load/ingest.js
//
// Settings (all optional): RATE batches per second (20), DURATION (2m), EVENTS http events per batch (50).
// Every batch also carries one exception, one metrics sample and five log lines, like a busy app.

import http from "k6/http";
import { check } from "k6";
import { Counter } from "k6/metrics";

const BASE_URL = __ENV.BASE_URL ?? "http://localhost:8380";
const API_KEY = __ENV.API_KEY;
const RATE = Number(__ENV.RATE ?? 20);
const DURATION = __ENV.DURATION ?? "2m";
const EVENTS = Number(__ENV.EVENTS ?? 50);
const SUMMARY_FILE = __ENV.SUMMARY_FILE;

export const httpEventsAccepted = new Counter("http_events_accepted");

export const options = {
  scenarios: {
    ingest: {
      executor: "constant-arrival-rate",
      rate: RATE,
      timeUnit: "1s",
      duration: DURATION,
      preAllocatedVUs: Math.max(10, RATE),
      maxVUs: RATE * 5,
    },
  },
  thresholds: {
    // Everything accepted (a 503 under memory pressure would show here), and quickly.
    http_req_failed: ["rate<0.01"],
    "http_req_duration{expected_response:true}": ["p(95)<500"],
    dropped_iterations: ["count<1"],
  },
  summaryTrendStats: ["avg", "p(50)", "p(95)", "p(99)", "max"],
};

const ROUTES = [
  ["GET", "/api/orders"],
  ["GET", "/api/orders/{id}"],
  ["POST", "/api/orders"],
  ["POST", "/api/auth/login"],
  ["GET", "/api/demo/slow"],
];

function uuid() {
  const h = () =>
    Math.floor(Math.random() * 0x10000)
      .toString(16)
      .padStart(4, "0");
  return `${h()}${h()}-${h()}-4${h().slice(1)}-a${h().slice(1)}-${h()}${h()}${h()}`;
}

function batch() {
  const now = new Date().toISOString();
  const traceId = uuid().replace(/-/g, "");
  const httpEvents = [];
  for (let i = 0; i < EVENTS; i++) {
    const [method, route] = ROUTES[i % ROUTES.length];
    const status = i % 20 === 0 ? 500 : i % 7 === 0 ? 404 : 200;
    httpEvents.push({
      id: uuid(),
      timestamp: now,
      path: route.replace("{id}", String(i)),
      route,
      method,
      statusCode: status,
      durationMs: Math.round(Math.random() * 3000) / 10,
      headers: { "user-agent": ["k6"], accept: ["application/json"] },
      requestSizeBytes: 120,
      responseSizeBytes: 800,
      requestBody: method === "POST" ? '{"customer":"Load test","amount":42,"password":"***"}' : null,
      responseBody: '{"id":1,"customer":"Load test","amount":42}',
      traceId,
    });
  }
  return {
    flushedAt: now,
    environment: "load",
    release: "k6",
    host: "k6",
    batchId: uuid(),
    httpEvents,
    exceptionEvents: [
      {
        id: uuid(),
        timestamp: now,
        type: "System.InvalidOperationException",
        message: "Load test failure",
        stackTrace: "   at Sample.Orders.Create() in /src/Orders.cs:line 42",
        traceId,
        path: "/api/orders",
        route: "/api/orders",
        method: "POST",
      },
    ],
    metricsEvents: [{ id: uuid(), timestamp: now, cpuProcessPercent: 12.5, workingSetBytes: 150000000 }],
    healthEvents: [],
    logEvents: Array.from({ length: 5 }, (_, i) => ({
      id: uuid(),
      timestamp: now,
      level: i === 4 ? "Warning" : "Information",
      category: "Sample.Orders",
      message: `Order ${i} processed`,
      traceId,
    })),
  };
}

export function setup() {
  if (!API_KEY) throw new Error("Set API_KEY to an ingest key (Register app in the dashboard).");
}

export default function () {
  const res = http.post(`${BASE_URL}/ingest/api/logs`, JSON.stringify(batch()), {
    headers: { "content-type": "application/json", "x-api-key": API_KEY },
    tags: { name: "batch" },
  });
  if (check(res, { "batch accepted (202)": (r) => r.status === 202 })) httpEventsAccepted.add(EVENTS);
}

// A short report on stdout, and the raw numbers as JSON for run.mjs when SUMMARY_FILE is set.
export function handleSummary(data) {
  const m = data.metrics;
  const ms = (v) => (v == null ? "-" : `${v.toFixed(1)} ms`);
  const d = m.http_req_duration?.values ?? {};
  const lines = [
    `batches sent      ${m.http_reqs?.values.count ?? 0} (${(m.http_reqs?.values.rate ?? 0).toFixed(1)}/s)`,
    `failed            ${((m.http_req_failed?.values.rate ?? 0) * 100).toFixed(2)}%`,
    `http events       ${m.http_events_accepted?.values.count ?? 0} accepted`,
    `batch latency     p50 ${ms(d["p(50)"])}  p95 ${ms(d["p(95)"])}  p99 ${ms(d["p(99)"])}  max ${ms(d.max)}`,
    `dropped iters     ${m.dropped_iterations?.values.count ?? 0}`,
    ...Object.entries(data.metrics)
      .flatMap(([name, metric]) =>
        Object.entries(metric.thresholds ?? {}).map(([t, r]) => `threshold ${r.ok ? "ok  " : "FAIL"} ${name} ${t}`),
      ),
  ];
  const out = { stdout: lines.join("\n") + "\n" };
  if (SUMMARY_FILE) out[SUMMARY_FILE] = JSON.stringify(data, null, 2);
  return out;
}
