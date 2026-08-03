// Operator session storage. After email/password login the Query API issues an opaque
// session token; we send it on every /api request as `Authorization: Bearer <token>`.
// This is a self-hosted dashboard, so the token (and the signed-in email, for display)
// live in localStorage.

const TOKEN_KEY = "metriquee.operatorToken";
const EMAIL_KEY = "metriquee.userEmail";

// Lightweight pub/sub so React can react to token changes (login / 401 logout).
type Listener = (token: string | null) => void;
const listeners = new Set<Listener>();

export function getToken(): string | null {
  return localStorage.getItem(TOKEN_KEY);
}

export function setToken(token: string): void {
  localStorage.setItem(TOKEN_KEY, token.trim());
  listeners.forEach((l) => l(getToken()));
}

export function clearToken(): void {
  localStorage.removeItem(TOKEN_KEY);
  localStorage.removeItem(EMAIL_KEY);
  listeners.forEach((l) => l(null));
}

export function getEmail(): string | null {
  return localStorage.getItem(EMAIL_KEY);
}

export function setEmail(email: string): void {
  localStorage.setItem(EMAIL_KEY, email);
}

export function onTokenChange(listener: Listener): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

// Where the browser reaches the Query API: always the origin the dashboard was
// loaded from. nginx proxies /api/ to the query-api container (see nginx.conf)
// and the Vite dev server proxies the same path (see vite.config.ts), so a phone
// or laptop opening http://<lan-ip>:3000 calls that same host instead of its own
// localhost — no rebuild, no CORS, nothing baked into the bundle.
export const QUERY_API_BASE: string = window.location.origin;
