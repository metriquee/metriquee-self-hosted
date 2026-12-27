// Deterministic demo dataset for documentation screenshots.
//
// This is NOT test data and it is NOT shipped in the app bundle — it exists so
// `npm run capture` can render every dashboard surface in a realistic, populated
// state without a live Query API behind it. Shapes mirror src/lib/types.ts
// exactly; if the API contract changes, this file has to change with it.
//
// Everything is seeded from a fixed PRNG and anchored to a single `NOW`, so two
// runs produce byte-identical charts and identical relative timestamps.

import type {
  AlertChannel,
  Span,
  McpConnection,
  McpSettings,
  SsoSettings,
  AlertHistoryEntry,
  AlertRule,
  AppRetention,
  AppSummary,
  DimensionsResponse,
  EndpointAggregate,
  ExceptionGroup,
  ExceptionGroupDetail,
  HealthResponse,
  HttpDetail,
  HttpListItem,
  HttpSeriesResponse,
  LogEntry,
  LogLevelsConfig,
  MetricsResponse,
  OverviewResponse,
  Paged,
  Retention,
  SearchHit,
  SeriesPoint,
  StorageResponse,
  SystemLogEntry,
  SystemStatus,
  TraceResponse,
  UptimeCheck,
  UptimeHistory,
  Slo,
  AuditEntry,
} from "../src/lib/types";

// ---------------------------------------------------------------- utilities

/** mulberry32 — small, fast, seedable PRNG so screenshots are reproducible. */
function makeRng(seed: number): () => number {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const NOW = Date.now();
const iso = (msAgo: number) => new Date(NOW - msAgo).toISOString();
const MIN = 60_000;
const HOUR = 60 * MIN;
const pick = <T>(rng: () => number, xs: readonly T[]): T => xs[Math.floor(rng() * xs.length)];

export const PRIMARY_APP = "payments-api";

/** A wandering series with a daily-ish shape, clamped to [min,max]. */
function wander(
  seed: number,
  count: number,
  opts: { start: number; min: number; max: number; drift: number; spikeAt?: number; spike?: number },
): number[] {
  const rng = makeRng(seed);
  const out: number[] = [];
  let v = opts.start;
  for (let i = 0; i < count; i++) {
    const wave = Math.sin((i / count) * Math.PI * 2) * opts.drift * 0.6;
    v += (rng() - 0.5) * opts.drift + wave * 0.15;
    if (opts.spikeAt !== undefined && i === opts.spikeAt) v += opts.spike ?? 0;
    v = Math.min(opts.max, Math.max(opts.min, v));
    out.push(Number(v.toFixed(2)));
  }
  return out;
}

/** Turn raw values into the API's {t,v} series over the last `spanMs`. */
function series(values: number[], spanMs: number): SeriesPoint[] {
  const step = spanMs / values.length;
  return values.map((v, i) => ({ t: iso(spanMs - i * step), v }));
}

// ---------------------------------------------------------------- catalogue

const ROUTES = [
  { method: "POST", route: "/api/v1/payments" },
  { method: "GET", route: "/api/v1/payments/{id}" },
  { method: "POST", route: "/api/v1/refunds" },
  { method: "GET", route: "/api/v1/customers/{id}/methods" },
  { method: "POST", route: "/api/v1/webhooks/stripe" },
  { method: "GET", route: "/api/v1/balance" },
  { method: "POST", route: "/api/v1/payouts" },
  { method: "GET", route: "/api/v1/mandates" },
] as const;

const ENVIRONMENTS = ["production", "staging"];
const RELEASES = ["2026.8.1", "2026.7.4"];

const TRACE_CHARS = "0123456789abcdef";
function traceId(rng: () => number): string {
  let s = "";
  for (let i = 0; i < 32; i++) s += TRACE_CHARS[Math.floor(rng() * 16)];
  return s;
}

export const FEATURED_TRACE = "4f9c2a10be7d48c3915ab0e6d7f21c84";
export const FEATURED_EVENT = "01JQ7X9M4KDR2VNPQZ3T8YB6WA";
export const FEATURED_GROUP = "npgsql-timeout-payments-insert";

// ---------------------------------------------------------------- apps

export const apps: AppSummary[] = [
  {
    appId: PRIMARY_APP,
    name: "payments-api",
    env: "prod",
    createdAt: iso(1000 * 60 * 60 * 24 * 40),
    lastSeenAt: iso(9_000),
    currentHealth: "Healthy",
    status: "active",
    deleteJob: null,
  },
  {
    appId: "checkout-web",
    name: "checkout-web",
    env: "prod",
    createdAt: iso(1000 * 60 * 60 * 24 * 40),
    lastSeenAt: iso(41_000),
    currentHealth: "Degraded",
    status: "active",
    deleteJob: null,
  },
  {
    appId: "notifications-worker",
    name: "notifications-worker",
    env: "prod",
    createdAt: iso(1000 * 60 * 60 * 24 * 40),
    lastSeenAt: iso(126_000),
    currentHealth: "Healthy",
    status: "active",
    deleteJob: null,
  },
  {
    appId: "legacy-billing",
    name: "legacy-billing",
    env: "prod",
    createdAt: iso(1000 * 60 * 60 * 24 * 40),
    lastSeenAt: iso(1000 * 60 * 60 * 30),
    currentHealth: null,
    status: "active",
    deleteJob: null,
  },
];

export const dimensions: DimensionsResponse = {
  environments: ENVIRONMENTS,
  releases: RELEASES,
};

// ---------------------------------------------------------------- overview

export const overview: OverviewResponse = {
  appId: PRIMARY_APP,
  from: iso(1000 * 60 * 60 * 24),
  to: iso(0),
  http: {
    count: 1_284_663,
    rpsLastMinute: 16.4,
    rpsPeak: 31.2,
    // Fractions, not percentages — OverviewPage multiplies by 100. (Endpoint
    // aggregates below use `clientErrorPct`/`serverErrorPct`, which really are percents.)
    // 5_395 / 1_284_663 = 0.42%, 39_226 / 1_284_663 = 3.05%.
    errorRate5xx: 0.0042,
    errorRate4xx: 0.0305,
    latencyMs: { p50: 38, p95: 128, p99: 412 },
    statusClasses: { "1xx": 0, "2xx": 1_231_902, "3xx": 8_140, "4xx": 39_226, "5xx": 5_395 },
  },
  health: { status: "Healthy", asOf: iso(24_000) },
  resources: {
    cpuPercentAvg: 34.2,
    cpuPercentMax: 71.8,
    workingSetBytesAvg: 1.82 * 1024 * 1024 * 1024,
    workingSetBytesMax: 2.31 * 1024 * 1024 * 1024,
  },
};

// ---------------------------------------------------------------- metrics

const DAY = 1000 * 60 * 60 * 24;
const N = 48; // 24h at a 30m step

export const metrics: MetricsResponse = {
  step: "30m",
  series: {
    cpu: series(wander(101, N, { start: 32, min: 8, max: 82, drift: 9, spikeAt: 31, spike: 24 }), DAY),
    memory: series(
      wander(202, N, { start: 1.82, min: 1.1, max: 2.4, drift: 0.12 }).map((g) => Math.round(g * 1024 * 1024 * 1024)),
      DAY,
    ),
    rps: series(wander(303, N, { start: 14.8, min: 2.5, max: 31, drift: 3.4 }), DAY),
    gcGen0: series(wander(404, N, { start: 142, min: 40, max: 260, drift: 26 }).map(Math.round), DAY),
    gcGen1: series(wander(505, N, { start: 38, min: 8, max: 90, drift: 9 }).map(Math.round), DAY),
    gcGen2: series(wander(606, N, { start: 4, min: 0, max: 14, drift: 1.6 }).map(Math.round), DAY),
    threadpoolAvailableWorker: series(wander(707, N, { start: 48, min: 12, max: 64, drift: 6 }).map(Math.round), DAY),
    threadpoolAvailableIo: series(wander(808, N, { start: 58, min: 30, max: 64, drift: 4 }).map(Math.round), DAY),
  },
};

/** Requests per 30 min with latency percentiles; two quiet buckets show the "no data" gap. */
export const httpSeries: HttpSeriesResponse = {
  step: "30m",
  points: wander(909, N, { start: 26_000, min: 9_000, max: 55_000, drift: 5_000 }).map((count, i) => {
    const quiet = i === 9 || i === 10;
    const p50 = 30 + (i % 7) * 2.5;
    return {
      t: iso(DAY - i * (DAY / N)),
      count: quiet ? 0 : Math.round(count),
      errors4xx: quiet ? 0 : Math.round(count * 0.012),
      errors5xx: quiet ? 0 : Math.round(count * (i === 31 ? 0.03 : 0.004)),
      p50: quiet ? null : p50,
      p95: quiet ? null : p50 * 3.4,
      p99: quiet ? null : p50 * (i === 31 ? 14 : 9.5),
    };
  }),
};

// ---------------------------------------------------------------- http

/** Status codes a given verb can plausibly return — a GET never yields 201. */
function statusFor(rng: () => number, method: string): number {
  const r = rng();
  if (r > 0.968) return method === "GET" ? pick(rng, [500, 503] as const) : pick(rng, [500, 502, 503] as const);
  if (r > 0.9) {
    return method === "GET" ? pick(rng, [401, 404, 404] as const) : pick(rng, [400, 409, 422] as const);
  }
  if (method === "GET") return r > 0.87 ? 304 : 200;
  return pick(rng, [200, 201, 201, 204] as const);
}

/**
 * The story the screenshots tell: one payment capture times out against
 * Postgres. It is row 0 of the request log, the subject of the request-detail
 * drawer, the head of the featured trace, and the newest occurrence of the
 * featured exception group — so those four screens agree with each other.
 */
const FEATURED_REQUEST: HttpListItem = {
  id: FEATURED_EVENT,
  timestamp: iso(1000 * 60 * 4),
  path: "/api/v1/payments",
  route: "/api/v1/payments",
  method: "POST",
  statusCode: 500,
  durationMs: 5_012,
  traceId: FEATURED_TRACE,
  environment: "production",
  release: "2026.8.1",
};

function makeHttpList(count: number): HttpListItem[] {
  const rng = makeRng(1337);
  const out: HttpListItem[] = [FEATURED_REQUEST];
  for (let i = 1; i < count; i++) {
    const route = pick(rng, ROUTES);
    const status = statusFor(rng, route.method);
    // 5xx responses skew slow; everything else clusters near p50.
    const duration = status >= 500 ? 900 + rng() * 2600 : 12 + rng() * rng() * 640;
    out.push({
      id: `01JQ7X${(900000 + i).toString(36).toUpperCase()}DR2VNPQZ3T8Y`,
      timestamp: iso(i * 7_400 + Math.floor(rng() * 3_000)),
      path: route.route.replace("{id}", `cus_${Math.floor(rng() * 1e6).toString(36)}`),
      route: route.route,
      method: route.method,
      statusCode: status,
      durationMs: Number(duration.toFixed(1)),
      traceId: traceId(rng),
      environment: rng() > 0.18 ? "production" : "staging",
      release: rng() > 0.25 ? "2026.8.1" : "2026.7.4",
    });
  }
  return out;
}

export const httpList: HttpListItem[] = makeHttpList(50);

export const httpDetail: HttpDetail = {
  ...FEATURED_REQUEST,
  host: "payments-api-7d9f4b6c8-x2mkq",
  requestSizeBytes: 412,
  responseSizeBytes: 274,
  requestBodyStatus: "full",
  responseBodyStatus: "full",
  requestContentType: "application/json",
  responseContentType: "application/json",
  headers: {
    "content-type": ["application/json; charset=utf-8"],
    accept: ["application/json"],
    authorization: ["***"],
    "x-api-key": ["***"],
    "user-agent": ["Metriquee.NetCore/1.4.2 (.NET 9.0.1; linux-x64)"],
    "x-request-id": ["req_9f2ca104be7d"],
    "x-forwarded-for": ["10.42.7.19"],
    "idempotency-key": ["idem_4f9c2a10be7d48c3"],
  },
  requestBody: JSON.stringify(
    {
      amount: 4999,
      currency: "EUR",
      customerId: "cus_9F2CA104",
      paymentMethod: { type: "card", token: "***" },
      metadata: { orderId: "ord_88213", channel: "web" },
    },
    null,
    2,
  ),
  responseBody: JSON.stringify(
    {
      type: "https://httpstatuses.io/500",
      title: "An unexpected error occurred while capturing the payment.",
      status: 500,
      traceId: FEATURED_TRACE,
    },
    null,
    2,
  ),
};

// ---------------------------------------------------------------- endpoints

export const endpoints: EndpointAggregate[] = [
  {
    method: "POST",
    route: "/api/v1/payments",
    count: 418_204,
    clientErrorPct: 3.24,
    serverErrorPct: 0.61,
    activeRps: 4.84,
    avgResponseBytes: 412,
    latencyMs: { p50: 41, p95: 143, p99: 487 },
    statusClasses: { "1xx": 0, "2xx": 402_119, "3xx": 0, "4xx": 13_534, "5xx": 2_551 },
  },
  {
    method: "GET",
    route: "/api/v1/payments/{id}",
    count: 361_882,
    clientErrorPct: 0.28,
    serverErrorPct: 0.08,
    activeRps: 4.19,
    avgResponseBytes: 1840,
    latencyMs: { p50: 12, p95: 38, p99: 96 },
    statusClasses: { "1xx": 0, "2xx": 356_402, "3xx": 4_180, "4xx": 1_010, "5xx": 290 },
  },
  {
    method: "POST",
    route: "/api/v1/webhooks/stripe",
    count: 184_226,
    clientErrorPct: 2.46,
    serverErrorPct: 1.94,
    activeRps: 2.13,
    avgResponseBytes: 96,
    latencyMs: { p50: 88, p95: 402, p99: 1_284 },
    statusClasses: { "1xx": 0, "2xx": 176_118, "3xx": 0, "4xx": 4_534, "5xx": 3_574 },
  },
  {
    method: "GET",
    route: "/api/v1/customers/{id}/methods",
    count: 121_744,
    clientErrorPct: 0,
    serverErrorPct: 0.03,
    activeRps: 1.41,
    avgResponseBytes: 2210,
    latencyMs: { p50: 18, p95: 54, p99: 121 },
    statusClasses: { "1xx": 0, "2xx": 120_982, "3xx": 720, "4xx": 6, "5xx": 36 },
  },
  {
    method: "POST",
    route: "/api/v1/refunds",
    count: 96_318,
    clientErrorPct: 2.07,
    serverErrorPct: 0.44,
    activeRps: 1.11,
    avgResponseBytes: 388,
    latencyMs: { p50: 62, p95: 198, p99: 640 },
    statusClasses: { "1xx": 0, "2xx": 93_902, "3xx": 0, "4xx": 1_992, "5xx": 424 },
  },
  {
    method: "GET",
    route: "/api/v1/balance",
    count: 58_431,
    clientErrorPct: 0,
    serverErrorPct: 0.01,
    activeRps: 0.67,
    avgResponseBytes: 154,
    latencyMs: { p50: 9, p95: 24, p99: 61 },
    statusClasses: { "1xx": 0, "2xx": 58_402, "3xx": 21, "4xx": 2, "5xx": 6 },
  },
  {
    method: "POST",
    route: "/api/v1/payouts",
    count: 27_904,
    clientErrorPct: 1.08,
    serverErrorPct: 2.81,
    activeRps: 0.32,
    avgResponseBytes: 604,
    latencyMs: { p50: 214, p95: 892, p99: 2_410 },
    statusClasses: { "1xx": 0, "2xx": 26_820, "3xx": 0, "4xx": 300, "5xx": 784 },
  },
  {
    method: "GET",
    route: "/api/v1/mandates",
    count: 15_954,
    clientErrorPct: 0,
    serverErrorPct: 0.11,
    activeRps: 0.18,
    avgResponseBytes: 8920,
    latencyMs: { p50: 22, p95: 71, p99: 154 },
    statusClasses: { "1xx": 0, "2xx": 15_920, "3xx": 16, "4xx": 0, "5xx": 18 },
  },
];

// ---------------------------------------------------------------- exceptions

const NPGSQL_STACK = `   at Npgsql.NpgsqlConnector.<ReadMessage>g__ReadMessageLong|218_0(NpgsqlConnector connector, Boolean async)
   at Npgsql.NpgsqlDataReader.NextResult(Boolean async, Boolean isConsumeOnly, CancellationToken cancellationToken)
   at Npgsql.NpgsqlCommand.ExecuteReader(Boolean async, CommandBehavior behavior, CancellationToken cancellationToken)
   at Metriquee.Payments.Data.PaymentRepository.InsertAsync(Payment payment, CancellationToken ct) in /src/Payments/Data/PaymentRepository.cs:line 88
   at Metriquee.Payments.Services.PaymentService.CaptureAsync(CaptureRequest request, CancellationToken ct) in /src/Payments/Services/PaymentService.cs:line 214
   at Metriquee.Payments.Api.PaymentsController.Create(CreatePaymentRequest body, CancellationToken ct) in /src/Payments/Api/PaymentsController.cs:line 61
   at Microsoft.AspNetCore.Mvc.Infrastructure.ActionMethodExecutor.TaskOfIActionResultExecutor.Execute(ActionContext actionContext, IActionResultTypeMapper mapper, ObjectMethodExecutor executor, Object controller, Object[] arguments)`;

export const exceptionGroups: ExceptionGroup[] = [
  {
    groupId: FEATURED_GROUP,
    type: "Npgsql.NpgsqlException",
    message: "Exception while reading from stream: Timeout during reading attempt",
    count: 1_284,
    firstSeen: iso(1000 * 60 * 60 * 19),
    lastSeen: iso(1000 * 60 * 4),
    affectedEndpoints: [
      { method: "POST", route: "/api/v1/payments" },
      { method: "POST", route: "/api/v1/payouts" },
    ],
    status: "open",
    assigneeEmail: "operator@example.com",
    linkedIssueUrl: "https://github.com/acme/payments-api/issues/2184",
  },
  {
    groupId: "httprequest-stripe-connect-refused",
    type: "System.Net.Http.HttpRequestException",
    message: "Connection refused (api.stripe.com:443)",
    count: 612,
    firstSeen: iso(1000 * 60 * 60 * 14),
    lastSeen: iso(1000 * 60 * 22),
    affectedEndpoints: [{ method: "POST", route: "/api/v1/webhooks/stripe" }],
    status: "regressed",
    regressedInRelease: "2026.8.1",
  },
  {
    groupId: "nullref-mandate-projection",
    type: "System.NullReferenceException",
    message: "Object reference not set to an instance of an object.",
    count: 341,
    firstSeen: iso(1000 * 60 * 60 * 22),
    lastSeen: iso(1000 * 60 * 61),
    affectedEndpoints: [{ method: "GET", route: "/api/v1/mandates" }],
    status: "open",
  },
  {
    groupId: "insufficient-funds-payout",
    type: "Metriquee.Payments.InsufficientFundsException",
    message: "Insufficient funds for payout 88213 (balance 41.02 EUR, requested 250.00 EUR)",
    count: 208,
    firstSeen: iso(1000 * 60 * 60 * 20),
    lastSeen: iso(1000 * 60 * 96),
    affectedEndpoints: [{ method: "POST", route: "/api/v1/payouts" }],
    status: "ignored",
    ignoredUntil: iso(-1000 * 60 * 60 * 72),
  },
  {
    groupId: "json-invalid-control-char",
    type: "System.Text.Json.JsonException",
    message: "'0x1F' is an invalid character within a JSON string.",
    count: 96,
    firstSeen: iso(1000 * 60 * 60 * 23),
    lastSeen: iso(1000 * 60 * 148),
    affectedEndpoints: [{ method: "POST", route: "/api/v1/webhooks/stripe" }],
    status: "resolved",
    resolvedInRelease: "2026.8.1",
  },
  {
    groupId: "taskcanceled-balance-upstream",
    type: "System.Threading.Tasks.TaskCanceledException",
    message: "The operation was canceled because it exceeded the configured 5s timeout.",
    count: 74,
    firstSeen: iso(1000 * 60 * 60 * 12),
    lastSeen: iso(1000 * 60 * 210),
    affectedEndpoints: [{ method: "GET", route: "/api/v1/balance" }],
    status: "open",
  },
];

export const exceptionDetail: ExceptionGroupDetail = {
  group: exceptionGroups[0],
  nextCursor: null,
  comments: [
    {
      author: "operator@example.com",
      text: "Correlates with the connection-pool exhaustion we saw during the 14:00 payout batch. Raising Max Pool Size to 200 in staging first.",
      at: iso(1000 * 60 * 48),
    },
    {
      author: "sre@example.com",
      text: "Confirmed on the Postgres side — pg_stat_activity peaked at 198/200. Linked the tracking issue.",
      at: iso(1000 * 60 * 26),
    },
  ],
  occurrences: [0, 1, 2, 3, 4].map((i) => ({
    id: `01JQ8EX${(700000 + i).toString(36).toUpperCase()}KDR2VNPQZ3`,
    timestamp: iso(1000 * 60 * (4 + i * 37)),
    traceId: i === 0 ? FEATURED_TRACE : traceId(makeRng(9000 + i)),
    path: i % 3 === 2 ? "/api/v1/payouts" : "/api/v1/payments",
    method: "POST",
    type: "Npgsql.NpgsqlException",
    message: "Exception while reading from stream: Timeout during reading attempt",
    stackTrace: NPGSQL_STACK,
    environment: "production",
    release: "2026.8.1",
    innerException: {
      type: "System.TimeoutException",
      message: "The operation has timed out.",
      stackTrace:
        "   at Npgsql.Internal.NpgsqlReadBuffer.<Ensure>g__EnsureLong|42_0(NpgsqlReadBuffer buffer, Int32 count, Boolean async, Boolean readingNotifications)",
      innerException: null,
    },
  })),
};

// ---------------------------------------------------------------- search

export const searchHits: SearchHit[] = [
  {
    id: "01JQ8F2M4KDR2VNPQZ3T8YB6WA",
    timestamp: iso(1000 * 60 * 4),
    eventType: "exception",
    traceId: FEATURED_TRACE,
    path: "/api/v1/payments",
    method: "POST",
    statusCode: 500,
    durationMs: 5_012,
    exceptionType: "Npgsql.NpgsqlException",
    exceptionMessage: "Exception while reading from stream: Timeout during reading attempt",
    environment: "production",
    release: "2026.8.1",
    host: "payments-api-7d9f4b6c8-x2mkq",
    highlights: [
      "Exception while reading from stream: <em>Timeout</em> during reading attempt",
      "at Metriquee.Payments.Data.PaymentRepository.InsertAsync — command <em>timeout</em> 5s exceeded",
    ],
  },
  {
    id: "01JQ8F2M4KDR2VNPQZ3T8YB6WB",
    timestamp: iso(1000 * 60 * 11),
    eventType: "http",
    traceId: "9a1c740eb32f45d78120ce6a4b8f3d92",
    path: "/api/v1/payouts",
    method: "POST",
    statusCode: 503,
    durationMs: 3_441,
    exceptionType: null,
    exceptionMessage: null,
    environment: "production",
    release: "2026.8.1",
    host: "payments-api-7d9f4b6c8-lq47t",
    highlights: ["upstream connect error — connection <em>timeout</em> after 3000ms"],
  },
  {
    id: "01JQ8F2M4KDR2VNPQZ3T8YB6WC",
    timestamp: iso(1000 * 60 * 26),
    eventType: "health",
    traceId: null,
    path: null,
    method: null,
    statusCode: null,
    durationMs: null,
    exceptionType: null,
    exceptionMessage: null,
    environment: "production",
    release: "2026.8.1",
    host: "payments-api-7d9f4b6c8-x2mkq",
    highlights: ["check <em>postgres</em>: Degraded — connection pool saturated (198/200)"],
  },
  {
    id: "01JQ8F2M4KDR2VNPQZ3T8YB6WD",
    timestamp: iso(1000 * 60 * 34),
    eventType: "http",
    traceId: "c4470b2ad9184e6fa2318ce07b6d9f51",
    path: "/api/v1/webhooks/stripe",
    method: "POST",
    statusCode: 500,
    durationMs: 1_284,
    exceptionType: "System.Net.Http.HttpRequestException",
    exceptionMessage: "Connection refused (api.stripe.com:443)",
    environment: "production",
    release: "2026.8.1",
    host: "payments-api-7d9f4b6c8-lq47t",
    highlights: ["Connection refused — retry budget exhausted after 3 attempts (<em>timeout</em>)"],
  },
  {
    id: "01JQ8F2M4KDR2VNPQZ3T8YB6WE",
    timestamp: iso(1000 * 60 * 52),
    eventType: "exception",
    traceId: "7e2f9013ab5c4d82910fbe37c4a6d015",
    path: "/api/v1/balance",
    method: "GET",
    statusCode: 500,
    durationMs: 5_001,
    exceptionType: "System.Threading.Tasks.TaskCanceledException",
    exceptionMessage: "The operation was canceled because it exceeded the configured 5s timeout.",
    environment: "production",
    release: "2026.8.1",
    host: "payments-api-7d9f4b6c8-x2mkq",
    highlights: ["operation canceled — configured 5s <em>timeout</em> exceeded"],
  },
];

// ---------------------------------------------------------------- trace

export const trace: TraceResponse = {
  traceId: FEATURED_TRACE,
  httpEvents: [
    FEATURED_REQUEST,
    {
      id: "01JQ8G4M4KDR2VNPQZ3T8YB6WZ",
      timestamp: iso(1000 * 60 * 4 + 40),
      path: "/api/v1/customers/cus_8f2k1/methods",
      route: "/api/v1/customers/{id}/methods",
      method: "GET",
      statusCode: 200,
      durationMs: 21.4,
      traceId: FEATURED_TRACE,
      environment: "production",
      release: "2026.8.1",
    },
  ],
  exceptions: exceptionDetail.occurrences.slice(0, 1),
  spans: traceSpans(),
};

// The featured request as OpenTelemetry spans: the server span, a database read, and the payment
// provider call that timed out after 5 s.
function traceSpans(): Span[] {
  const t0 = NOW - 1000 * 60 * 4;
  const span = (
    spanId: string,
    parentSpanId: string | null,
    name: string,
    kind: Span["kind"],
    startMs: number,
    durationMs: number,
    extra: Partial<Span> = {},
  ): Span => ({
    spanId,
    parentSpanId,
    name,
    kind,
    start: new Date(t0 + startMs).toISOString(),
    durationMs,
    status: "unset",
    statusMessage: null,
    service: "payments-api",
    scope: "Microsoft.AspNetCore",
    environment: "production",
    release: "2026.8.1",
    host: "payments-api-7d9f4b6c8-x2mkq",
    attributes: null,
    events: null,
    ...extra,
  });
  return [
    span("a1b2c3d4e5f60718", null, "POST /api/v1/payments", "server", 0, 5_012, {
      status: "error",
      attributes: {
        "http.request.method": "POST",
        "http.route": "/api/v1/payments",
        "http.response.status_code": "500",
      },
    }),
    span("a1b2c3d4e5f60719", "a1b2c3d4e5f60718", "SELECT customers", "client", 3.2, 4.1, {
      scope: "Npgsql",
      attributes: { "db.system": "postgresql", "db.operation.name": "SELECT" },
    }),
    span("a1b2c3d4e5f6071a", "a1b2c3d4e5f60718", "authorize card", "internal", 8.5, 5_001, { scope: "Payments" }),
    span("a1b2c3d4e5f6071b", "a1b2c3d4e5f6071a", "POST api.stripe.com", "client", 9.1, 5_000, {
      status: "error",
      statusMessage: "The operation was canceled.",
      scope: "System.Net.Http",
      attributes: { "http.request.method": "POST", "server.address": "api.stripe.com" },
      events: [
        {
          timestamp: new Date(t0 + 5_009).toISOString(),
          name: "exception",
          attributes: { "exception.type": "System.Threading.Tasks.TaskCanceledException" },
        },
      ],
    }),
  ];
}

// ---------------------------------------------------------------- health

const CHECK_NAMES = ["postgres", "elasticsearch", "stripe-api", "redis-cache", "disk-space"];

export const health: HealthResponse = {
  current: {
    status: "Degraded",
    asOf: iso(24_000),
    category: "ready",
    entries: {
      postgres: {
        status: "Degraded",
        description: "Connection pool saturated (198/200 active)",
        exceptionMessage: null,
        data: { activeConnections: 198, maxPoolSize: 200 },
        duration: "00:00:00.4820000",
        intervalSeconds: 30,
        lastCheckedAt: iso(24_000),
      },
      elasticsearch: {
        status: "Healthy",
        description: "cluster status green · 5 shards",
        exceptionMessage: null,
        data: { status: "green", shards: 5 },
        duration: "00:00:00.0180000",
        intervalSeconds: 30,
        lastCheckedAt: iso(24_000),
      },
      "stripe-api": {
        status: "Healthy",
        description: "reachable · 118ms",
        exceptionMessage: null,
        data: null,
        duration: "00:00:00.1180000",
        intervalSeconds: 60,
        lastCheckedAt: iso(52_000),
      },
      "redis-cache": {
        status: "Healthy",
        description: "PONG · 2ms",
        exceptionMessage: null,
        data: null,
        duration: "00:00:00.0020000",
        intervalSeconds: 15,
        lastCheckedAt: iso(11_000),
      },
      "disk-space": {
        status: "Healthy",
        description: "62% used of 200 GB",
        exceptionMessage: null,
        data: { usedPct: 62 },
        duration: "00:00:00.0040000",
        intervalSeconds: 300,
        lastCheckedAt: iso(140_000),
      },
    },
  },
  nextCursor: null,
  // Newest-first, matching HealthReads.GetAsync (Sort.Descending(Timestamp)).
  // Index 0 is "now", so the ongoing postgres degradation occupies the first
  // few samples and agrees with `current.status` above; the brief Unhealthy
  // blip ~1.8h ago gives the strip some history to show.
  timeline: Array.from({ length: 120 }, (_, i) => {
    const ongoing = i <= 4; // last ~hour — the incident still open
    const earlier = i >= 9 && i <= 13; // lead-in, ~1.8-2.6h ago
    const status = i === 9 ? "Unhealthy" : ongoing || earlier ? "Degraded" : "Healthy";
    return {
      timestamp: iso(i * 1000 * 60 * 12),
      category: "ready",
      status,
      entries: Object.fromEntries(CHECK_NAMES.map((n) => [n, n === "postgres" ? status : "Healthy"])) as Record<
        string,
        string
      >,
    };
  }),
};

// ---------------------------------------------------------------- alerting

export const channels: AlertChannel[] = [
  {
    id: "ch_telegram_ops",
    type: "telegram",
    name: "Ops Telegram",
    enabled: true,
    config: { chatId: "-1001234567890", url: null, headers: null, botToken: "••••k9Qz", secret: null },
    createdAt: iso(1000 * 60 * 60 * 24 * 26),
    updatedAt: iso(1000 * 60 * 60 * 30),
    updatedBy: "operator@example.com",
  },
  {
    id: "ch_webhook_pagerduty",
    type: "webhook",
    name: "PagerDuty bridge",
    enabled: true,
    config: {
      chatId: null,
      url: "https://events.pagerduty.com/v2/enqueue",
      headers: { "X-Routing-Key": "***" },
      botToken: null,
      secret: "••••a1f3",
    },
    createdAt: iso(1000 * 60 * 60 * 24 * 19),
    updatedAt: iso(1000 * 60 * 60 * 72),
    updatedBy: "sre@example.com",
  },
  {
    id: "ch_webhook_slack",
    type: "webhook",
    name: "#payments-alerts",
    enabled: false,
    config: {
      chatId: null,
      url: "https://hooks.slack.com/services/T00/B00/XXXX",
      headers: null,
      botToken: null,
      secret: "••••a1f3",
    },
    createdAt: iso(1000 * 60 * 60 * 24 * 11),
    updatedAt: iso(1000 * 60 * 60 * 24 * 4),
    updatedBy: "operator@example.com",
  },
];

export const rules: AlertRule[] = [
  {
    id: "rule_5xx_prod",
    appId: PRIMARY_APP,
    name: "5xx error rate above 1%",
    enabled: true,
    conditionType: "error-rate",
    threshold: 1,
    windowSeconds: 300,
    environmentFilter: "production",
    severity: "critical",
    channelIds: ["ch_telegram_ops", "ch_webhook_pagerduty"],
    cooldownSeconds: 900,
    createdAt: iso(1000 * 60 * 60 * 24 * 22),
    updatedAt: iso(1000 * 60 * 60 * 40),
    updatedBy: "operator@example.com",
  },
  {
    id: "rule_p95_latency",
    appId: PRIMARY_APP,
    name: "p95 latency above 500ms",
    enabled: true,
    conditionType: "latency-p95",
    threshold: 500,
    windowSeconds: 600,
    environmentFilter: "production",
    severity: "warning",
    channelIds: ["ch_telegram_ops"],
    cooldownSeconds: 1800,
    createdAt: iso(1000 * 60 * 60 * 24 * 18),
    updatedAt: iso(1000 * 60 * 60 * 24 * 2),
    updatedBy: "operator@example.com",
  },
  {
    id: "rule_new_issue",
    appId: "*",
    name: "Any new exception issue",
    enabled: true,
    conditionType: "new-exception-issue",
    threshold: null,
    windowSeconds: null,
    environmentFilter: null,
    severity: "info",
    channelIds: ["ch_telegram_ops"],
    cooldownSeconds: 300,
    createdAt: iso(1000 * 60 * 60 * 24 * 15),
    updatedAt: iso(1000 * 60 * 60 * 24 * 15),
    updatedBy: "sre@example.com",
  },
  {
    id: "rule_health_degraded",
    appId: PRIMARY_APP,
    name: "Dependency health degraded",
    enabled: false,
    conditionType: "health-degraded",
    threshold: null,
    windowSeconds: 120,
    environmentFilter: "production",
    severity: "warning",
    channelIds: ["ch_webhook_pagerduty"],
    cooldownSeconds: 600,
    createdAt: iso(1000 * 60 * 60 * 24 * 9),
    updatedAt: iso(1000 * 60 * 60 * 24 * 3),
    updatedBy: "operator@example.com",
  },
];

export const alertHistory: AlertHistoryEntry[] = [
  {
    id: "ah_01",
    ruleId: "rule_5xx_prod",
    ruleName: "5xx error rate above 1%",
    conditionType: "error-rate",
    severity: "critical",
    summary: "5xx error rate 2.14% over 5m (threshold 1%)",
    observed: "2.14%",
    environment: "production",
    isRecovery: false,
    firedAt: iso(1000 * 60 * 12),
    deliveries: [
      { channelId: "ch_telegram_ops", channelName: "Ops Telegram", type: "telegram", success: true, error: null },
      {
        channelId: "ch_webhook_pagerduty",
        channelName: "PagerDuty bridge",
        type: "webhook",
        success: true,
        error: null,
      },
    ],
  },
  {
    id: "ah_02",
    ruleId: "rule_p95_latency",
    ruleName: "p95 latency above 500ms",
    conditionType: "latency-p95",
    severity: "warning",
    summary: "p95 latency 892ms over 10m (threshold 500ms)",
    observed: "892ms",
    environment: "production",
    isRecovery: false,
    firedAt: iso(1000 * 60 * 41),
    deliveries: [
      { channelId: "ch_telegram_ops", channelName: "Ops Telegram", type: "telegram", success: true, error: null },
    ],
  },
  {
    id: "ah_03",
    ruleId: "rule_new_issue",
    ruleName: "Any new exception issue",
    conditionType: "new-exception-issue",
    severity: "info",
    summary: "New issue: Npgsql.NpgsqlException — Timeout during reading attempt",
    observed: null,
    environment: "production",
    isRecovery: false,
    firedAt: iso(1000 * 60 * 64),
    deliveries: [
      { channelId: "ch_telegram_ops", channelName: "Ops Telegram", type: "telegram", success: true, error: null },
    ],
  },
  {
    id: "ah_04",
    ruleId: "rule_p95_latency",
    ruleName: "p95 latency above 500ms",
    conditionType: "latency-p95",
    severity: "warning",
    summary: "Recovered — p95 latency back to 138ms",
    observed: "138ms",
    environment: "production",
    isRecovery: true,
    firedAt: iso(1000 * 60 * 120),
    deliveries: [
      { channelId: "ch_telegram_ops", channelName: "Ops Telegram", type: "telegram", success: true, error: null },
    ],
  },
  {
    id: "ah_05",
    ruleId: "rule_5xx_prod",
    ruleName: "5xx error rate above 1%",
    conditionType: "error-rate",
    severity: "critical",
    summary: "5xx error rate 1.42% over 5m (threshold 1%)",
    observed: "1.42%",
    environment: "production",
    isRecovery: false,
    firedAt: iso(1000 * 60 * 214),
    deliveries: [
      { channelId: "ch_telegram_ops", channelName: "Ops Telegram", type: "telegram", success: true, error: null },
      {
        channelId: "ch_webhook_pagerduty",
        channelName: "PagerDuty bridge",
        type: "webhook",
        success: false,
        error: "502 Bad Gateway from events.pagerduty.com",
      },
    ],
  },
];

export const retentionDefaults: Retention = { http: 7, exceptions: 30, metrics: 7, health: 7, logs: 7 };

export const appRetention: AppRetention = {
  retention: { http: 14, exceptions: 90, metrics: 7, health: 7, logs: 14 },
  job: null,
};

const MB = 1024 * 1024;
export const storage: StorageResponse = {
  defaults: retentionDefaults,
  apps: [
    {
      appId: "checkout-web",
      name: "checkout-web",
      env: "prod",
      retention: retentionDefaults,
      mongoDocs: 412_380,
      mongoBytes: 610 * MB,
      searchDocs: 398_120,
      searchBytes: 288 * MB,
      job: null,
    },
    {
      appId: "legacy-billing",
      name: "legacy-billing",
      env: "prod",
      retention: { http: 30, exceptions: null, metrics: 7, health: 7, logs: 30 },
      mongoDocs: 96_400,
      mongoBytes: 141 * MB,
      searchDocs: 95_210,
      searchBytes: 70 * MB,
      job: null,
    },
    {
      appId: "notifications-worker",
      name: "notifications-worker",
      env: "prod",
      retention: retentionDefaults,
      mongoDocs: 58_910,
      mongoBytes: 44 * MB,
      searchDocs: 58_880,
      searchBytes: 31 * MB,
      job: null,
    },
    {
      appId: PRIMARY_APP,
      name: "payments-api",
      env: "prod",
      retention: appRetention.retention,
      mongoDocs: 1_284_552,
      mongoBytes: 2_150 * MB,
      searchDocs: 1_251_007,
      searchBytes: 940 * MB,
      job: null,
    },
  ],
  totals: { mongoDocs: 1_852_242, mongoBytes: 3_410 * MB, searchDocs: 1_803_217, searchBytes: 1_329 * MB },
  searchAvailable: true,
};

export const logLevels: LogLevelsConfig = {
  version: 3,
  isDefault: false,
  rules: [
    { category: "", level: "Information" },
    { category: "Microsoft", level: "Warning" },
    { category: "Payments.Gateway", level: "Debug" },
    { category: "System", level: "Warning" },
  ],
};

const LOG_LINES: { level: string; category: string; message: string; exceptionType?: string }[] = [
  {
    level: "Information",
    category: "Payments.Api.PaymentsController",
    message: "Payment pay_8f3k2 authorised for 49.90 EUR",
  },
  {
    level: "Debug",
    category: "Payments.Gateway.StripeClient",
    message: "POST /v1/payment_intents answered 200 in 182 ms",
  },
  {
    level: "Warning",
    category: "Payments.Api.RefundService",
    message: "Refund ref_19ac retried: gateway answered 429",
  },
  { level: "Information", category: "Payments.Api.PaymentsController", message: "Payment pay_2m9x1 captured" },
  {
    level: "Error",
    category: "Payments.Api.WebhookHandler",
    message: "Webhook evt_77b signature check failed",
    exceptionType: "System.Security.SecurityException",
  },
  {
    level: "Warning",
    category: "Microsoft.EntityFrameworkCore.Database.Command",
    message: "Query took 1240 ms: SELECT … FROM payments WHERE …",
  },
];

export const logs: LogEntry[] = Array.from({ length: 36 }, (_, i) => {
  const line = LOG_LINES[i % LOG_LINES.length];
  return {
    id: `log-${i}`,
    timestamp: iso(4_000 + i * 23_000),
    level: line.level,
    category: line.category,
    message: line.message,
    messageTemplate: null,
    eventId: null,
    eventName: null,
    properties: { PaymentId: `pay_${(1000 + i * 37).toString(36)}`, Tenant: i % 3 === 0 ? "acme" : "globex" },
    exceptionType: line.exceptionType ?? null,
    exception: line.exceptionType
      ? `${line.exceptionType}: Signature mismatch\n   at Payments.Api.WebhookHandler.Verify(String payload)`
      : null,
    traceId: `4bf92f3577b34da6a3ce929d0e0e${(4736 + i).toString(16)}`,
    spanId: null,
    environment: "prod",
    release: "2026.12.2",
    host: "payments-api-7c9d",
  };
});

// ---------------------------------------------------------------- system logs

const SYSTEM_LINES: Omit<SystemLogEntry, "id" | "timestamp" | "instance">[] = [
  {
    service: "worker-service",
    level: "Information",
    category: "Metriquee.WorkerService.Jobs.JobRunnerService",
    message: "Job retention-apply for app payments-api done in 412 ms",
  },
  {
    service: "query-api",
    level: "Information",
    category: "Metriquee.Shared.Apps.RegisteredAppStore",
    message: "Created ingest key k_7f2a for app payments-api",
  },
  {
    service: "worker-service",
    level: "Warning",
    category: "Metriquee.WorkerService.Consumers.BatchLogReceivedConsumer",
    message: "Elasticsearch did not take 12 search document(s) (HTTP 429); retrying in 640 ms",
  },
  {
    service: "ingest-api",
    level: "Warning",
    category: "Metriquee.IngestApi.Endpoints.LogsEndpoints",
    message: "Batch from app payments-api not accepted: RabbitMQ did not confirm the message within 5 s",
  },
  {
    service: "worker-service",
    level: "Error",
    category: "Metriquee.WorkerService.Consumers.BatchLogConsumerService",
    message: "Error processing message 9c1f… (earlier deliveries: 1/5); returning it to the queue",
    exceptionType: "MongoDB.Driver.MongoConnectionException",
  },
  {
    service: "query-api",
    level: "Information",
    category: "Metriquee.QueryApi.Auth.OperatorSessionStore",
    message: "Operator operator@example.com signed in",
  },
];

export const systemLogs: SystemLogEntry[] = Array.from({ length: 30 }, (_, i) => {
  const line = SYSTEM_LINES[i % SYSTEM_LINES.length];
  return {
    ...line,
    id: `sys-${i}`,
    timestamp: iso(6_000 + i * 41_000),
    instance: line.service === "worker-service" ? `3f9a2c${i % 2}d81e0b` : "a81c44e2f0d9",
    exception: line.exceptionType
      ? `${line.exceptionType}: An exception occurred while opening a connection to the server.\n ---> System.TimeoutException: A timeout occurred after 30000ms selecting a server.\n   at MongoDB.Driver.Core.Clusters.Cluster.SelectServerAsync(IServerSelector selector, CancellationToken ct)`
      : null,
    eventId: null,
    traceId: null,
  };
});

// ---------------------------------------------------------------- system status

const hostHistory = Array.from({ length: 288 }, (_, i) => {
  const wave = Math.sin(i / 18);
  return {
    t: iso((288 - i) * 300_000),
    cpu: Math.round((22 + 12 * wave + ((i * 7) % 5)) * 10) / 10,
    memory: Math.round((58 + 4 * Math.sin(i / 40)) * 10) / 10,
    disk: Math.round((71 + i * 0.03) * 10) / 10,
    load1: Math.round((0.9 + 0.5 * wave) * 100) / 100,
  };
});

const instance = (name: string, extra: Partial<SystemStatus["services"][number]["instances"][number]> = {}) => ({
  instance: name,
  status: "ok" as const,
  latencyMs: 2.4,
  version: "1.4.0",
  uptimeSeconds: 3 * 86400 + 5 * 3600,
  cpuPercent: 3.2,
  memoryBytes: 182 * 1024 * 1024,
  lastProcessedAt: null,
  failingChecks: [],
  message: null,
  ...extra,
});

export const systemStatus: SystemStatus = {
  checkedAt: iso(4_000),
  status: "warning",
  problems: [
    {
      key: "rabbitmq",
      component: "RabbitMQ",
      status: "warning",
      message: "3 messages in dead-letter queues.",
    },
  ],
  services: [
    { name: "ingest-api", status: "ok", instances: [instance("a81c44e2f0d9", { cpuPercent: 6.1 })] },
    { name: "query-api", status: "ok", instances: [instance("c2b07e91d3aa", { latencyMs: 0.8 })] },
    {
      name: "worker-service",
      status: "ok",
      instances: [
        instance("3f9a2c0d81e0", { cpuPercent: 18.4, memoryBytes: 412 * 1024 * 1024, lastProcessedAt: iso(2_000) }),
        instance("3f9a2c1d81e0", { cpuPercent: 16.9, memoryBytes: 398 * 1024 * 1024, lastProcessedAt: iso(3_000) }),
      ],
    },
    {
      name: "dashboard",
      status: "ok",
      instances: [
        instance("metriquee-dashboard", {
          version: null,
          uptimeSeconds: null,
          cpuPercent: null,
          memoryBytes: null,
          latencyMs: 1.1,
        }),
      ],
    },
  ],
  mongo: {
    status: "ok",
    latencyMs: 0.9,
    version: "8.3.13",
    dataBytes: 3.4 * 1024 ** 3,
    storageBytes: 1.2 * 1024 ** 3,
    collections: 21,
    connections: 34,
    connectionsAvailable: 838826,
  },
  elasticsearch: {
    status: "ok",
    latencyMs: 3.1,
    clusterStatus: "green",
    nodes: 1,
    diskPercent: 71,
    diskUsedBytes: 142 * 1024 ** 3,
    diskTotalBytes: 200 * 1024 ** 3,
    indices: 4,
    indexBytes: 2.8 * 1024 ** 3,
    documents: 18_400_000,
  },
  rabbitMq: {
    status: "warning",
    message: "3 messages in dead-letter queues.",
    queues: [
      { queue: "batch-logs", messages: 12, consumers: 2, deadLetter: false },
      { queue: "batch-logs.dlq", messages: 3, consumers: 0, deadLetter: true },
      { queue: "alert-deliveries", messages: 0, consumers: 2, deadLetter: false },
      { queue: "alerts.dlq", messages: 0, consumers: 0, deadLetter: true },
    ],
  },
  jobs: {
    status: "ok",
    scheduled: [
      {
        name: "search-retention",
        startedAt: iso(4 * 3_600_000),
        finishedAt: iso(4 * 3_600_000 - 41_000),
        succeeded: true,
        summary: "Deleted 120,400 search documents",
      },
    ],
    jobs: [
      { type: "retention-apply", lastFinishedAt: iso(20 * 3_600_000), lastStatus: "done", lastError: null },
      { type: "app-delete", lastFinishedAt: null, lastStatus: null, lastError: null },
    ],
    active: 0,
  },
  host: {
    status: "ok",
    now: {
      sampledAt: iso(12_000),
      cpuPercent: 24.6,
      cpuCount: 8,
      memoryUsedBytes: 9.4 * 1024 ** 3,
      memoryTotalBytes: 16 * 1024 ** 3,
      diskUsedBytes: 142 * 1024 ** 3,
      diskTotalBytes: 200 * 1024 ** 3,
      diskPercent: 71,
      load1: 1.12,
      load5: 0.98,
      load15: 0.91,
      uptimeSeconds: 41 * 86400 + 3 * 3600,
    },
    history: hostHistory,
  },
};

// ---------------------------------------------------------------- router

const paged = <T>(items: T[]): Paged<T> => ({ items, nextCursor: null });

/**
 * Maps a Query API path to its fixture. Returns `undefined` for anything the
 * screenshot run does not exercise, which the mock surfaces as a 404 so a
 * missing fixture is visible rather than silently empty.
 */
const mcpTool = (name: string, title: string, write = false) => ({
  name,
  title,
  write,
  requiredRole: write ? "admin" : "viewer",
  enabled: true,
});

const mcpSettings: McpSettings = {
  enabled: true,
  url: "https://metriquee.example.com/mcp",
  tools: [
    mcpTool("list_apps", "List apps"),
    mcpTool("list_exceptions", "List exceptions"),
    mcpTool("search_logs", "Search logs"),
    mcpTool("list_requests", "List requests"),
    mcpTool("update_issue", "Update an issue", true),
    mcpTool("set_log_level", "Change a log level", true),
  ],
  allApps: true,
  appIds: [],
  callsPerMinute: 60,
  maxRows: 50,
  updatedAt: iso(26 * HOUR),
  updatedBy: "operator@example.com",
};

const mcpConnections: McpConnection[] = [
  {
    kind: "oauth",
    id: "c1",
    email: "operator@example.com",
    name: "Claude",
    redirectHost: "claude.ai",
    readOnly: true,
    createdAt: iso(26 * HOUR),
    lastUsedAt: iso(HOUR / 15),
    expiresAt: null,
  },
];

const ssoSettings: SsoSettings = {
  enabled: false,
  displayName: "",
  authority: "",
  clientId: "",
  clientSecret: null,
  newUsers: "invited",
  allowedDomains: [],
  passwordForEveryone: true,
  redirectUri: "https://metriquee.example.com/api/auth/sso/callback",
  updatedAt: null,
  updatedBy: null,
};

// ---------------------------------------------------------------- uptime, SLOs, audit

const uptimeChecks: UptimeCheck[] = [
  {
    id: "uc-checkout",
    name: "Checkout page",
    url: "https://shop.example.com/checkout",
    method: "GET",
    intervalSeconds: 60,
    timeoutSeconds: 10,
    expectedStatusMin: 200,
    expectedStatusMax: 399,
    keyword: "Pay now",
    maxLatencyMs: 1500,
    enabled: true,
    status: "up",
    statusSince: iso(2 * HOUR + 14 * MIN),
    lastCheckedAt: iso(31_000),
    lastStatusCode: 200,
    lastLatencyMs: 182,
    lastError: null,
    certExpiresAt: new Date(NOW + 64 * DAY).toISOString(),
    uptime24h: 99.65,
    uptime7d: 99.95,
    uptime30d: 99.98,
  },
  {
    id: "uc-health",
    name: "Payments API health",
    url: "https://api.example.com/health/ready",
    method: "GET",
    intervalSeconds: 60,
    timeoutSeconds: 5,
    expectedStatusMin: 200,
    expectedStatusMax: 299,
    keyword: null,
    maxLatencyMs: null,
    enabled: true,
    status: "up",
    statusSince: iso(19 * DAY),
    lastCheckedAt: iso(12_000),
    lastStatusCode: 200,
    lastLatencyMs: 41,
    lastError: null,
    certExpiresAt: new Date(NOW + 9 * DAY).toISOString(),
    uptime24h: 100,
    uptime7d: 100,
    uptime30d: 99.99,
  },
  {
    id: "uc-partner",
    name: "Partner webhook endpoint",
    url: "https://partner.example.net/hooks/metriquee",
    method: "HEAD",
    intervalSeconds: 300,
    timeoutSeconds: 10,
    expectedStatusMin: 200,
    expectedStatusMax: 399,
    keyword: null,
    maxLatencyMs: null,
    enabled: true,
    status: "down",
    statusSince: iso(7 * MIN),
    lastCheckedAt: iso(2 * MIN),
    lastStatusCode: 503,
    lastLatencyMs: 2210,
    lastError: "Status 503 (expected 200–399)",
    certExpiresAt: new Date(NOW + 41 * DAY).toISOString(),
    uptime24h: 97.9,
    uptime7d: 99.6,
    uptime30d: 99.87,
  },
];

function uptimeHistory(): UptimeHistory {
  const rng = makeRng(4242);
  const runs: UptimeHistory["runs"] = [];
  for (let i = 0; i < 24 * 12; i++) {
    const msAgo = i * 5 * MIN + 31_000;
    const down = msAgo > 2 * HOUR + 14 * MIN && msAgo < 2 * HOUR + 22 * MIN;
    const latency = Math.round(150 + rng() * 60 + (i % 37 === 0 ? 400 : 0));
    runs.push({
      at: iso(msAgo),
      up: !down,
      statusCode: down ? 502 : 200,
      latencyMs: down ? 2400 : latency,
      error: down ? "Status 502 (expected 200–399)" : null,
    });
  }
  return {
    runs,
    outages: [
      {
        startedAt: iso(2 * HOUR + 22 * MIN),
        endedAt: iso(2 * HOUR + 14 * MIN),
        reason: "Status 502 (expected 200–399)",
      },
      {
        startedAt: iso(3 * DAY + 5 * HOUR),
        endedAt: iso(3 * DAY + 4 * HOUR + 51 * MIN),
        reason: "Timed out after 10 s",
      },
    ],
  };
}

function sloSeries(days: number, objective: number, seed: number, dips: number[]): NonNullable<Slo["series"]> {
  const rng = makeRng(seed);
  const hours = days * 24;
  const allowed = 100 - objective;
  const out: NonNullable<Slo["series"]> = [];
  let good = 0;
  let total = 0;
  for (let i = hours - 1; i >= 0; i--) {
    const requests = Math.round(9000 + Math.sin((i / 24) * Math.PI * 2) * 3500 + rng() * 800);
    let badShare = allowed * (0.15 + rng() * 0.35);
    if (dips.includes(i)) badShare = allowed * 18;
    const bad = Math.round((requests * badShare) / 100);
    good += requests - bad;
    total += requests;
    const compliance = (good / total) * 100;
    const budget = ((compliance - objective) / allowed) * 100;
    out.push({
      t: new Date(NOW - i * HOUR - (NOW % HOUR)).toISOString(),
      budgetRemainingPercent: Number(budget.toFixed(2)),
      compliancePercent: Number((((requests - bad) / requests) * 100).toFixed(3)),
      requests,
    });
  }
  return out;
}

const sloDetails: Slo[] = [
  {
    id: "slo-checkout",
    name: "Checkout availability",
    kind: "availability",
    objectivePercent: 99.9,
    latencyMs: null,
    windowDays: 30,
    route: "/api/payments",
    method: "POST",
    environment: "Production",
    requests: 6_482_310,
    badRequests: 2_281,
    compliancePercent: 99.965,
    budgetRemainingPercent: 64.8,
    burnRate1h: 0.4,
    series: sloSeries(30, 99.9, 77, [400, 401, 130]),
  },
  {
    id: "slo-latency",
    name: "Payments under 300 ms",
    kind: "latency",
    objectivePercent: 99,
    latencyMs: 300,
    windowDays: 7,
    route: null,
    method: null,
    environment: "Production",
    requests: 1_512_904,
    badRequests: 9_843,
    compliancePercent: 99.349,
    budgetRemainingPercent: 34.9,
    burnRate1h: 1.6,
    series: sloSeries(7, 99, 91, [20]),
  },
];
const slos: Slo[] = sloDetails.map((s) => ({ ...s, series: null }));

// The MCP calls are the ones an assistant makes for "what broke in payments-api today?"
// (the website's tour shows that question).
const mcpCall = (tool: string, args: string | null, ago: number) => [
  "mcp.tool_call",
  "operator@example.com",
  tool,
  { client: "Claude", result: "ok", arguments: args },
  ago,
];

const auditEntries: AuditEntry[] = [
  mcpCall("search_events", "query=timeout, app=payments-api, last=24h", MIN),
  mcpCall("get_exception_group", "groupId=npgsql-timeout-payments-insert, app=payments-api", 1.3 * MIN),
  mcpCall("list_exceptions", "app=payments-api, last=24h", 1.6 * MIN),
  mcpCall("list_apps", null, 2 * MIN),
  ["auth.login", "dana@example.com", "dana@example.com", { method: "sso" }, 4 * MIN],
  ["app.key_created", "dana@example.com", "payments-api", { key: "k-7f3a…", name: "CI deploy" }, 22 * MIN],
  ["app.retention_changed", "dana@example.com", "payments-api", { http: "14", exceptions: "90" }, 41 * MIN],
  ["user.role_changed", "operator@example.com", "sam@example.com", { from: "viewer", to: "admin" }, 2 * HOUR],
  ["user.invited", "operator@example.com", "lee@example.com", { role: "viewer" }, 3 * HOUR],
  ["auth.login_failed", null, "unknown@example.com", { reason: "unknown account" }, 5 * HOUR],
  ["alert.channel_secrets_viewed", "operator@example.com", "ch-telegram", null, 9 * HOUR],
  ["settings.sso_changed", "operator@example.com", null, { enabled: "true" }, 26 * HOUR],
  [
    "auth.token_created",
    "operator@example.com",
    "operator@example.com",
    { name: "deploy script", access: "read" },
    2 * DAY,
  ],
  ["app.created", "operator@example.com", "checkout-web", { name: "checkout-web" }, 3 * DAY],
  ["mcp.client_connected", "operator@example.com", "Claude", { access: "read", returnsTo: "claude.ai" }, 26 * HOUR],
]
  .sort((a, b) => (a[4] as number) - (b[4] as number))
  .map(([action, actor, target, details, ago], i) => ({
    id: `audit-${i}`,
    at: iso(ago as number),
    action: action as string,
    actor: actor as string | null,
    target: target as string | null,
    details: details as Record<string, string | null> | null,
    ip: action === "auth.login_failed" ? "203.0.113.77" : "10.0.4.12",
    userAgent: "Mozilla/5.0 (Macintosh; Intel Mac OS X 14_6) AppleWebKit/537.36 Chrome/131.0 Safari/537.36",
  }));

export function resolveFixture(method: string, path: string, query?: Record<string, unknown>): unknown {
  if (method !== "GET") return null; // mutations succeed with an empty body

  if (path === "/api/auth/me") return { email: "operator@example.com", role: "superadmin" };
  if (path === "/api/auth/sessions") return [];
  if (path === "/api/auth/tokens") return [];
  if (path === "/api/auth/sso") return { enabled: false, displayName: null };
  if (path === "/api/settings/sso") return ssoSettings;
  if (path === "/api/mcp") return { enabled: true, url: "https://metriquee.example.com/mcp" };
  if (path === "/api/mcp/connections" || path === "/api/settings/mcp/connections") return mcpConnections;
  if (path === "/api/settings/mcp") return mcpSettings;
  if (path === "/api/users") return { users: [], invites: [] };
  if (path === "/api/system/dead-letters")
    return [
      { queue: "batch-logs.dlq", source: "batch-logs", messages: 3 },
      { queue: "alerts.dlq", source: "alert-deliveries", messages: 0 },
    ];
  if (path === "/api/system/logs") return paged(systemLogs);
  if (path === "/api/system/status") return systemStatus;
  if (path === "/api/system/audit")
    return paged(query?.action ? auditEntries.filter((e) => e.action.startsWith(`${query.action}.`)) : auditEntries);
  if (path === "/api/system/audit/actions") return [...new Set(auditEntries.map((e) => e.action))].sort();
  if (path === "/api/apps") return apps;
  if (path === "/api/alerts/channels") return channels;
  if (path === "/api/alerts/rules") return rules;
  if (path === "/api/storage") return storage;
  if (path === "/api/version") return { version: "1.4.0", revision: "3f9a2c0d81e0b7a4" };
  if (path === "/api/connection")
    return {
      ingestUrl: "https://metriquee.example.com/ingest",
      connectionStringFormat: "https://<api-key>@metriquee.example.com/ingest",
      configKey: "Metriquee:Sender:ConnectionString",
    };
  if (path === "/api/settings/retention-defaults") return retentionDefaults;

  const app = /^\/api\/apps\/([^/]+)(\/.*)?$/.exec(path);
  if (app) {
    const rest = app[2] ?? "";
    if (rest === "") return apps[0];
    if (rest === "/dimensions") return dimensions;
    if (rest === "/overview") return overview;
    if (rest === "/metrics") return metrics;
    if (rest === "/health") return health;
    if (rest === "/endpoints") return endpoints;
    if (rest === "/http") return paged(httpList);
    if (rest === "/http/series") return httpSeries;
    if (rest === "/exceptions") return paged(exceptionGroups);
    if (rest === "/search") return paged(searchHits);
    if (rest === "/alerts/history") return paged(alertHistory);
    if (rest === "/logs") return paged(logs);
    if (rest === "/logs/categories") return [...new Set(LOG_LINES.map((l) => l.category))].sort();
    if (rest === "/log-levels") return logLevels;
    if (rest === "/search-settings") return { includeBodies: true };
    if (rest === "/retention") return appRetention;
    if (rest.startsWith("/http/")) return httpDetail;
    if (rest.startsWith("/traces/")) return trace;
    if (rest === "/uptime") return uptimeChecks;
    if (/^\/uptime\/[^/]+\/history$/.test(rest)) return uptimeHistory();
    if (rest === "/slos") return slos;
    const slo = /^\/slos\/([^/]+)$/.exec(rest);
    if (slo) return sloDetails.find((x) => x.id === slo[1]);

    const group = /^\/exceptions\/([^/]+)$/.exec(rest);
    if (group) {
      const found = exceptionGroups.find((g) => g.groupId === group[1]);
      return found ? { ...exceptionDetail, group: found } : exceptionDetail;
    }
  }

  return undefined;
}
