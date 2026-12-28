// TypeScript mirrors of the Metriquee Query API response DTOs.
// Field names match the API's camelCase JSON (see Metriquee.QueryApi/Models/Responses.cs
// and apis.md). The API is read-only and operator-authenticated.

export type HealthStatus = "Healthy" | "Degraded" | "Unhealthy" | string;

// ---- Auth ----
export interface AuthRequest {
  email: string;
  password: string;
}

export interface AuthResponse {
  email: string;
  expiresAt: string; // ISO-8601 UTC
}

// GET /api/auth/status — whether "Create account" is offered, and whether no account exists yet.
export type OperatorRole = "viewer" | "admin" | "superadmin";

export interface Me {
  email: string;
  role: OperatorRole;
}

// ---- Users (superadmin) and one-time links ----
export type LinkKind = "invite" | "password-reset";

export interface InviteInfo {
  kind: LinkKind;
  email: string;
  role: OperatorRole;
  expiresAt: string;
}

export interface SessionInfo {
  id: string;
  userAgent: string | null;
  ip: string | null;
  createdAt: string;
  lastSeenAt: string;
  expiresAt: string;
  current: boolean;
}

// Single sign-on (OpenID Connect).
export interface SsoStatus {
  enabled: boolean;
  displayName: string | null;
}

export interface SsoSettings {
  enabled: boolean;
  displayName: string;
  authority: string; // the issuer URL
  clientId: string;
  clientSecret: string | null; // masked; send it back unchanged to keep it
  newUsers: "viewer" | "invited";
  allowedDomains: string[];
  passwordForEveryone: boolean;
  redirectUri: string; // to register at the provider
  updatedAt: string | null;
  updatedBy: string | null;
}

// MCP: AI assistants (Claude, ChatGPT, Cursor…) reading this instance.
export interface McpInfo {
  enabled: boolean;
  url: string;
}

export interface McpTool {
  name: string;
  title: string;
  write: boolean;
  requiredRole: string;
  enabled: boolean;
}

export interface McpSettings extends McpInfo {
  tools: McpTool[];
  allApps: boolean;
  appIds: string[];
  callsPerMinute: number;
  maxRows: number;
  updatedAt: string | null;
  updatedBy: string | null;
}

export interface McpSettingsBody {
  enabled: boolean;
  disabledTools: string[];
  allApps: boolean;
  appIds: string[];
  callsPerMinute: number;
  maxRows: number;
}

export interface McpConnection {
  kind: "oauth" | "token"; // signed in through the consent page, or a personal API token
  id: string;
  email: string;
  name: string;
  redirectHost: string | null;
  readOnly: boolean;
  createdAt: string;
  lastUsedAt: string | null;
  expiresAt: string | null;
}

// What the consent page shows about an assistant asking to connect.
export interface McpConsent {
  clientName: string;
  clientHost: string | null; // the site that vouches for the name; null: self-declared
  redirectHost: string;
  canWrite: boolean;
  redirectUrl: string | null; // set: the request is not valid, the assistant is told there
}

// A personal API token (Settings → Account), without its value.
export interface ApiToken {
  id: string;
  name: string;
  readOnly: boolean;
  createdAt: string;
  expiresAt: string | null; // null: never expires
  lastUsedAt: string | null;
}

export interface CreatedApiToken {
  info: ApiToken;
  token: string; // shown once
}

export interface OperatorUser {
  email: string;
  role: OperatorRole;
  disabled: boolean;
  createdAt: string;
}

export interface PendingInvite {
  id: string;
  email: string;
  role: OperatorRole;
  createdBy: string;
  createdAt: string;
  expiresAt: string;
}

export interface UsersResponse {
  users: OperatorUser[];
  invites: PendingInvite[];
}

// The token is returned only once; the dashboard turns it into a link.
export interface CreatedLink {
  id: string;
  kind: LinkKind;
  email: string;
  role: OperatorRole;
  expiresAt: string;
  token: string;
}

export interface AuthStatus {
  registrationOpen: boolean;
  setupRequired: boolean;
}

// ---- Apps ----
export interface AppSummary {
  appId: string; // fixed GUID, never changes for the app's lifetime
  name: string;
  env: string;
  createdAt: string; // ISO-8601 UTC
  lastSeenAt: string | null; // ISO-8601 UTC
  currentHealth: HealthStatus | null;
  status: "active" | "deleting";
  deleteJob: JobView | null; // progress while the app is being deleted
}

// ---- Shared value objects ----
export interface Percentiles {
  p50: number;
  p95: number;
  p99: number;
}

export interface StatusClasses {
  "1xx": number;
  "2xx": number;
  "3xx": number;
  "4xx": number;
  "5xx": number;
}

// ---- Overview ----
export interface HttpOverview {
  count: number;
  rpsLastMinute: number; // over the range's last minute
  rpsPeak: number; // the range's busiest minute
  errorRate5xx: number;
  errorRate4xx: number;
  latencyMs: Percentiles;
  statusClasses: StatusClasses;
}

export interface HealthSummary {
  status: HealthStatus;
  asOf: string;
}

export interface ResourceSummary {
  cpuPercentAvg: number | null;
  cpuPercentMax: number | null;
  workingSetBytesAvg: number | null;
  workingSetBytesMax: number | null;
}

export interface OverviewResponse {
  appId: string;
  from: string;
  to: string;
  http: HttpOverview;
  health: HealthSummary | null;
  resources: ResourceSummary | null;
  // Events the app's SDK dropped in the range because its queue was full; null when none.
  dropped?: { count: number; lastAt: string } | null;
}

// ---- HTTP ----
export interface HttpListItem {
  id: string;
  timestamp: string;
  path: string;
  route: string; // the route template ("/orders/{id}"), or the path with ids replaced by {id}
  method: string;
  statusCode: number;
  durationMs: number;
  traceId: string;
  environment?: string | null;
  release?: string | null;
  user?: EventUser | null;
}

// Set by the app with IMetriquee.SetUser (every field optional).
export interface EventUser {
  id?: string | null;
  email?: string | null;
  name?: string | null;
}

export interface HttpDetail extends HttpListItem {
  headers: Record<string, (string | null)[]>;
  requestSizeBytes: number | null;
  responseSizeBytes: number | null;
  requestBody: string | null;
  responseBody: string | null;
  host?: string | null;
  // What the SDK did with each body; null from older SDKs.
  requestBodyStatus?: BodyStatus | null;
  responseBodyStatus?: BodyStatus | null;
  requestContentType?: string | null;
  responseContentType?: string | null;
  tags?: Record<string, string> | null;
  // How many requests this sampled one stands for (1 / the SDK's sample rate); null when not sampled.
  weight?: number | null;
}

export type BodyStatus = "full" | "truncated" | "binary" | "too_large" | "unmaskable";

export interface EndpointAggregate {
  route: string; // template ("/orders/{id}"), or the normalized path when no routed endpoint ran
  method: string;
  count: number;
  statusClasses: StatusClasses;
  clientErrorPct: number; // share of 4xx answers, in percent
  serverErrorPct: number; // share of 5xx answers, in percent
  latencyMs: Percentiles;
  activeRps: number | null; // average over the minutes with requests; null once those minutes are no longer kept
  // Mean response body size in bytes; null when no request in the range reported one.
  avgResponseBytes?: number | null;
}

// ---- Exceptions ----
export interface EndpointRef {
  route: string | null;
  method: string | null;
}

export type IssueStatus = "open" | "resolved" | "ignored" | "regressed" | string;

export interface ExceptionGroup {
  groupId: string;
  type: string;
  message: string;
  count: number;
  firstSeen: string;
  lastSeen: string;
  affectedEndpoints: EndpointRef[];
  // Workflow state (M2).
  status: IssueStatus;
  assigneeEmail?: string | null;
  resolvedInRelease?: string | null;
  regressedInRelease?: string | null;
  ignoredUntil?: string | null;
  linkedIssueUrl?: string | null;
}

export interface IssueComment {
  author: string;
  text: string;
  at: string;
}

// Returned by the issue mutation endpoints (PATCH / comments).
export interface IssueView {
  status: IssueStatus;
  assigneeEmail: string | null;
  resolvedInRelease: string | null;
  regressedInRelease: string | null;
  resolvedAt: string | null;
  ignoredUntil: string | null;
  linkedIssueUrl: string | null;
  comments: IssueComment[];
  updatedAt: string | null;
  updatedBy: string | null;
}

export interface UpdateIssueRequest {
  status?: string | null; // open | resolved | ignored
  assignee?: string | null; // null = leave, "" = clear
  resolvedInRelease?: string | null;
  ignoredUntil?: string | null;
  linkedIssueUrl?: string | null;
}

export interface InnerExceptionView {
  type: string;
  message: string;
  stackTrace: string | null;
  innerException: InnerExceptionView | null;
}

export interface ExceptionOccurrence {
  id: string;
  timestamp: string;
  traceId: string;
  path: string | null;
  method: string | null;
  type: string;
  message: string;
  stackTrace: string;
  innerException: InnerExceptionView | null;
  environment?: string | null;
  release?: string | null;
  user?: EventUser | null;
  tags?: Record<string, string> | null;
  // Sent with IMetriquee.CaptureException (the app handled it) rather than unhandled.
  handled?: boolean;
}

export interface ExceptionGroupDetail {
  group: ExceptionGroup;
  occurrences: ExceptionOccurrence[];
  nextCursor: string | null;
  comments: IssueComment[];
}

// ---- Search (M3, Elasticsearch full-text over the log-events index) ----
export type SearchEventType = "http" | "exception" | "health" | "log" | string;

export interface SearchHit {
  id: string;
  timestamp: string;
  eventType: SearchEventType;
  traceId: string | null;
  path: string | null;
  method: string | null;
  statusCode: number | null;
  durationMs: number | null;
  exceptionType: string | null;
  exceptionMessage: string | null;
  environment: string | null;
  release: string | null;
  host: string | null;
  highlights: string[]; // HTML-marked (<em>…</em>) snippets from the matched text
  level?: string | null;
  category?: string | null;
}

// ---- Traces ----
export interface TraceResponse {
  traceId: string;
  httpEvents: HttpListItem[];
  exceptions: ExceptionOccurrence[];
  spans: Span[];
}

// One OpenTelemetry span of a trace (sent over OTLP).
export interface Span {
  spanId: string;
  parentSpanId: string | null;
  name: string;
  kind: "internal" | "server" | "client" | "producer" | "consumer" | string;
  start: string;
  durationMs: number;
  status: "unset" | "ok" | "error" | string;
  statusMessage: string | null;
  service: string | null;
  scope: string | null;
  environment: string | null;
  release: string | null;
  host: string | null;
  attributes: Record<string, string> | null;
  events: { timestamp: string; name: string; attributes: Record<string, string> | null }[] | null;
}

// ---- Metrics ----
export interface SeriesPoint {
  t: string;
  v: number | null;
}

export interface MetricsResponse {
  step: string;
  series: Record<string, SeriesPoint[]>;
}

export type MetricSeriesName = "cpu" | "memory" | "gc" | "threadpool" | "eventloop" | "rps";

// ---- Health ----
export interface HealthEntryView {
  status: HealthStatus;
  description: string | null;
  exceptionMessage: string | null;
  data: Record<string, unknown> | null;
  duration: string; // TimeSpan, e.g. "00:00:00.0050000"
  intervalSeconds: number | null; // how often the custom check runs
  lastCheckedAt: string | null; // ISO-8601 UTC, when the check last ran
}

export interface HealthSnapshot {
  status: HealthStatus;
  asOf: string;
  category: string;
  entries: Record<string, HealthEntryView>;
}

export interface HealthTimelinePoint {
  timestamp: string;
  category: string;
  status: HealthStatus;
  entries: Record<string, HealthStatus> | null; // per-check status at this sample
}

export interface HealthResponse {
  current: HealthSnapshot | null;
  timeline: HealthTimelinePoint[];
  nextCursor: string | null;
}

// ---- Dimensions (env / release filter values an app has reported) ----
export interface DimensionsResponse {
  environments: string[];
  releases: string[];
}

// ---- Alerting (M4) ----
export type ChannelType = "telegram" | "webhook" | string;
export type AlertSeverity = "info" | "warning" | "critical";

// Condition types a rule can watch (evaluation/firing lands in M5).
export const ALERT_CONDITIONS = [
  "new-exception-issue",
  "exception-regression",
  "health-degraded",
  "uptime-down",
  "tls-expiring",
  "slo-burn",
  "platform",
  "error-rate",
  "latency-p95",
  "no-data",
  "cpu",
  "memory",
] as const;
export type AlertConditionType = (typeof ALERT_CONDITIONS)[number] | string;

// Secrets (bot token, signing secret, header values) come back masked, e.g. "••••abcd";
// admins can fetch the full values (ChannelSecrets).
export interface ChannelConfigView {
  chatId: string | null;
  url: string | null;
  headers: Record<string, string> | null;
  botToken: string | null;
  secret: string | null;
}

export interface ChannelSecrets {
  botToken: string | null;
  secret: string | null;
  headers: Record<string, string> | null;
}

export interface AlertChannel {
  id: string;
  type: ChannelType;
  name: string;
  enabled: boolean;
  config: ChannelConfigView;
  createdAt: string;
  updatedAt: string;
  updatedBy: string | null;
}

export interface ChannelConfigRequest {
  botToken?: string | null;
  chatId?: string | null;
  url?: string | null;
  secret?: string | null;
  headers?: Record<string, string> | null;
}

export interface CreateChannelRequest {
  type: ChannelType;
  name: string;
  enabled?: boolean;
  config?: ChannelConfigRequest;
}

export interface UpdateChannelRequest {
  name?: string;
  enabled?: boolean;
  config?: ChannelConfigRequest;
}

export interface TestChannelResult {
  success: boolean;
  error: string | null;
}

export interface AlertRule {
  id: string;
  appId: string; // "*" = all apps
  name: string;
  enabled: boolean;
  conditionType: AlertConditionType;
  threshold: number | null;
  windowSeconds: number | null;
  environmentFilter: string | null;
  severity: AlertSeverity;
  channelIds: string[];
  cooldownSeconds: number;
  createdAt: string;
  updatedAt: string;
  updatedBy: string | null;
}

export interface CreateRuleRequest {
  appId?: string | null;
  name: string;
  enabled?: boolean;
  conditionType: string;
  threshold?: number | null;
  windowSeconds?: number | null;
  environmentFilter?: string | null;
  severity?: string | null;
  channelIds?: string[];
  cooldownSeconds?: number | null;
}

export interface UpdateRuleRequest {
  name?: string;
  enabled?: boolean;
  conditionType?: string;
  threshold?: number | null;
  windowSeconds?: number | null;
  environmentFilter?: string | null;
  severity?: string | null;
  channelIds?: string[];
  cooldownSeconds?: number | null;
}

// ---- Alert history (M5) ----
export interface AlertDelivery {
  channelId: string;
  channelName: string;
  type: ChannelType;
  success: boolean;
  error: string | null;
}

export interface AlertHistoryEntry {
  id: string;
  ruleId: string;
  ruleName: string;
  conditionType: AlertConditionType;
  severity: AlertSeverity;
  summary: string;
  observed: string | null;
  environment: string | null;
  isRecovery: boolean;
  firedAt: string; // ISO-8601 UTC
  deliveries: AlertDelivery[];
}

// ---- Admin ----
// Which build the Query API container is running. `version` is "0.0.0-dev" for
// anything not built from a release tag.
export interface VersionResponse {
  version: string;
  revision: string;
}

// Where apps send telemetry, and the connection string they need (the key goes where <api-key> is).
export interface ConnectionInfo {
  ingestUrl: string;
  connectionStringFormat: string;
  configKey: string;
}

// ---- Pagination envelope ----
export interface Paged<T> {
  items: T[];
  nextCursor: string | null;
}

// ---- Registration (POST /api/apps — added in Part B) ----
export interface RegisterAppRequest {
  name: string;
  env?: string;
  retention?: Retention;
}

// ---- Rename (PUT /api/apps/{appId}) ----
export interface UpdateAppRequest {
  name: string;
}

// One ingest key. The key itself is never returned again after creation — only its prefix.
export interface IngestKey {
  keyId: string;
  prefix: string; // e.g. "mq_live_3f9a"
  createdAt: string;
  revokedAt: string | null;
  lastUsedAt: string | null;
  active: boolean;
}

export interface RegisterAppResponse {
  appId: string;
  name: string;
  env: string;
  key: IngestKey;
  connectionString: string; // endpoint + full key — paste into the package config (returned once)
}

export interface CreatedKeyResponse {
  key: IngestKey;
  connectionString: string; // endpoint + full key (returned once)
}

// GET /api/system/dead-letters: messages the worker gave up on, per work queue (admins).
export interface DeadLetterQueue {
  queue: string; // e.g. "batch-logs.dlq"
  source: string; // the work queue it came from, e.g. "batch-logs"
  messages: number;
}

// ---- System status (GET /api/system/status, superadmins; refreshed server-side every 10 s) ----
export type SystemLevel = "ok" | "warning" | "critical" | "unknown";

export interface SystemProblem {
  key: string; // stable, e.g. "service:ingest-api", "mongo", "host-disk"
  component: string;
  status: SystemLevel;
  message: string;
}

export interface SystemInstance {
  instance: string; // container host name (an address when it did not answer)
  status: SystemLevel;
  latencyMs?: number | null;
  version?: string | null;
  uptimeSeconds?: number | null;
  cpuPercent?: number | null;
  memoryBytes?: number | null;
  lastProcessedAt?: string | null; // workers: last batch stored
  failingChecks: string[];
  message?: string | null;
}

export interface SystemService {
  name: string; // ingest-api | query-api | worker-service | dashboard
  status: SystemLevel;
  instances: SystemInstance[];
  message?: string | null;
}

export interface SystemQueue {
  queue: string;
  messages: number;
  consumers: number;
  deadLetter: boolean;
}

export interface SystemHostNow {
  sampledAt: string;
  cpuPercent: number;
  cpuCount: number;
  memoryUsedBytes: number;
  memoryTotalBytes: number;
  diskUsedBytes: number;
  diskTotalBytes: number;
  diskPercent: number;
  load1: number;
  load5: number;
  load15: number;
  uptimeSeconds: number;
}

// 5-minute averages over the last 24 hours; cpu, memory and disk in %.
export interface SystemHostPoint {
  t: string;
  cpu: number;
  memory: number;
  disk: number;
  load1: number;
}

export interface SystemStatus {
  checkedAt: string;
  status: SystemLevel;
  problems: SystemProblem[];
  services: SystemService[];
  mongo: {
    status: SystemLevel;
    latencyMs?: number | null;
    version?: string | null;
    dataBytes?: number | null;
    storageBytes?: number | null;
    collections?: number | null;
    connections?: number | null;
    connectionsAvailable?: number | null;
    message?: string | null;
  };
  elasticsearch: {
    status: SystemLevel;
    latencyMs?: number | null;
    clusterStatus?: string | null;
    nodes?: number | null;
    diskPercent?: number | null;
    diskUsedBytes?: number | null;
    diskTotalBytes?: number | null;
    indices?: number | null;
    indexBytes?: number | null;
    documents?: number | null;
    message?: string | null;
  };
  rabbitMq: { status: SystemLevel; queues: SystemQueue[]; message?: string | null };
  jobs: {
    status: SystemLevel;
    scheduled: {
      name: string;
      startedAt?: string | null;
      finishedAt?: string | null;
      succeeded?: boolean | null;
      summary?: string | null;
    }[];
    jobs: { type: string; lastFinishedAt?: string | null; lastStatus?: string | null; lastError?: string | null }[];
    active: number;
  };
  host: { status: SystemLevel; now?: SystemHostNow | null; history: SystemHostPoint[]; message?: string | null };
}

// ---- System logs (GET /api/system/logs, superadmins): the platform services' own log entries ----
export type PlatformService = "ingest-api" | "query-api" | "worker-service";

export interface SystemLogEntry {
  id: string;
  timestamp: string;
  service: PlatformService | string;
  instance: string; // container host name; tells replicas of a scaled worker apart
  level: LogLevel | string;
  category: string;
  message: string;
  exceptionType?: string | null;
  exception?: string | null; // the whole exception: type, message, stack trace, inner exceptions
  eventId?: number | null;
  traceId?: string | null;
}

// Who did what on the platform (superadmins), kept one year.
export interface AuditEntry {
  id: string;
  at: string;
  action: string; // "auth.login", "user.role_changed", "app.key_created", …
  actor?: string | null; // the operator's email; null for a failed sign-in to an unknown account
  target?: string | null; // email, app id, key id or channel id
  details?: Record<string, string | null> | null;
  ip?: string | null;
  userAgent?: string | null;
}

// ---- Logs ----
export type LogLevel = "Trace" | "Debug" | "Information" | "Warning" | "Error" | "Critical";

export interface LogEntry {
  id: string;
  timestamp: string;
  level: LogLevel | string;
  category: string;
  message: string;
  messageTemplate?: string | null;
  eventId?: number | null;
  eventName?: string | null;
  properties?: Record<string, string | null> | null;
  exceptionType?: string | null;
  exception?: string | null;
  traceId?: string | null;
  spanId?: string | null;
  environment?: string | null;
  release?: string | null;
  host?: string | null;
}

// ---- App settings ----
export interface LogLevelRule {
  category: string; // "" = every category no other rule matches
  level: string; // Trace … Critical, or None (send nothing)
}

export interface LogLevelsConfig {
  version: number;
  isDefault: boolean;
  rules: LogLevelRule[];
}

// Days each kind of an app's telemetry is kept; null = without limit.
export interface Retention {
  http: number | null;
  exceptions: number | null;
  metrics: number | null;
  health: number | null;
  logs: number | null;
}

export type JobStatus = "queued" | "running" | "done" | "failed";

export interface JobView {
  id: string;
  type: "retention-apply" | "app-delete" | string;
  appId: string;
  status: JobStatus;
  stepsDone: number;
  stepsTotal: number;
  currentStep: string | null;
  error: string | null;
  createdAt: string;
  finishedAt: string | null;
}

export interface AppRetention {
  retention: Retention;
  job: JobView | null;
}

// GET /api/storage (Settings → Storage). Sizes are estimates.
export interface AppStorage {
  appId: string;
  name: string;
  env: string;
  retention: Retention;
  mongoDocs: number;
  mongoBytes: number;
  searchDocs: number;
  searchBytes: number;
  job: JobView | null;
}

export interface StorageResponse {
  defaults: Retention;
  apps: AppStorage[];
  totals: { mongoDocs: number; mongoBytes: number; searchDocs: number; searchBytes: number };
  searchAvailable: boolean;
}

// GET/PUT /api/apps/{appId}/search-settings
export interface SearchSettings {
  includeBodies: boolean;
}

// GET /api/apps/{appId}/http/series: a point for every step bucket. Latency is null where there
// were no requests (drawn as a gap, not as 0).
export interface HttpSeriesPoint {
  t: string;
  count: number;
  errors4xx: number;
  errors5xx: number;
  p50: number | null;
  p95: number | null;
  p99: number | null;
}

export interface HttpSeriesResponse {
  step: string;
  points: HttpSeriesPoint[];
}

// ---- Uptime checks (per app) ----
export interface UptimeCheck {
  id: string;
  name: string;
  url: string;
  method: "GET" | "HEAD" | string;
  intervalSeconds: number;
  timeoutSeconds: number;
  expectedStatusMin: number;
  expectedStatusMax: number;
  keyword: string | null;
  maxLatencyMs: number | null;
  enabled: boolean;
  status: "pending" | "up" | "down" | string;
  statusSince: string | null;
  lastCheckedAt: string | null;
  lastStatusCode: number | null;
  lastLatencyMs: number | null;
  lastError: string | null;
  certExpiresAt: string | null;
  uptime24h: number | null;
  uptime7d: number | null;
  uptime30d: number | null;
}

export interface UptimeCheckInput {
  name: string;
  url: string;
  method: string;
  intervalSeconds: number;
  timeoutSeconds: number;
  expectedStatusMin: number;
  expectedStatusMax: number;
  keyword: string | null;
  maxLatencyMs: number | null;
  enabled: boolean;
}

export interface UptimeHistory {
  runs: { at: string; up: boolean; statusCode: number | null; latencyMs: number | null; error: string | null }[];
  outages: { startedAt: string; endedAt: string | null; reason: string | null }[];
}

// ---- SLOs (per app, over its own requests) ----
export interface Slo {
  id: string;
  name: string;
  kind: "availability" | "latency" | string;
  objectivePercent: number;
  latencyMs: number | null;
  windowDays: number;
  route: string | null;
  method: string | null;
  environment: string | null;
  requests: number;
  badRequests: number;
  compliancePercent: number | null;
  budgetRemainingPercent: number | null;
  burnRate1h: number | null;
  series:
    { t: string; budgetRemainingPercent: number | null; compliancePercent: number | null; requests: number }[] | null;
}

export interface SloInput {
  name: string;
  kind: string;
  objectivePercent: number;
  latencyMs: number | null;
  windowDays: number;
  route: string | null;
  method: string | null;
  environment: string | null;
}
