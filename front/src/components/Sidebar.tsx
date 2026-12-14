import { Link, useLocation } from "react-router-dom";
import { useLogout, useMe, useVersion } from "../lib/hooks";
import { Icon, type IconName } from "./Icon";

interface NavItem {
  key: string;
  label: string;
  icon: IconName;
  to: string;
  match: (path: string) => boolean;
}

export function Sidebar({ appId }: { appId: string | undefined }) {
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

  // button-pill-tab / -active: the dark ink fill replaces the border on the
  // active item. No left accent rail — that is not a Meta navigation idiom.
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
          <span style={{ flex: 1 }}>{item.label}</span>
        </Link>
      );
    });

  return (
    <aside
      style={{
        background: "var(--surface)",
        borderRight: "1px solid var(--border)",
        display: "flex",
        flexDirection: "column",
        minHeight: 0,
      }}
    >
      <div style={{ display: "flex", alignItems: "center", gap: 10, padding: "18px 16px 14px" }}>
        {/* Flat cobalt mark — the system has no gradients. */}
        <div
          style={{
            width: 30,
            height: 30,
            borderRadius: "var(--r-lg)",
            background: "var(--accent)",
            display: "flex",
            alignItems: "center",
            justifyContent: "center",
            flex: "none",
          }}
        >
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
        <div style={{ lineHeight: 1.15 }}>
          <div
            style={{
              fontWeight: "var(--fw-bold)",
              fontSize: "var(--fs-subtitle)",
              fontFeatureSettings: "var(--ff-heading)",
            }}
          >
            Metriquee
          </div>
          <div
            style={{
              fontSize: "var(--fs-caption)",
              color: "var(--text-3)",
              letterSpacing: ".06em",
              textTransform: "uppercase",
            }}
          >
            Self-hosted
          </div>
        </div>
      </div>

      <nav aria-label="Main" style={{ padding: "4px 10px 0" }}>
        <h2
          id="nav-observe"
          style={{
            margin: 0,
            fontSize: "var(--fs-caption)",
            fontWeight: "var(--fw-bold)",
            letterSpacing: ".08em",
            textTransform: "uppercase",
            color: "var(--text-3)",
            padding: "12px 14px 8px",
          }}
        >
          Observe
        </h2>
        <div role="group" aria-labelledby="nav-observe">
          {renderGroup(observe)}
        </div>
        <h2
          id="nav-manage"
          style={{
            margin: 0,
            fontSize: "var(--fs-caption)",
            fontWeight: "var(--fw-bold)",
            letterSpacing: ".08em",
            textTransform: "uppercase",
            color: "var(--text-3)",
            padding: "18px 14px 8px",
          }}
        >
          Manage
        </h2>
        <div role="group" aria-labelledby="nav-manage">
          {renderGroup(manage)}
        </div>
      </nav>

      <div style={{ marginTop: "auto", padding: 12, borderTop: "1px solid var(--border)" }}>
        {email && (
          <div
            className="mono"
            style={{
              fontSize: "var(--fs-caption)",
              color: "var(--text-3)",
              padding: "0 6px 10px",
              overflow: "hidden",
              textOverflow: "ellipsis",
              whiteSpace: "nowrap",
            }}
            title={email}
          >
            {email} · {me?.role}
          </div>
        )}
        <button
          onClick={() => logout.mutate()}
          disabled={logout.isPending}
          className="btn"
          style={{
            width: "100%",
            display: "flex",
            alignItems: "center",
            gap: 9,
            justifyContent: "center",
            color: "var(--text-2)",
          }}
        >
          <Icon name="logout" size={15} strokeWidth={1.8} />
          {logout.isPending ? "Signing out…" : "Sign out"}
        </button>

        {/* The running build, so a bug report can name it without anyone shelling
            into a container. Hidden entirely while loading or on error — a version
            line is not worth a spinner or an error state in the chrome. */}
        {version.data && (
          <div
            className="mono"
            style={{
              fontSize: "var(--fs-caption)",
              color: "var(--text-3)",
              padding: "10px 6px 0",
              textAlign: "center",
            }}
            title={version.data.revision === "unknown" ? undefined : `commit ${version.data.revision}`}
          >
            v{version.data.version}
          </div>
        )}
      </div>
    </aside>
  );
}
