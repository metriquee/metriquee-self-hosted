import { useEffect } from "react";
import { Outlet, useLocation, useParams } from "react-router-dom";
import { useApps } from "../lib/hooks";
import { Sidebar } from "./Sidebar";
import { SystemBanner } from "./SystemBanner";
import { TopBar } from "./TopBar";
import { ErrorBoundary } from "./ErrorBoundary";
import { ProblemBanner, Spinner } from "./ui";

const LAST_APP_KEY = "metriquee.lastApp";

export function AppShell() {
  const { appId } = useParams();
  const { pathname } = useLocation();
  const { data: apps, isLoading, error, refetch } = useApps();

  // Remember the last app we drilled into so the sidebar/topbar stay anchored
  // on the non-scoped /apps and /settings pages.
  useEffect(() => {
    if (appId) localStorage.setItem(LAST_APP_KEY, appId);
  }, [appId]);

  const resolvedAppId = appId ?? localStorage.getItem(LAST_APP_KEY) ?? apps?.[0]?.appId;

  return (
    <div
      style={{
        display: "grid",
        gridTemplateColumns: "244px 1fr",
        height: "100vh",
        width: "100%",
        background: "var(--bg)",
        color: "var(--text)",
        overflow: "hidden",
      }}
    >
      <a href="#main" className="skip-link">
        Skip to content
      </a>
      <Sidebar appId={resolvedAppId} />
      <main style={{ display: "flex", flexDirection: "column", minWidth: 0, minHeight: 0 }}>
        <SystemBanner />
        <TopBar apps={apps ?? []} appId={resolvedAppId} />
        <div id="main" tabIndex={-1} style={{ flex: 1, overflow: "auto", minHeight: 0, position: "relative" }}>
          {isLoading ? (
            <div style={{ display: "flex", alignItems: "center", justifyContent: "center", height: "100%" }}>
              <Spinner size={26} />
            </div>
          ) : error ? (
            <div style={{ padding: 22 }}>
              <ProblemBanner error={error} onRetry={() => refetch()} />
            </div>
          ) : (
            // A page that throws shows its own fallback; moving to another page clears it.
            <ErrorBoundary level="page" resetKey={pathname}>
              <Outlet />
            </ErrorBoundary>
          )}
        </div>
      </main>
    </div>
  );
}
