import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { assistants, forgetConsent, pendingConsent, reachableFromInternet, rememberConsent } from "./mcpConnect";

function memoryStorage(): Storage {
  const map = new Map<string, string>();
  return {
    getItem: (k: string) => map.get(k) ?? null,
    setItem: (k: string, v: string) => void map.set(k, v),
    removeItem: (k: string) => void map.delete(k),
  } as Storage;
}

const at = (pathname: string, search = "") => ({ pathname, search }) as Location;

describe("a consent request waiting for sign-in", () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it("comes back with its query, until it is handled", () => {
    const storage = memoryStorage();
    rememberConsent(at("/connect/authorize", "?client_id=a&state=b"), storage);
    expect(pendingConsent(storage)).toBe("/connect/authorize?client_id=a&state=b");
    forgetConsent(storage);
    expect(pendingConsent(storage)).toBeNull();
  });

  it("is not kept for other pages and lapses after ten minutes", () => {
    const storage = memoryStorage();
    rememberConsent(at("/apps"), storage);
    expect(pendingConsent(storage)).toBeNull();
    rememberConsent(at("/connect/authorize", "?a=1"), storage);
    vi.advanceTimersByTime(10 * 60_000);
    expect(pendingConsent(storage)).toBeNull();
  });
});

describe("assistants", () => {
  it("puts the address into every ready-made setup", () => {
    const url = "https://m.example.com/mcp";
    for (const a of assistants(url).filter((x) => !x.cloud)) {
      expect(a.snippet!.code).toContain(url);
      expect(a.tokenSnippet!.code).toContain("Bearer YOUR_API_TOKEN");
    }
    expect(JSON.parse(assistants(url).find((a) => a.key === "cursor")!.snippet!.code)).toEqual({
      mcpServers: { metriquee: { url } },
    });
  });
});

describe("reachableFromInternet", () => {
  it.each([
    ["https://metriquee.example.com/mcp", true],
    ["https://203.0.113.5/mcp", true],
    ["http://metriquee.example.com/mcp", false],
    ["https://localhost:8380/mcp", false],
    ["https://192.168.1.50/mcp", false],
    ["https://172.20.0.4/mcp", false],
    ["https://metriquee.lan/mcp", false],
    ["https://[::1]/mcp", false],
    ["not a url", false],
  ])("%s → %s", (url, expected) => expect(reachableFromInternet(url)).toBe(expected));
});
