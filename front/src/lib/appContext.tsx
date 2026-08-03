// Global UI state shared by the shell and every data hook: theme, the selected
// time range, and auto-refresh. Auto-refresh polls by invalidating React Query
// (each hook recomputes its from/to window at fetch time, so the window advances).

import { createContext, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { useQueryClient } from "@tanstack/react-query";
import { resolvePalette, type Palette } from "./format";
import { DEFAULT_RANGE, type RangeKey } from "./time";

type Theme = "dark" | "light";

interface AppContextValue {
  theme: Theme;
  toggleTheme: () => void;
  range: RangeKey;
  setRange: (r: RangeKey) => void;
  // Global telemetry filters: "" means "all". Persisted like the range and applied across screens.
  env: string;
  setEnv: (v: string) => void;
  release: string;
  setRelease: (v: string) => void;
  autoRefresh: boolean;
  toggleAutoRefresh: () => void;
  refreshNow: () => void;
}

const AppContext = createContext<AppContextValue | null>(null);

const REFRESH_MS = 10_000;

function readTheme(): Theme {
  // Meta's system is built on a white canvas, so light is the default.
  return (localStorage.getItem("metriquee.theme") as Theme) || "light";
}
function readRange(): RangeKey {
  return (localStorage.getItem("metriquee.range") as RangeKey) || DEFAULT_RANGE;
}

export function AppProvider({ children }: { children: ReactNode }) {
  const qc = useQueryClient();
  const [theme, setTheme] = useState<Theme>(readTheme);
  const [range, setRangeState] = useState<RangeKey>(readRange);
  const [env, setEnvState] = useState<string>(() => localStorage.getItem("metriquee.env") || "");
  const [release, setReleaseState] = useState<string>(() => localStorage.getItem("metriquee.release") || "");
  const [autoRefresh, setAutoRefresh] = useState<boolean>(
    () => localStorage.getItem("metriquee.autoRefresh") !== "false",
  );

  // Apply theme to the document root so CSS variables switch.
  useEffect(() => {
    document.documentElement.setAttribute("data-theme", theme);
    localStorage.setItem("metriquee.theme", theme);
  }, [theme]);

  const refreshNow = useRef(() => qc.invalidateQueries());
  refreshNow.current = () => qc.invalidateQueries();

  useEffect(() => {
    if (!autoRefresh) return;
    const id = setInterval(() => refreshNow.current(), REFRESH_MS);
    return () => clearInterval(id);
  }, [autoRefresh]);

  const value = useMemo<AppContextValue>(
    () => ({
      theme,
      toggleTheme: () => setTheme((t) => (t === "dark" ? "light" : "dark")),
      range,
      setRange: (r) => {
        setRangeState(r);
        localStorage.setItem("metriquee.range", r);
      },
      env,
      setEnv: (v) => {
        setEnvState(v);
        localStorage.setItem("metriquee.env", v);
      },
      release,
      setRelease: (v) => {
        setReleaseState(v);
        localStorage.setItem("metriquee.release", v);
      },
      autoRefresh,
      toggleAutoRefresh: () =>
        setAutoRefresh((a) => {
          localStorage.setItem("metriquee.autoRefresh", String(!a));
          return !a;
        }),
      refreshNow: () => refreshNow.current(),
    }),
    [theme, range, env, release, autoRefresh],
  );

  return <AppContext.Provider value={value}>{children}</AppContext.Provider>;
}

export function useApp(): AppContextValue {
  const ctx = useContext(AppContext);
  if (!ctx) throw new Error("useApp must be used within AppProvider");
  return ctx;
}

// Concrete chart colors for the current theme; recomputed whenever the theme flips.
export function usePalette(): Palette {
  const { theme } = useApp();
  return useMemo(() => resolvePalette(), [theme]);
}
