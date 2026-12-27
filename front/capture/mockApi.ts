// Drop-in replacement for src/lib/api.ts, used only by vite.capture.config.ts.
//
// The real app is rendered unmodified for screenshots; this module simply
// answers every Query API call from the fixture set instead of over the network.
// Nothing here reaches the production bundle — the alias is only applied by the
// capture config.

import { resolveFixture } from "./fixtures";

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

// Download links (CSV/JSON export) are never followed during capture.
export function buildUrl(path: string, _query?: Query): string {
  return path;
}

// The app renders past the AuthGate because GET /api/auth/me answers with the
// fixture operator (see fixtures.ts); there is no client-side token to seed.

function respond<T>(method: string, path: string, query?: Query): Promise<T> {
  const data = resolveFixture(method, path, query);
  if (data === undefined) {
    return Promise.reject(new ApiError(404, "No fixture", `capture/fixtures.ts has no entry for ${method} ${path}`));
  }
  // Resolved on a microtask rather than a timer: React Query settles immediately
  // so the capture script never races a loading skeleton.
  return Promise.resolve(data as T);
}

export const api = {
  get: <T>(path: string, query?: Query, _signal?: AbortSignal) => respond<T>("GET", path, query),
  post: <T>(path: string, _body?: unknown, _signal?: AbortSignal) => respond<T>("POST", path),
  put: <T>(path: string, _body?: unknown, _signal?: AbortSignal) => respond<T>("PUT", path),
  patch: <T>(path: string, _body?: unknown, _signal?: AbortSignal) => respond<T>("PATCH", path),
  del: <T>(path: string, _signal?: AbortSignal) => respond<T>("DELETE", path),
};
