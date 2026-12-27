// React Query hooks — one per Query API resource. Each computes its from/to
// window from the shared range at fetch time, so auto-refresh advances the window.

import {
  useInfiniteQuery,
  useMutation,
  useQuery,
  useQueryClient,
  type UseInfiniteQueryResult,
} from "@tanstack/react-query";
import { ApiError, api, buildUrl, type Query } from "./api";
import { useApp } from "./appContext";
import { queryClient } from "./queryClient";
import { rangeToFromTo, suggestStep, type RangeKey } from "./time";
import type {
  AlertChannel,
  AlertHistoryEntry,
  AlertRule,
  ApiToken,
  AppRetention,
  AppSummary,
  AuditEntry,
  AuthRequest,
  AuthResponse,
  AuthStatus,
  ChannelSecrets,
  ConnectionInfo,
  CreateChannelRequest,
  CreatedApiToken,
  CreatedKeyResponse,
  CreatedLink,
  CreateRuleRequest,
  DeadLetterQueue,
  DimensionsResponse,
  EndpointAggregate,
  ExceptionGroup,
  ExceptionGroupDetail,
  HealthResponse,
  HttpDetail,
  HttpListItem,
  HttpSeriesResponse,
  IngestKey,
  InviteInfo,
  IssueView,
  JobView,
  LogEntry,
  LogLevelRule,
  LogLevelsConfig,
  McpConnection,
  McpConsent,
  McpInfo,
  McpSettings,
  McpSettingsBody,
  Me,
  MetricSeriesName,
  MetricsResponse,
  OperatorRole,
  OperatorUser,
  OverviewResponse,
  Paged,
  RegisterAppRequest,
  RegisterAppResponse,
  Retention,
  SearchHit,
  SearchSettings,
  SessionInfo,
  Slo,
  SloInput,
  SsoSettings,
  SsoStatus,
  StorageResponse,
  SystemLogEntry,
  SystemStatus,
  TestChannelResult,
  TraceResponse,
  UpdateChannelRequest,
  UpdateIssueRequest,
  UpdateRuleRequest,
  UptimeCheck,
  UptimeCheckInput,
  UptimeHistory,
  UsersResponse,
  VersionResponse,
} from "./types";

// Signs the dashboard in or out in the query cache: "me" is the session state, and everything else
// cached belongs to whoever was signed in before.
export async function refreshSession(): Promise<void> {
  queryClient.removeQueries({ predicate: (q) => q.queryKey[0] !== "me" });
  await queryClient.invalidateQueries({ queryKey: ["me"] });
}

export function markSignedOut(): void {
  queryClient.removeQueries({ predicate: (q) => q.queryKey[0] !== "me" });
  queryClient.setQueryData(["me"], null);
}

// The server set the session cookie; asking who is signed in flips the route gate into the app.
export function useLogin() {
  return useMutation({
    mutationFn: (body: AuthRequest) => api.post<AuthResponse>("/api/auth/login", body),
    onSuccess: () => refreshSession(),
  });
}

// Registration is only open for the very first account (it becomes the superadmin) unless the
// server re-opens it with AllowRegistration.
export function useAuthStatus() {
  return useQuery({
    queryKey: ["auth-status"],
    queryFn: () => api.get<AuthStatus>("/api/auth/status"),
  });
}

// Whether the sign-in screen offers single sign-on.
export function useSsoStatus() {
  return useQuery({
    queryKey: ["sso-status"],
    queryFn: () => api.get<SsoStatus>("/api/auth/sso"),
  });
}

export function useSsoSettings(enabled: boolean) {
  return useQuery({
    queryKey: ["sso-settings"],
    queryFn: ({ signal }) => api.get<SsoSettings>("/api/settings/sso", undefined, signal),
    enabled,
  });
}

export function useSaveSsoSettings() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: Omit<SsoSettings, "redirectUri" | "updatedAt" | "updatedBy">) =>
      api.put<SsoSettings>("/api/settings/sso", body),
    onSuccess: (saved) => {
      qc.setQueryData(["sso-settings"], saved);
      qc.invalidateQueries({ queryKey: ["sso-status"] });
    },
  });
}

export function useRegister() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: AuthRequest) => api.post<AuthResponse>("/api/auth/register", body),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ["auth-status"] });
      return refreshSession();
    },
  });
}

// The signed-in operator and role, or null when nobody is signed in. Every role reads everything;
// admin manages apps, keys, alerts and the exception workflow; superadmin also manages users.
export function useMe() {
  return useQuery({
    queryKey: ["me"],
    queryFn: async ({ signal }): Promise<Me | null> => {
      try {
        return await api.get<Me>("/api/auth/me", undefined, signal);
      } catch (e) {
        if (e instanceof ApiError && e.status === 401) return null;
        throw e;
      }
    },
    staleTime: 60_000,
  });
}

export function useRole() {
  const role = useMe().data?.role;
  return {
    role,
    canEdit: role === "admin" || role === "superadmin",
    isSuperAdmin: role === "superadmin",
  };
}

// ---- One-time links (invite, password reset) ----
export function useInviteInfo(token: string) {
  return useQuery({
    queryKey: ["invite", token],
    queryFn: ({ signal }) => api.get<InviteInfo>(`/api/auth/invites/${encodeURIComponent(token)}`, undefined, signal),
    retry: false,
  });
}

// Accepting signs the new account in, like a login.
export function useAcceptInvite(token: string) {
  return useMutation({
    mutationFn: (password: string) =>
      api.post<AuthResponse>(`/api/auth/invites/${encodeURIComponent(token)}/accept`, { password }),
    onSuccess: () => {
      window.history.replaceState(null, "", "/");
      return refreshSession();
    },
  });
}

// ---- The signed-in operator's password and sessions ----
export function useChangePassword() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: { currentPassword: string; newPassword: string }) => api.post<void>("/api/auth/password", body),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["sessions"] }),
  });
}

export function useSessions() {
  return useQuery({
    queryKey: ["sessions"],
    queryFn: ({ signal }) => api.get<SessionInfo[]>("/api/auth/sessions", undefined, signal),
  });
}

export function useRevokeSession() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => api.del<void>(`/api/auth/sessions/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["sessions"] }),
  });
}

// Ends every session, this one too, so the dashboard returns to sign-in.
export function useSignOutEverywhere() {
  return useMutation({
    mutationFn: () => api.del<void>("/api/auth/sessions"),
    onSuccess: () => markSignedOut(),
  });
}

// Personal API tokens for scripts ("Authorization: Bearer").
export function useApiTokens() {
  return useQuery({
    queryKey: ["apiTokens"],
    queryFn: ({ signal }) => api.get<ApiToken[]>("/api/auth/tokens", undefined, signal),
  });
}

export function useCreateApiToken() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: { name: string; expiresInDays: number | null; readOnly: boolean }) =>
      api.post<CreatedApiToken>("/api/auth/tokens", body),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["apiTokens"] }),
  });
}

export function useRevokeApiToken() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => api.del<void>(`/api/auth/tokens/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["apiTokens"] }),
  });
}

// ---- MCP (AI assistants) ----
export function useMcpInfo() {
  return useQuery({
    queryKey: ["mcp"],
    queryFn: ({ signal }) => api.get<McpInfo>("/api/mcp", undefined, signal),
  });
}

export function useMcpSettings() {
  return useQuery({
    queryKey: ["mcp-settings"],
    queryFn: ({ signal }) => api.get<McpSettings>("/api/settings/mcp", undefined, signal),
  });
}

export function useSaveMcpSettings() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: McpSettingsBody) => api.put<McpSettings>("/api/settings/mcp", body),
    onSuccess: (saved) => {
      qc.setQueryData(["mcp-settings"], saved);
      qc.invalidateQueries({ queryKey: ["mcp"] });
    },
  });
}

// "all": everyone's connections (superadmins); "own": what the signed-in user connected.
export function useMcpConnections(scope: "all" | "own") {
  return useQuery({
    queryKey: ["mcp-connections", scope],
    queryFn: ({ signal }) =>
      api.get<McpConnection[]>(
        scope === "all" ? "/api/settings/mcp/connections" : "/api/mcp/connections",
        undefined,
        signal,
      ),
  });
}

export function useRevokeMcpConnection(scope: "all" | "own") {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ kind, id }: McpConnection) =>
      api.del<void>(scope === "all" ? `/api/settings/mcp/connections/${kind}/${id}` : `/api/mcp/connections/${id}`),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ["mcp-connections"] });
      qc.invalidateQueries({ queryKey: ["apiTokens"] });
    },
  });
}

// `request` is the OAuth query the assistant opened the browser with.
export function useMcpConsent(request: Record<string, string>) {
  return useQuery({
    queryKey: ["mcp-consent", request],
    queryFn: ({ signal }) => api.get<McpConsent>("/api/oauth/consent", request, signal),
    retry: false,
  });
}

export function useDecideMcpConsent() {
  return useMutation({
    mutationFn: ({ request, ...choice }: { request: Record<string, string>; approve: boolean; readOnly: boolean }) =>
      api.post<{ redirectUrl: string }>("/api/oauth/consent", {
        ...choice,
        clientId: request.client_id,
        redirectUri: request.redirect_uri,
        responseType: request.response_type,
        codeChallenge: request.code_challenge,
        codeChallengeMethod: request.code_challenge_method,
        state: request.state,
        scope: request.scope,
        resource: request.resource,
      }),
  });
}

// ---- Users (superadmin) ----
export function useUsers(enabled: boolean) {
  return useQuery({
    queryKey: ["users"],
    queryFn: ({ signal }) => api.get<UsersResponse>("/api/users", undefined, signal),
    enabled,
  });
}

export function useCreateInvite() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: { email: string; role: OperatorRole }) => api.post<CreatedLink>("/api/users/invites", body),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["users"] }),
  });
}

export function useCancelInvite() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => api.del<void>(`/api/users/invites/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["users"] }),
  });
}

export function useCreateResetLink() {
  return useMutation({
    mutationFn: (email: string) => api.post<CreatedLink>(`/api/users/${encodeURIComponent(email)}/reset-link`),
  });
}

export function useUpdateUser() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ email, ...body }: { email: string; role?: OperatorRole; disabled?: boolean }) =>
      api.patch<OperatorUser>(`/api/users/${encodeURIComponent(email)}`, body),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["users"] }),
  });
}

export function useDeleteUser() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (email: string) => api.del<void>(`/api/users/${encodeURIComponent(email)}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["users"] }),
  });
}

// Revoke the session server-side, then clear local credentials and cached data either way.
export function useLogout() {
  return useMutation({
    mutationFn: () => api.post<void>("/api/auth/logout"),
    onSettled: () => markSignedOut(),
  });
}

export interface HttpFilters {
  path?: string; // prefix of the raw path
  route?: string; // exact route (from Endpoints)
  method?: string;
  status?: string;
  minDuration?: number;
  user?: string; // the id or email the app set with IMetriquee.SetUser
  tag?: string; // key:value set with IMetriquee.SetTag
}

// Registered apps. Apps being deleted are left out unless asked for (the Apps page shows their
// progress); the list polls while any deletion runs.
export function useApps({ includeDeleting = false }: { includeDeleting?: boolean } = {}) {
  return useQuery({
    queryKey: ["apps"],
    queryFn: ({ signal }) => api.get<AppSummary[]>("/api/apps", undefined, signal),
    select: includeDeleting ? undefined : (apps: AppSummary[]) => apps.filter((a) => a.status !== "deleting"),
    refetchInterval: (q) => (q.state.data?.some((a) => a.status === "deleting") ? 2000 : false),
  });
}

// Distinct environment / release values the app has reported — populates the global filter pickers.
export function useDimensions(appId: string | undefined) {
  return useQuery({
    queryKey: ["dimensions", appId],
    queryFn: ({ signal }) => api.get<DimensionsResponse>(`/api/apps/${appId}/dimensions`, undefined, signal),
    enabled: !!appId,
  });
}

export function useOverview(appId: string) {
  const { range, env, release } = useApp();
  return useQuery({
    queryKey: ["overview", appId, range, env, release],
    queryFn: ({ signal }) => {
      const { from, to } = rangeToFromTo(range);
      return api.get<OverviewResponse>(`/api/apps/${appId}/overview`, { from, to, env, release }, signal);
    },
    enabled: !!appId,
  });
}

export function useHttpList(
  appId: string,
  filters: HttpFilters,
): UseInfiniteQueryResult<{ pages: Paged<HttpListItem>[] }, Error> {
  const { range, env, release } = useApp();
  return useInfiniteQuery({
    queryKey: ["http", appId, range, env, release, filters],
    initialPageParam: undefined as string | undefined,
    queryFn: ({ pageParam, signal }) => {
      const q: Query = { ...httpQuery(range, env, release, filters), cursor: pageParam, limit: 50 };
      return api.get<Paged<HttpListItem>>(`/api/apps/${appId}/http`, q, signal);
    },
    getNextPageParam: (last) => last.nextCursor ?? undefined,
    enabled: !!appId,
  });
}

export function useHttpDetail(appId: string, eventId: string | null) {
  return useQuery({
    queryKey: ["httpDetail", appId, eventId],
    queryFn: ({ signal }) => api.get<HttpDetail>(`/api/apps/${appId}/http/${eventId}`, undefined, signal),
    enabled: !!appId && !!eventId,
  });
}

export function useEndpoints(appId: string) {
  const { range, env, release } = useApp();
  return useQuery({
    queryKey: ["endpoints", appId, range, env, release],
    queryFn: ({ signal }) => {
      const { from, to } = rangeToFromTo(range);
      return api.get<EndpointAggregate[]>(`/api/apps/${appId}/endpoints`, { from, to, env, release }, signal);
    },
    enabled: !!appId,
  });
}

export interface ExceptionFilters {
  type?: string;
  path?: string;
  status?: string; // open | resolved | ignored | regressed | unresolved
  assignee?: string;
}

export function useExceptions(appId: string, filters: ExceptionFilters = {}) {
  const { range, env, release } = useApp();
  return useInfiniteQuery({
    queryKey: ["exceptions", appId, range, env, release, filters],
    initialPageParam: undefined as string | undefined,
    queryFn: ({ pageParam, signal }) => {
      const q: Query = { ...exceptionsQuery(range, env, release, filters), cursor: pageParam, limit: 50 };
      return api.get<Paged<ExceptionGroup>>(`/api/apps/${appId}/exceptions`, q, signal);
    },
    getNextPageParam: (last) => last.nextCursor ?? undefined,
    enabled: !!appId,
  });
}

export function useExceptionGroup(appId: string, groupId: string) {
  const { range, env, release } = useApp();
  return useQuery({
    queryKey: ["exceptionGroup", appId, groupId, range, env, release],
    queryFn: ({ signal }) => {
      const { from, to } = rangeToFromTo(range);
      return api.get<ExceptionGroupDetail>(
        `/api/apps/${appId}/exceptions/${groupId}`,
        { from, to, env, release, limit: 50 },
        signal,
      );
    },
    enabled: !!appId && !!groupId,
  });
}

// Update an exception issue's workflow state (status / assignee / etc.), then refresh the affected views.
export function useUpdateIssue(appId: string) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ groupId, body }: { groupId: string; body: UpdateIssueRequest }) =>
      api.patch<IssueView>(`/api/apps/${appId}/exceptions/${groupId}`, body),
    onSuccess: (_data, { groupId }) => {
      qc.invalidateQueries({ queryKey: ["exceptionGroup", appId, groupId] });
      qc.invalidateQueries({ queryKey: ["exceptions", appId] });
    },
  });
}

export function useAddComment(appId: string) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ groupId, text }: { groupId: string; text: string }) =>
      api.post<IssueView>(`/api/apps/${appId}/exceptions/${groupId}/comments`, { text }),
    onSuccess: (_data, { groupId }) => qc.invalidateQueries({ queryKey: ["exceptionGroup", appId, groupId] }),
  });
}

export interface SearchFilters {
  q?: string;
  types?: string[]; // http, exception, log, health; all when absent
  minLevel?: string; // log hits of this level and above
  path?: string;
  method?: string;
  status?: string;
  traceId?: string;
}

// Full-text + filterable search over the Elasticsearch log-events index. `enabled` lets the page hold
// off until the operator has actually entered a query or filter (avoids an unscoped match-all on mount).
export function useSearch(
  appId: string,
  filters: SearchFilters,
  enabled = true,
): UseInfiniteQueryResult<{ pages: Paged<SearchHit>[] }, Error> {
  const { range, env, release } = useApp();
  return useInfiniteQuery({
    queryKey: ["search", appId, range, env, release, filters],
    initialPageParam: undefined as string | undefined,
    queryFn: ({ pageParam, signal }) => {
      const { from, to } = rangeToFromTo(range);
      const q: Query = {
        from,
        to,
        env,
        release,
        q: filters.q,
        type: filters.types?.join(","),
        minLevel: filters.minLevel,
        path: filters.path,
        method: filters.method,
        status: filters.status,
        traceId: filters.traceId,
        cursor: pageParam,
        limit: 50,
      };
      return api.get<Paged<SearchHit>>(`/api/apps/${appId}/search`, q, signal);
    },
    getNextPageParam: (last) => last.nextCursor ?? undefined,
    enabled: !!appId && enabled,
  });
}

export function useTrace(appId: string, traceId: string) {
  return useQuery({
    queryKey: ["trace", appId, traceId],
    queryFn: ({ signal }) => api.get<TraceResponse>(`/api/apps/${appId}/traces/${traceId}`, undefined, signal),
    enabled: !!appId && !!traceId,
  });
}

export function useMetrics(appId: string, series: MetricSeriesName[]) {
  const { range, env, release } = useApp();
  return useQuery({
    queryKey: ["metrics", appId, range, env, release, series],
    queryFn: ({ signal }) => {
      const { from, to } = rangeToFromTo(range);
      return api.get<MetricsResponse>(
        `/api/apps/${appId}/metrics`,
        { from, to, env, release, series: series.join(","), step: suggestStep(range) },
        signal,
      );
    },
    enabled: !!appId,
  });
}

// Requests over time (count, errors, latency percentiles per step), optionally for one route.
export function useHttpSeries(appId: string, filter: { route?: string; method?: string } = {}) {
  const { range, env, release } = useApp();
  return useQuery({
    queryKey: ["httpSeries", appId, range, env, release, filter],
    queryFn: ({ signal }) => {
      const { from, to } = rangeToFromTo(range);
      return api.get<HttpSeriesResponse>(
        `/api/apps/${appId}/http/series`,
        { from, to, env, release, route: filter.route, method: filter.method, step: suggestStep(range) },
        signal,
      );
    },
    enabled: !!appId,
  });
}

export function useHealth(appId: string) {
  const { range, env, release } = useApp();
  return useQuery({
    queryKey: ["health", appId, range, env, release],
    queryFn: ({ signal }) => {
      const { from, to } = rangeToFromTo(range);
      return api.get<HealthResponse>(`/api/apps/${appId}/health`, { from, to, env, release, limit: 200 }, signal);
    },
    enabled: !!appId,
  });
}

export interface LogFilters {
  minLevel?: string;
  category?: string;
  q?: string;
  traceId?: string;
  prop?: string; // name=value
}

// The app's ILogger entries, newest first. In live mode the first page is refetched every 3 s; the
// window is recomputed at fetch time, so it moves with the clock.
export function useLogs(
  appId: string,
  filters: LogFilters,
  live = false,
): UseInfiniteQueryResult<{ pages: Paged<LogEntry>[] }, Error> {
  const { range, env, release } = useApp();
  return useInfiniteQuery({
    queryKey: ["logs", appId, range, env, release, filters],
    initialPageParam: undefined as string | undefined,
    queryFn: ({ pageParam, signal }) => {
      const q: Query = { ...logsQuery(range, env, release, filters), cursor: pageParam, limit: 100 };
      return api.get<Paged<LogEntry>>(`/api/apps/${appId}/logs`, q, signal);
    },
    getNextPageParam: (last) => last.nextCursor ?? undefined,
    refetchInterval: live ? 3000 : false,
    enabled: !!appId,
  });
}

// The platform's own status (superadmins). Polled every 15 s by the page and the global banner alike:
// one query key, so they share the request.
export function useSystemStatus(enabled = true) {
  return useQuery({
    queryKey: ["systemStatus"],
    queryFn: ({ signal }) => api.get<SystemStatus>("/api/system/status", undefined, signal),
    refetchInterval: 15_000,
    enabled,
  });
}

export interface SystemLogFilters {
  service?: string;
  minLevel?: string;
  q?: string;
}

// The platform services' own logs, newest first; `live` refetches every 5 s.
export function useSystemLogs(
  filters: SystemLogFilters,
  live = false,
  enabled = true,
): UseInfiniteQueryResult<{ pages: Paged<SystemLogEntry>[] }, Error> {
  const { range } = useApp();
  return useInfiniteQuery({
    queryKey: ["systemLogs", range, filters],
    initialPageParam: undefined as string | undefined,
    queryFn: ({ pageParam, signal }) => {
      const { from, to } = rangeToFromTo(range);
      return api.get<Paged<SystemLogEntry>>(
        "/api/system/logs",
        { from, to, ...filters, cursor: pageParam, limit: 100 },
        signal,
      );
    },
    getNextPageParam: (last) => last.nextCursor ?? undefined,
    refetchInterval: live ? 5000 : false,
    enabled,
  });
}

export interface AuditFilters {
  days: number; // how far back: 1–365
  actor?: string;
  action?: string; // a full action name or a group ("user")
}

// The platform's audit log (superadmins), newest first. Its own period, since it is kept a year.
export function useAuditLog(
  filters: AuditFilters,
  enabled = true,
): UseInfiniteQueryResult<{ pages: Paged<AuditEntry>[] }, Error> {
  return useInfiniteQuery({
    queryKey: ["auditLog", filters],
    initialPageParam: undefined as string | undefined,
    queryFn: ({ pageParam, signal }) => {
      const now = Date.now();
      const { days, ...rest } = filters;
      return api.get<Paged<AuditEntry>>(
        "/api/system/audit",
        {
          from: new Date(now - days * 86_400_000).toISOString(),
          to: new Date(now).toISOString(),
          ...rest,
          cursor: pageParam,
          limit: 100,
        },
        signal,
      );
    },
    getNextPageParam: (last) => last.nextCursor ?? undefined,
    enabled,
  });
}

export function useLogCategories(appId: string) {
  const { range } = useApp();
  return useQuery({
    queryKey: ["logCategories", appId, range],
    queryFn: ({ signal }) => {
      const { from, to } = rangeToFromTo(range);
      return api.get<string[]>(`/api/apps/${appId}/logs/categories`, { from, to }, signal);
    },
    enabled: !!appId,
    staleTime: 60_000,
  });
}

// ---- Alerting (M4) ----
export function useChannels() {
  return useQuery({
    queryKey: ["alertChannels"],
    queryFn: ({ signal }) => api.get<AlertChannel[]>("/api/alerts/channels", undefined, signal),
  });
}

export function useCreateChannel() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: CreateChannelRequest) => api.post<AlertChannel>("/api/alerts/channels", body),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["alertChannels"] }),
  });
}

export function useUpdateChannel() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, body }: { id: string; body: UpdateChannelRequest }) =>
      api.put<AlertChannel>(`/api/alerts/channels/${id}`, body),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["alertChannels"] }),
  });
}

export function useDeleteChannel() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => api.del<void>(`/api/alerts/channels/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["alertChannels"] }),
  });
}

// ---- Failed (dead-lettered) messages, admins only ----
export function useDeadLetters() {
  return useQuery({
    queryKey: ["deadLetters"],
    queryFn: ({ signal }) => api.get<DeadLetterQueue[]>("/api/system/dead-letters", undefined, signal),
    refetchInterval: 30_000,
  });
}

export function useRequeueDeadLetters() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (queue: string) =>
      api.post<{ requeued: number }>(`/api/system/dead-letters/${encodeURIComponent(queue)}/requeue`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["deadLetters"] }),
  });
}

// Fires a test message; does not mutate cache. Returns the per-attempt result.
// The full secret values behind the masked ones (admins only).
export function useRevealChannelSecrets() {
  return useMutation({
    mutationFn: (id: string) => api.get<ChannelSecrets>(`/api/alerts/channels/${id}/secrets`),
  });
}

export function useTestChannel() {
  return useMutation({
    mutationFn: (id: string) => api.post<TestChannelResult>(`/api/alerts/channels/${id}/test`),
  });
}

export function useRules() {
  return useQuery({
    queryKey: ["alertRules"],
    queryFn: ({ signal }) => api.get<AlertRule[]>("/api/alerts/rules", undefined, signal),
  });
}

export function useCreateRule() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: CreateRuleRequest) => api.post<AlertRule>("/api/alerts/rules", body),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["alertRules"] }),
  });
}

export function useUpdateRule() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, body }: { id: string; body: UpdateRuleRequest }) =>
      api.put<AlertRule>(`/api/alerts/rules/${id}`, body),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["alertRules"] }),
  });
}

export function useDeleteRule() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => api.del<void>(`/api/alerts/rules/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["alertRules"] }),
  });
}

// App-scoped fired/recovered alert history, most-recent-first, paged via cursor.
export function useAlertHistory(appId: string): UseInfiniteQueryResult<{ pages: Paged<AlertHistoryEntry>[] }, Error> {
  const { range } = useApp();
  return useInfiniteQuery({
    queryKey: ["alertHistory", appId, range],
    initialPageParam: undefined as string | undefined,
    queryFn: ({ pageParam, signal }) => {
      const { from, to } = rangeToFromTo(range);
      return api.get<Paged<AlertHistoryEntry>>(
        `/api/apps/${appId}/alerts/history`,
        { from, to, cursor: pageParam, limit: 50 },
        signal,
      );
    },
    getNextPageParam: (last) => last.nextCursor ?? undefined,
    enabled: !!appId,
  });
}

// Every app's retention and estimated storage; polls while a retention job runs.
export function useStorage() {
  return useQuery({
    queryKey: ["storage"],
    queryFn: ({ signal }) => api.get<StorageResponse>("/api/storage", undefined, signal),
    refetchInterval: (q) => (q.state.data?.apps.some((a) => a.job) ? 3000 : false),
  });
}

// The running build. Fixed for the life of a container, so it never refetches —
// a `docker compose up -d` that swaps the image reloads the page anyway.
export function useVersion() {
  return useQuery({
    queryKey: ["version"],
    queryFn: ({ signal }) => api.get<VersionResponse>("/api/version", undefined, signal),
    staleTime: Infinity,
    gcTime: Infinity,
    retry: false,
  });
}

// Settings → Connection. The address follows the one the browser used, so it is fetched per visit.
export function useConnection() {
  return useQuery({
    queryKey: ["connection"],
    queryFn: ({ signal }) => api.get<ConnectionInfo>("/api/connection", undefined, signal),
    staleTime: Infinity,
  });
}

export function useRegisterApp() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: RegisterAppRequest) => api.post<RegisterAppResponse>("/api/apps", body),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["apps"] }),
  });
}

export function useRenameApp() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ appId, name }: { appId: string; name: string }) =>
      api.put<{ appId: string; name: string; env: string }>(`/api/apps/${appId}`, { name }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["apps"] }),
  });
}

export function useAppKeys(appId: string) {
  return useQuery({
    queryKey: ["appKeys", appId],
    queryFn: ({ signal }) => api.get<IngestKey[]>(`/api/apps/${appId}/keys`, undefined, signal),
  });
}

export function useCreateKey(appId: string) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: () => api.post<CreatedKeyResponse>(`/api/apps/${appId}/keys`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["appKeys", appId] }),
  });
}

export function useRevokeKey(appId: string) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (keyId: string) => api.del<IngestKey>(`/api/apps/${appId}/keys/${keyId}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["appKeys", appId] }),
  });
}

// The app's log-level rules: which ILogger entries its SDK sends (read by the SDK every 60 s).
export function useLogLevels(appId: string) {
  return useQuery({
    queryKey: ["logLevels", appId],
    queryFn: ({ signal }) => api.get<LogLevelsConfig>(`/api/apps/${appId}/log-levels`, undefined, signal),
    enabled: !!appId,
  });
}

export function useSaveLogLevels(appId: string) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (rules: LogLevelRule[] | null) =>
      rules === null
        ? api.del<LogLevelsConfig>(`/api/apps/${appId}/log-levels`)
        : api.put<LogLevelsConfig>(`/api/apps/${appId}/log-levels`, { rules }),
    onSuccess: (data) => qc.setQueryData(["logLevels", appId], data),
  });
}

// Whether the app's bodies are written to the search index.
export function useSearchSettings(appId: string) {
  return useQuery({
    queryKey: ["searchSettings", appId],
    queryFn: ({ signal }) => api.get<SearchSettings>(`/api/apps/${appId}/search-settings`, undefined, signal),
    enabled: !!appId,
  });
}

export function useSaveSearchSettings(appId: string) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (includeBodies: boolean) =>
      api.put<SearchSettings>(`/api/apps/${appId}/search-settings`, { includeBodies }),
    onSuccess: (data) => qc.setQueryData(["searchSettings", appId], data),
  });
}

// The retention a new app starts from.
export function useRetentionDefaults() {
  return useQuery({
    queryKey: ["retentionDefaults"],
    queryFn: ({ signal }) => api.get<Retention>("/api/settings/retention-defaults", undefined, signal),
  });
}

export function useSaveRetentionDefaults() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (r: Retention) => api.put<Retention>("/api/settings/retention-defaults", r),
    onSuccess: (data) => {
      qc.setQueryData(["retentionDefaults"], data);
      qc.invalidateQueries({ queryKey: ["storage"] });
    },
  });
}

const jobActive = (job: { status: string } | null | undefined) => job?.status === "queued" || job?.status === "running";

// The app's retention and the job applying its latest change; polls while that job runs.
export function useAppRetention(appId: string) {
  return useQuery({
    queryKey: ["appRetention", appId],
    queryFn: ({ signal }) => api.get<AppRetention>(`/api/apps/${appId}/retention`, undefined, signal),
    enabled: !!appId,
    refetchInterval: (q) => (jobActive(q.state.data?.job) ? 2000 : false),
  });
}

export function useSaveAppRetention(appId: string) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (r: Retention) => api.put<AppRetention>(`/api/apps/${appId}/retention`, r),
    onSuccess: (data) => {
      qc.setQueryData(["appRetention", appId], data);
      qc.invalidateQueries({ queryKey: ["storage"] });
    },
  });
}

// Deleting needs the app's exact name as confirmation; the server answers with the cleanup job.
export function useDeleteApp() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ appId, name }: { appId: string; name: string }) =>
      api.del<JobView>(`/api/apps/${appId}?confirm=${encodeURIComponent(name)}`),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ["apps"] });
      qc.invalidateQueries({ queryKey: ["storage"] });
    },
  });
}

// ---- Uptime checks and SLOs (per app) ----
export function useUptimeChecks(appId: string) {
  return useQuery({
    queryKey: ["uptime", appId],
    queryFn: ({ signal }) => api.get<UptimeCheck[]>(`/api/apps/${appId}/uptime`, undefined, signal),
    refetchInterval: 30_000,
    enabled: !!appId,
  });
}

export function useUptimeHistory(appId: string, checkId: string | null, hours: number) {
  return useQuery({
    queryKey: ["uptimeHistory", appId, checkId, hours],
    queryFn: ({ signal }) => api.get<UptimeHistory>(`/api/apps/${appId}/uptime/${checkId}/history`, { hours }, signal),
    enabled: !!appId && !!checkId,
    refetchInterval: 60_000,
  });
}

export function useSaveUptimeCheck(appId: string) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, body }: { id?: string; body: UptimeCheckInput }) =>
      id
        ? api.put<UptimeCheck>(`/api/apps/${appId}/uptime/${id}`, body)
        : api.post<UptimeCheck>(`/api/apps/${appId}/uptime`, body),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["uptime", appId] }),
  });
}

export function useDeleteUptimeCheck(appId: string) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => api.del<void>(`/api/apps/${appId}/uptime/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["uptime", appId] }),
  });
}

export function useSlos(appId: string) {
  return useQuery({
    queryKey: ["slos", appId],
    queryFn: ({ signal }) => api.get<Slo[]>(`/api/apps/${appId}/slos`, undefined, signal),
    refetchInterval: 60_000,
    enabled: !!appId,
  });
}

export function useSlo(appId: string, id: string | null) {
  return useQuery({
    queryKey: ["slo", appId, id],
    queryFn: ({ signal }) => api.get<Slo>(`/api/apps/${appId}/slos/${id}`, undefined, signal),
    enabled: !!appId && !!id,
    refetchInterval: 60_000,
  });
}

export function useSaveSlo(appId: string) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, body }: { id?: string; body: SloInput }) =>
      id ? api.put<Slo>(`/api/apps/${appId}/slos/${id}`, body) : api.post<Slo>(`/api/apps/${appId}/slos`, body),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ["slos", appId] });
      qc.invalidateQueries({ queryKey: ["slo", appId] });
    },
  });
}

export function useDeleteSlo(appId: string) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => api.del<void>(`/api/apps/${appId}/slos/${id}`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["slos", appId] }),
  });
}

// ---- The list filters as Query API parameters (the lists and their CSV/JSON export share them) ----
type Scope = string | null | undefined;

function httpQuery(range: RangeKey, env: Scope, release: Scope, f: HttpFilters): Query {
  const { from, to } = rangeToFromTo(range);
  return {
    from,
    to,
    env,
    release,
    path: f.path,
    route: f.route,
    method: f.method,
    status: f.status,
    minDuration: f.minDuration,
    user: f.user,
    tag: f.tag,
  };
}

function exceptionsQuery(range: RangeKey, env: Scope, release: Scope, f: ExceptionFilters): Query {
  const { from, to } = rangeToFromTo(range);
  return { from, to, env, release, type: f.type, path: f.path, status: f.status, assignee: f.assignee };
}

function logsQuery(range: RangeKey, env: Scope, release: Scope, f: LogFilters): Query {
  const { from, to } = rangeToFromTo(range);
  return {
    from,
    to,
    env,
    release,
    minLevel: f.minLevel,
    category: f.category,
    q: f.q,
    traceId: f.traceId,
    prop: f.prop,
  };
}

export type ExportFormat = "csv" | "json";

// A download link for the list as it is filtered now (up to 100,000 rows). The time window is taken when the
// link is built, so call it on click.
export function useExportUrl(
  kind: "http" | "exceptions" | "logs",
  appId: string,
  filters: HttpFilters | ExceptionFilters | LogFilters,
): (format: ExportFormat) => string {
  const { range, env, release } = useApp();
  return (format) => {
    const q =
      kind === "http"
        ? httpQuery(range, env, release, filters as HttpFilters)
        : kind === "exceptions"
          ? exceptionsQuery(range, env, release, filters as ExceptionFilters)
          : logsQuery(range, env, release, filters as LogFilters);
    return buildUrl(`/api/apps/${appId}/${kind}/export`, { ...q, format });
  };
}
