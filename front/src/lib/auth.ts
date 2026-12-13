// Operator session. After sign-in the Query API sets an httpOnly, SameSite=Strict cookie that the
// browser sends with every /api request; page scripts never see the session token. Whether someone is
// signed in is therefore asked of the server (GET /api/auth/me, see useMe), not read from storage.

type Listener = () => void;
const listeners = new Set<Listener>();

// Called when the API answers 401 to a normal request: the session ended (expired, revoked, signed
// out elsewhere), so the dashboard returns to sign-in.
export function notifySignedOut(): void {
  listeners.forEach((l) => l());
}

export function onSignedOut(listener: Listener): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

// Where the browser reaches the Query API: always the origin the dashboard was
// loaded from. nginx proxies /api/ to the query-api container (see nginx.conf)
// and the Vite dev server proxies the same path (see vite.config.ts), so a phone
// or laptop opening http://<lan-ip>:3000 calls that same host instead of its own
// localhost — no rebuild, no CORS, nothing baked into the bundle.
export const QUERY_API_BASE: string = window.location.origin;
