// Errors the dashboard hits in the browser go to System logs (service "dashboard"), so an
// operator sees a broken page without asking the user for the browser console.

import { api, ApiError } from "./api";

const MAX_PER_PAGE_LOAD = 10;
const sent = new Set<string>();

export interface ReportedError {
  name?: string;
  message: string;
  stack?: string;
}

export function reportClientError(error: unknown, componentStack?: string | null): void {
  // Failed API calls are already shown on the page and logged by the Query API.
  if (error instanceof ApiError) return;
  const e = asError(error);
  const key = `${e.name}|${e.message}|${e.stack?.slice(0, 300)}`;
  if (sent.has(key) || sent.size >= MAX_PER_PAGE_LOAD) return;
  sent.add(key);
  api
    .post("/api/client-errors", {
      name: e.name,
      message: e.message,
      stack: e.stack,
      componentStack: componentStack ?? undefined,
      path: window.location.pathname,
    })
    .catch(() => {
      /* reporting is best effort: a failure here must not raise another error */
    });
}

export function asError(error: unknown): ReportedError {
  if (error instanceof Error) return { name: error.name, message: error.message || String(error), stack: error.stack };
  if (typeof error === "string") return { name: "Error", message: error };
  try {
    return { name: "Error", message: JSON.stringify(error) ?? String(error) };
  } catch {
    return { name: "Error", message: String(error) };
  }
}

// Errors no boundary catches: event handlers, timers, promises nobody awaited.
export function reportUncaughtErrors(): void {
  window.addEventListener("error", (e) => reportClientError(e.error ?? e.message));
  window.addEventListener("unhandledrejection", (e) => reportClientError(e.reason));
}
