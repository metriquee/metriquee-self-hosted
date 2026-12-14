import { useEffect } from "react";
import { Outlet, useParams } from "react-router-dom";
import { useApps } from "../lib/hooks";
import { Sidebar } from "./Sidebar";
import { SystemBanner } from "./SystemBanner";
import { TopBar } from "./TopBar";
import { ProblemBanner, Spinner } from "./ui";

const LAST_APP_KEY = "metriquee.lastApp";

export function AppShell() {
  const { appId } = useParams();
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
      <Sidebar appId={resolvedAppId} />
      <main style={{ display: "flex", flexDirection: "column", minWidth: 0, minHeight: 0 }}>
        <SystemBanner />
        <TopBar apps={apps ?? []} appId={resolvedAppId} />
        <div style={{ flex: 1, overflow: "auto", minHeight: 0, position: "relative" }}>
          {isLoading ? (
            <div style={{ display: "flex", alignItems: "center", justifyContent: "center", height: "100%" }}>
              <Spinner size={26} />
            </div>
          ) : error ? (
            <div style={{ padding: 22 }}>
              <ProblemBanner error={error} onRetry={() => refetch()} />
            </div>
          ) : (
            <Outlet />
          )}
        </div>
      </main>
    </div>
  );
}
