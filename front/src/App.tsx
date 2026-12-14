import { useEffect } from "react";
import { BrowserRouter, Navigate, Route, Routes } from "react-router-dom";
import { AppShell } from "./components/AppShell";
import { markSignedOut, useApps, useMe } from "./lib/hooks";
import { onSignedOut } from "./lib/auth";
import { ProblemBanner, Spinner } from "./components/ui";
import { AuthGate } from "./pages/AuthGate";
import { OverviewPage } from "./pages/OverviewPage";
import { RequestsPage } from "./pages/RequestsPage";
import { EndpointsPage } from "./pages/EndpointsPage";
import { ExceptionsPage } from "./pages/ExceptionsPage";
import { ExceptionDetailPage } from "./pages/ExceptionDetailPage";
import { SearchPage } from "./pages/SearchPage";
import { LogsPage } from "./pages/LogsPage";
import { AppSettingsPage } from "./pages/AppSettingsPage";
import { AlertHistoryPage } from "./pages/AlertHistoryPage";
import { MetricsPage } from "./pages/MetricsPage";
import { HealthPage } from "./pages/HealthPage";
import { UptimePage } from "./pages/UptimePage";
import { SlosPage } from "./pages/SlosPage";
import { TracePage } from "./pages/TracePage";
import { AppsPage } from "./pages/AppsPage";
import { AlertsPage } from "./pages/AlertsPage";
import { SettingsPage } from "./pages/SettingsPage";
import { SystemLogsPage } from "./pages/SystemLogsPage";
import { AuditLogPage } from "./pages/AuditLogPage";
import { SystemStatusPage } from "./pages/SystemStatusPage";
import { LinkPage, linkTokenFromLocation } from "./pages/LinkPage";

function RootRedirect() {
  const { data: apps } = useApps();
  const first = apps?.[0]?.appId;
  return <Navigate to={first ? `/apps/${first}/overview` : "/apps"} replace />;
}

export function App() {
  const me = useMe();
  // A 401 on any API call means the session ended: back to sign-in.
  useEffect(() => onSignedOut(markSignedOut), []);

  // A one-time invite or reset link wins over everything, signed in or not.
  const linkToken = linkTokenFromLocation();
  if (linkToken) return <LinkPage token={linkToken} />;
  if (me.isLoading)
    return (
      <FullPage>
        <Spinner size={22} />
      </FullPage>
    );
  if (me.error)
    return (
      <FullPage>
        <ProblemBanner error={me.error} onRetry={() => me.refetch()} />
      </FullPage>
    );
  if (!me.data) return <AuthGate />;

  return (
    <BrowserRouter>
      <Routes>
        <Route element={<AppShell />}>
          <Route path="/" element={<RootRedirect />} />
          <Route path="/apps" element={<AppsPage />} />
          <Route path="/alerts" element={<AlertsPage />} />
          <Route path="/settings" element={<SettingsPage />} />
          <Route path="/system" element={<SystemStatusPage />} />
          <Route path="/system/logs" element={<SystemLogsPage />} />
          <Route path="/system/audit" element={<AuditLogPage />} />
          <Route path="/apps/:appId/overview" element={<OverviewPage />} />
          <Route path="/apps/:appId/requests" element={<RequestsPage />} />
          <Route path="/apps/:appId/endpoints" element={<EndpointsPage />} />
          <Route path="/apps/:appId/exceptions" element={<ExceptionsPage />} />
          <Route path="/apps/:appId/exceptions/:groupId" element={<ExceptionDetailPage />} />
          <Route path="/apps/:appId/search" element={<SearchPage />} />
          <Route path="/apps/:appId/logs" element={<LogsPage />} />
          <Route path="/apps/:appId/settings" element={<AppSettingsPage />} />
          <Route path="/apps/:appId/alerts/history" element={<AlertHistoryPage />} />
          <Route path="/apps/:appId/metrics" element={<MetricsPage />} />
          <Route path="/apps/:appId/health" element={<HealthPage />} />
          <Route path="/apps/:appId/uptime" element={<UptimePage />} />
          <Route path="/apps/:appId/slos" element={<SlosPage />} />
          <Route path="/apps/:appId/traces/:traceId" element={<TracePage />} />
          <Route path="*" element={<RootRedirect />} />
        </Route>
      </Routes>
    </BrowserRouter>
  );
}

function FullPage({ children }: { children: React.ReactNode }) {
  return (
    <div
      style={{
        height: "100vh",
        display: "flex",
        alignItems: "center",
        justifyContent: "center",
        background: "var(--bg)",
        padding: 24,
      }}
    >
      <div style={{ maxWidth: 480, width: "100%", display: "flex", justifyContent: "center" }}>{children}</div>
    </div>
  );
}
