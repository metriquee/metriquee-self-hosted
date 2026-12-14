// Global UI state shared by the shell and every data hook: theme, the selected
// time range, and auto-refresh. Auto-refresh polls by invalidating React Query
// (each hook recomputes its from/to window at fetch time, so the window advances).

import { createContext, useContext, useEffect, useMemo, useState, type ReactNode } from "react";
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
  const theme = (localStorage.getItem("metriquee.theme") as Theme) || "light";
  applyTheme(theme);
  return theme;
}

// Switch the CSS variables at once, before the next render: the chart palette is read from them while rendering.
function applyTheme(theme: Theme) {
  document.documentElement.setAttribute("data-theme", theme);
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

  useEffect(() => {
    localStorage.setItem("metriquee.theme", theme);
  }, [theme]);

  useEffect(() => {
    if (!autoRefresh) return;
    const id = setInterval(() => qc.invalidateQueries(), REFRESH_MS);
    return () => clearInterval(id);
  }, [autoRefresh, qc]);

  const value = useMemo<AppContextValue>(
    () => ({
      theme,
      toggleTheme: () => {
        const next = theme === "dark" ? "light" : "dark";
        applyTheme(next);
        setTheme(next);
      },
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
      refreshNow: () => qc.invalidateQueries(),
    }),
    [theme, range, env, release, autoRefresh, qc],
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
  // resolvePalette reads the CSS variables the theme switches, so it must rerun when the theme does.
  // eslint-disable-next-line react-hooks/exhaustive-deps
  return useMemo(() => resolvePalette(), [theme]);
}
