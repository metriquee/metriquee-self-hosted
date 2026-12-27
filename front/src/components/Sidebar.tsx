import { forwardRef } from "react";
import { Link, useLocation } from "react-router-dom";
import { useLogout, useMe, useVersion } from "../lib/hooks";
import { Icon, type IconName } from "./Icon";
import css from "./Sidebar.module.css";

interface NavItem {
  key: string;
  label: string;
  icon: IconName;
  to: string;
  match: (path: string) => boolean;
}

// `open` matters only below 1024 px, where the sidebar is a menu (see AppShell).
export const Sidebar = forwardRef<HTMLElement, { appId: string | undefined; open: boolean }>(function Sidebar(
  { appId, open },
  ref,
) {
  const { pathname } = useLocation();
  const logout = useLogout();
  const me = useMe().data;
  const email = me?.email;
  const version = useVersion();
  const base = appId ? `/apps/${appId}` : "/apps";

  const observe: NavItem[] = [
    {
      key: "overview",
      label: "Overview",
      icon: "overview",
      to: `${base}/overview`,
      match: (p) => p.endsWith("/overview"),
    },
    {
      key: "requests",
      label: "HTTP requests",
      icon: "requests",
      to: `${base}/requests`,
      match: (p) => p.includes("/requests"),
    },
    {
      key: "endpoints",
      label: "Endpoints",
      icon: "endpoints",
      to: `${base}/endpoints`,
      match: (p) => p.includes("/endpoints"),
    },
    {
      key: "exceptions",
      label: "Exceptions",
      icon: "exceptions",
      to: `${base}/exceptions`,
      match: (p) => p.includes("/exceptions"),
    },
    {
      key: "logs",
      label: "Logs",
      icon: "logs",
      to: `${base}/logs`,
      match: (p) => p.startsWith("/apps/") && p.includes("/logs"),
    },
    { key: "search", label: "Search", icon: "search", to: `${base}/search`, match: (p) => p.includes("/search") },
    {
      key: "metrics",
      label: "Runtime metrics",
      icon: "metrics",
      to: `${base}/metrics`,
      match: (p) => p.includes("/metrics"),
    },
    { key: "health", label: "Health", icon: "health", to: `${base}/health`, match: (p) => p.includes("/health") },
    { key: "uptime", label: "Uptime", icon: "check", to: `${base}/uptime`, match: (p) => p.endsWith("/uptime") },
    { key: "slos", label: "SLOs", icon: "metrics", to: `${base}/slos`, match: (p) => p.endsWith("/slos") },
    {
      key: "alertHistory",
      label: "Alert history",
      icon: "history",
      to: `${base}/alerts/history`,
      match: (p) => p.includes("/alerts/history"),
    },
    {
      key: "appSettings",
      label: "App settings",
      icon: "settings",
      to: `${base}/settings`,
      match: (p) => /^\/apps\/[^/]+\/settings/.test(p),
    },
  ];
  const manage: NavItem[] = [
    { key: "apps", label: "Apps & API keys", icon: "apps", to: "/apps", match: (p) => p === "/apps" },
    { key: "alerts", label: "Alerts", icon: "bell", to: "/alerts", match: (p) => p === "/alerts" },
    { key: "connect", label: "Connect AI", icon: "plug", to: "/connect", match: (p) => p === "/connect" },
    { key: "settings", label: "Settings", icon: "settings", to: "/settings", match: (p) => p === "/settings" },
    // The platform itself: superadmins only.
    ...(me?.role === "superadmin"
      ? [
          {
            key: "systemStatus",
            label: "System status",
            icon: "health",
            to: "/system",
            match: (p: string) => p === "/system",
          } satisfies NavItem,
          {
            key: "systemLogs",
            label: "System logs",
            icon: "logs",
            to: "/system/logs",
            match: (p: string) => p === "/system/logs",
          } satisfies NavItem,
          {
            key: "auditLog",
            label: "Audit log",
            icon: "shield",
            to: "/system/audit",
            match: (p: string) => p === "/system/audit",
          } satisfies NavItem,
        ]
      : []),
  ];

  // Pill tabs: the dark ink fill replaces the border on the
  // active item; there is no left accent rail.
  const renderGroup = (items: NavItem[]) =>
    items.map((item) => {
      const active = item.match(pathname);
      return (
        // Links, not buttons: they open in a new tab, and the current page is announced.
        <Link
          key={item.key}
          to={item.to}
          aria-current={active ? "page" : undefined}
          style={{
            textDecoration: "none",
            boxSizing: "border-box",
            display: "flex",
            alignItems: "center",
            gap: 11,
            width: "100%",
            padding: "9px 14px",
            marginBottom: 2,
            border: "none",
            borderRadius: "var(--r-full)",
            cursor: "pointer",
            background: active ? "var(--mq-ink-deep)" : "transparent",
            color: active ? "var(--mq-canvas)" : "var(--text-2)",
            font: "inherit",
            fontSize: "var(--fs-sm)",
            letterSpacing: "var(--ls-sm)",
            fontWeight: active ? "var(--fw-bold)" : "var(--fw-regular)",
            textAlign: "left",
          }}
        >
          <Icon name={item.icon} size={17} strokeWidth={1.7} />
          <span className={css.label}>{item.label}</span>
        </Link>
      );
    });

  return (
    <aside ref={ref} id="sidebar" className={open ? `${css.stack} ${css.open}` : css.stack}>
      <div className={css.row}>
        {/* Flat cobalt mark — the system has no gradients. */}
        <div className={css.row2}>
          <svg
            width="17"
            height="17"
            viewBox="0 0 24 24"
            fill="none"
            stroke="#fff"
            strokeWidth={2.2}
            strokeLinecap="round"
            strokeLinejoin="round"
          >
            <path d="M3 13h3l2 5 4-13 2 8h2" />
            <circle cx="20" cy="13" r="1.4" fill="#fff" stroke="none" />
          </svg>
        </div>
        <div className={css.box}>
          <div className={css.metriquee}>Metriquee</div>
          <div className={css.selfHosted}>Self-hosted</div>
        </div>
      </div>

      <nav aria-label="Main" className={css.box2}>
        <h2 id="nav-observe" className={css.observe}>
          Observe
        </h2>
        <div role="group" aria-labelledby="nav-observe">
          {renderGroup(observe)}
        </div>
        <h2 id="nav-manage" className={css.manage}>
          Manage
        </h2>
        <div role="group" aria-labelledby="nav-manage">
          {renderGroup(manage)}
        </div>
      </nav>

      <div className={css.box3}>
        {email && (
          <div
            className={`mono ${css.text}`}

            title={email}
          >
            {email} · {me?.role}
          </div>
        )}
        <button onClick={() => logout.mutate()} disabled={logout.isPending} className={`btn ${css.button}`}>
          <Icon name="logout" size={15} strokeWidth={1.8} />
          {logout.isPending ? "Signing out…" : "Sign out"}
        </button>

        {/* The running build, so a bug report can name it without anyone shelling
            into a container. Hidden entirely while loading or on error — a version
            line is not worth a spinner or an error state in the chrome. */}
        {version.data && (
          <div
            className={`mono ${css.text2}`}

            title={version.data.revision === "unknown" ? undefined : `commit ${version.data.revision}`}
          >
            v{version.data.version}
          </div>
        )}
      </div>
    </aside>
  );
});
