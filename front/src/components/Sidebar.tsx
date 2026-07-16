import { useLocation, useNavigate } from "react-router-dom";
import { getEmail } from "../lib/auth";
import { useLogout } from "../lib/hooks";
import { Icon, type IconName } from "./Icon";

interface NavItem {
  key: string;
  label: string;
  icon: IconName;
  to: string;
  match: (path: string) => boolean;
}

export function Sidebar({ appId }: { appId: string | undefined }) {
  const navigate = useNavigate();
  const { pathname } = useLocation();
  const logout = useLogout();
  const email = getEmail();
  const base = appId ? `/apps/${appId}` : "/apps";

  const observe: NavItem[] = [
    { key: "overview", label: "Overview", icon: "overview", to: `${base}/overview`, match: (p) => p.endsWith("/overview") },
    { key: "requests", label: "HTTP requests", icon: "requests", to: `${base}/requests`, match: (p) => p.includes("/requests") },
    { key: "endpoints", label: "Endpoints", icon: "endpoints", to: `${base}/endpoints`, match: (p) => p.includes("/endpoints") },
    { key: "exceptions", label: "Exceptions", icon: "exceptions", to: `${base}/exceptions`, match: (p) => p.includes("/exceptions") },
    { key: "search", label: "Search", icon: "search", to: `${base}/search`, match: (p) => p.includes("/search") },
    { key: "metrics", label: "Runtime metrics", icon: "metrics", to: `${base}/metrics`, match: (p) => p.includes("/metrics") },
    { key: "health", label: "Health", icon: "health", to: `${base}/health`, match: (p) => p.includes("/health") },
    { key: "alertHistory", label: "Alert history", icon: "history", to: `${base}/alerts/history`, match: (p) => p.includes("/alerts/history") },
  ];
  const manage: NavItem[] = [
    { key: "apps", label: "Apps & API keys", icon: "apps", to: "/apps", match: (p) => p === "/apps" },
    { key: "alerts", label: "Alerts", icon: "bell", to: "/alerts", match: (p) => p === "/alerts" },
    { key: "settings", label: "Settings", icon: "settings", to: "/settings", match: (p) => p === "/settings" },
  ];

  const renderGroup = (items: NavItem[]) =>
    items.map((item) => {
      const active = item.match(pathname);
      return (
        <button
          key={item.key}
          onClick={() => navigate(item.to)}
          style={{
            display: "flex",
            alignItems: "center",
            gap: 11,
            width: "100%",
            padding: "8px 10px",
            marginBottom: 1,
            border: "none",
            borderRadius: 8,
            cursor: "pointer",
            background: active ? "var(--accent-soft)" : "transparent",
            color: active ? "var(--accent-2)" : "var(--text-2)",
            font: "inherit",
            fontSize: 13,
            fontWeight: active ? 600 : 500,
            textAlign: "left",
            position: "relative",
          }}
        >
          <span style={{ position: "absolute", left: -10, top: "50%", transform: "translateY(-50%)", width: 3, height: 16, borderRadius: "0 3px 3px 0", background: "var(--accent)", opacity: active ? 1 : 0 }} />
          <Icon name={item.icon} size={17} strokeWidth={1.7} />
          <span style={{ flex: 1 }}>{item.label}</span>
        </button>
      );
    });

  return (
    <aside style={{ background: "var(--surface)", borderRight: "1px solid var(--border)", display: "flex", flexDirection: "column", minHeight: 0 }}>
      <div style={{ display: "flex", alignItems: "center", gap: 10, padding: "16px 16px 14px" }}>
        <div style={{ width: 28, height: 28, borderRadius: 8, background: "linear-gradient(135deg,var(--accent),var(--accent-2))", display: "flex", alignItems: "center", justifyContent: "center", flex: "none" }}>
          <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="#fff" strokeWidth={2.2} strokeLinecap="round" strokeLinejoin="round">
            <path d="M3 13h3l2 5 4-13 2 8h2" />
            <circle cx="20" cy="13" r="1.4" fill="#fff" stroke="none" />
          </svg>
        </div>
        <div style={{ lineHeight: 1.05 }}>
          <div style={{ fontWeight: 700, fontSize: 15, letterSpacing: "-.01em" }}>Metriquee</div>
          <div style={{ fontSize: 10, color: "var(--text-3)", letterSpacing: ".06em", textTransform: "uppercase" }}>Self-hosted</div>
        </div>
      </div>

      <div style={{ padding: "4px 10px 0" }}>
        <div style={{ fontSize: 10, fontWeight: 600, letterSpacing: ".08em", textTransform: "uppercase", color: "var(--text-3)", padding: "10px 8px 6px" }}>Observe</div>
        {renderGroup(observe)}
        <div style={{ fontSize: 10, fontWeight: 600, letterSpacing: ".08em", textTransform: "uppercase", color: "var(--text-3)", padding: "16px 8px 6px" }}>Manage</div>
        {renderGroup(manage)}
      </div>

      <div style={{ marginTop: "auto", padding: 12, borderTop: "1px solid var(--border)" }}>
        {email && (
          <div className="mono" style={{ fontSize: 11, color: "var(--text-3)", padding: "0 4px 10px", overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" }} title={email}>
            {email}
          </div>
        )}
        <button
          onClick={() => logout.mutate()}
          disabled={logout.isPending}
          className="btn"
          style={{ width: "100%", display: "flex", alignItems: "center", gap: 9, justifyContent: "center", color: "var(--text-2)" }}
        >
          <Icon name="logout" size={15} strokeWidth={1.8} />
          {logout.isPending ? "Signing out…" : "Sign out"}
        </button>
      </div>
    </aside>
  );
}
