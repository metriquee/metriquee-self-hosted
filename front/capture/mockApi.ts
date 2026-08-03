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

// Seed an operator session before React mounts so the app renders past the
// AuthGate. Runs at module load, which the app imports on its first render path.
try {
  localStorage.setItem("metriquee.operatorToken", "capture-session");
  localStorage.setItem("metriquee.userEmail", "operator@example.com");
} catch {
  /* non-browser context (type-check only) */
}

function respond<T>(method: string, path: string): Promise<T> {
  const data = resolveFixture(method, path);
  if (data === undefined) {
    return Promise.reject(
      new ApiError(404, "No fixture", `capture/fixtures.ts has no entry for ${method} ${path}`),
    );
  }
  // Resolved on a microtask rather than a timer: React Query settles immediately
  // so the capture script never races a loading skeleton.
  return Promise.resolve(data as T);
}

export const api = {
  get: <T,>(path: string, _query?: Query, _signal?: AbortSignal) => respond<T>("GET", path),
  post: <T,>(path: string, _body?: unknown, _signal?: AbortSignal) => respond<T>("POST", path),
  put: <T,>(path: string, _body?: unknown, _signal?: AbortSignal) => respond<T>("PUT", path),
  patch: <T,>(path: string, _body?: unknown, _signal?: AbortSignal) => respond<T>("PATCH", path),
  del: <T,>(path: string, _signal?: AbortSignal) => respond<T>("DELETE", path),
};
