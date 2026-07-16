// Thin fetch wrapper for the Query API: attaches the operator Bearer token,
// parses RFC7807 problem+json errors into a typed ApiError, and clears the token
// on 401 so the UI falls back to the AuthGate (login / register).

import { QUERY_API_BASE, clearToken, getToken } from "./auth";

export class ApiError extends Error {
  readonly status: number;
  readonly title: string;
  readonly detail?: string;
  constructor(status: number, title: string, detail?: string) {
    super(detail || title || `HTTP ${status}`);
    this.name = "ApiError";
    this.status = status;
    this.title = title;
    this.detail = detail;
  }
}

type QueryValue = string | number | boolean | null | undefined;
export type Query = Record<string, QueryValue>;

function buildUrl(path: string, query?: Query): string {
  const url = new URL(QUERY_API_BASE + path);
  if (query) {
    for (const [k, v] of Object.entries(query)) {
      if (v === null || v === undefined || v === "") continue;
      url.searchParams.set(k, String(v));
    }
  }
  return url.toString();
}

async function parseError(res: Response): Promise<ApiError> {
  let title = res.statusText || "Request failed";
  let detail: string | undefined;
  try {
    const body = await res.json();
    if (body && typeof body === "object") {
      title = body.title ?? title;
      detail = body.detail ?? undefined;
    }
  } catch {
    /* non-JSON error body */
  }
  return new ApiError(res.status, title, detail);
}

async function request<T>(
  method: string,
  path: string,
  opts: { query?: Query; body?: unknown; signal?: AbortSignal } = {},
): Promise<T> {
  const token = getToken();
  const headers: Record<string, string> = { Accept: "application/json" };
  if (token) headers.Authorization = `Bearer ${token}`;
  if (opts.body !== undefined) headers["Content-Type"] = "application/json";

  const res = await fetch(buildUrl(path, opts.query), {
    method,
    headers,
    signal: opts.signal,
    body: opts.body !== undefined ? JSON.stringify(opts.body) : undefined,
  });

  // A 401 from a normal API call means the session expired — drop it so the UI returns to login.
  // Auth endpoints are exempt: their 401 ("invalid email or password") must reach the form.
  if (res.status === 401 && !path.startsWith("/api/auth/")) {
    clearToken();
    throw new ApiError(401, "Unauthorized", "Your session has expired. Please sign in again.");
  }
  if (!res.ok) throw await parseError(res);
  if (res.status === 204) return undefined as T;
  return (await res.json()) as T;
}

export const api = {
  get: <T>(path: string, query?: Query, signal?: AbortSignal) =>
    request<T>("GET", path, { query, signal }),
  post: <T>(path: string, body?: unknown, signal?: AbortSignal) =>
    request<T>("POST", path, { body, signal }),
  put: <T>(path: string, body?: unknown, signal?: AbortSignal) =>
    request<T>("PUT", path, { body, signal }),
  patch: <T>(path: string, body?: unknown, signal?: AbortSignal) =>
    request<T>("PATCH", path, { body, signal }),
  del: <T>(path: string, signal?: AbortSignal) =>
    request<T>("DELETE", path, { signal }),
};
