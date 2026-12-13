import { BrowserRouter, Navigate, Route, Routes } from "react-router-dom";
import { AppShell } from "./components/AppShell";
import { useApps, useToken } from "./lib/hooks";
import { AuthGate } from "./pages/AuthGate";
import { OverviewPage } from "./pages/OverviewPage";
import { RequestsPage } from "./pages/RequestsPage";
import { EndpointsPage } from "./pages/EndpointsPage";
import { ExceptionsPage } from "./pages/ExceptionsPage";
import { ExceptionDetailPage } from "./pages/ExceptionDetailPage";
import { SearchPage } from "./pages/SearchPage";
import { AlertHistoryPage } from "./pages/AlertHistoryPage";
import { MetricsPage } from "./pages/MetricsPage";
import { HealthPage } from "./pages/HealthPage";
import { TracePage } from "./pages/TracePage";
import { AppsPage } from "./pages/AppsPage";
import { AlertsPage } from "./pages/AlertsPage";
import { SettingsPage } from "./pages/SettingsPage";
import { LinkPage, linkTokenFromLocation } from "./pages/LinkPage";

function RootRedirect() {
  const { data: apps } = useApps();
  const first = apps?.[0]?.appId;
  return <Navigate to={first ? `/apps/${first}/overview` : "/apps"} replace />;
}

export function App() {
  const token = useToken();
  // A one-time invite or reset link wins over everything, signed in or not.
  const linkToken = linkTokenFromLocation();
  if (linkToken) return <LinkPage token={linkToken} />;
  if (!token) return <AuthGate />;

  return (
    <BrowserRouter>
      <Routes>
        <Route element={<AppShell />}>
          <Route path="/" element={<RootRedirect />} />
          <Route path="/apps" element={<AppsPage />} />
          <Route path="/alerts" element={<AlertsPage />} />
          <Route path="/settings" element={<SettingsPage />} />
          <Route path="/apps/:appId/overview" element={<OverviewPage />} />
          <Route path="/apps/:appId/requests" element={<RequestsPage />} />
          <Route path="/apps/:appId/endpoints" element={<EndpointsPage />} />
          <Route path="/apps/:appId/exceptions" element={<ExceptionsPage />} />
          <Route path="/apps/:appId/exceptions/:groupId" element={<ExceptionDetailPage />} />
          <Route path="/apps/:appId/search" element={<SearchPage />} />
          <Route path="/apps/:appId/alerts/history" element={<AlertHistoryPage />} />
          <Route path="/apps/:appId/metrics" element={<MetricsPage />} />
          <Route path="/apps/:appId/health" element={<HealthPage />} />
          <Route path="/apps/:appId/traces/:traceId" element={<TracePage />} />
          <Route path="*" element={<RootRedirect />} />
        </Route>
      </Routes>
    </BrowserRouter>
  );
}
