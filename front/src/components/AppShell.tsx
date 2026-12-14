import { useEffect, useRef, useState } from "react";
import { Outlet, useLocation, useParams } from "react-router-dom";
import { useApps } from "../lib/hooks";
import { Sidebar } from "./Sidebar";
import { SystemBanner } from "./SystemBanner";
import { TopBar } from "./TopBar";
import { ErrorBoundary } from "./ErrorBoundary";
import { ProblemBanner, Spinner } from "./ui";
import css from "./AppShell.module.css";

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

  // Below 1024 px the sidebar is a menu over the page (AppShell.module.css): the menu button opens it;
  // a link, Esc or a press outside closes it. While it is open the page behind is inert.
  const [menuOpen, setMenuOpen] = useState(false);
  const [menuPath, setMenuPath] = useState(pathname);
  if (menuPath !== pathname) {
    setMenuPath(pathname);
    setMenuOpen(false);
  }
  const page = useRef<HTMLElement>(null);
  const sidebar = useRef<HTMLElement>(null);
  const wasOpen = useRef(false);
  useEffect(() => {
    if (page.current) page.current.inert = menuOpen;
    if (!menuOpen) {
      // Closed with Esc or a press outside: focus goes back to the menu button (a link moves it to the page).
      if (wasOpen.current && sidebar.current?.contains(document.activeElement))
        document.getElementById("menu-button")?.focus();
      wasOpen.current = false;
      return;
    }
    wasOpen.current = true;
    sidebar.current?.querySelector<HTMLElement>("a, button")?.focus();
    const onKey = (e: KeyboardEvent) => e.key === "Escape" && setMenuOpen(false);
    const onDown = (e: MouseEvent) => {
      if (!sidebar.current?.contains(e.target as Node)) setMenuOpen(false);
    };
    document.addEventListener("keydown", onKey);
    document.addEventListener("mousedown", onDown);
    return () => {
      document.removeEventListener("keydown", onKey);
      document.removeEventListener("mousedown", onDown);
    };
  }, [menuOpen]);

  return (
    <div className={css.grid}>
      <a href="#main" className="skip-link">
        Skip to content
      </a>
      <Sidebar ref={sidebar} appId={resolvedAppId} open={menuOpen} />
      {menuOpen && <div className={css.backdrop} aria-hidden="true" />}
      <main ref={page} className={css.stack}>
        <SystemBanner />
        <TopBar apps={apps ?? []} appId={resolvedAppId} sidebarOpen={menuOpen} onOpenMenu={() => setMenuOpen(true)} />
        <div id="main" tabIndex={-1} className={css.box}>
          {isLoading ? (
            <div className={css.row}>
              <Spinner size={26} />
            </div>
          ) : error ? (
            <div className={css.box2}>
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
