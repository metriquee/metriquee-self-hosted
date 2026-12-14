import { Link, useLocation } from "react-router-dom";
import { useRole, useSystemStatus } from "../lib/hooks";

// Superadmins, on every page: a red strip while part of Metriquee is down (System status "critical").
export function SystemBanner() {
  const { isSuperAdmin } = useRole();
  const { pathname } = useLocation();
  const { data } = useSystemStatus(isSuperAdmin);
  if (!isSuperAdmin || data?.status !== "critical" || pathname === "/system") return null;

  const down = data.problems.filter((p) => p.status === "critical");
  return (
    <div
      role="alert"
      style={{
        display: "flex",
        alignItems: "center",
        gap: 12,
        padding: "8px 22px",
        background: "var(--err)",
        color: "#fff",
        fontSize: "var(--fs-caption)",
        fontWeight: "var(--fw-bold)",
      }}
    >
      <span style={{ flex: 1, overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" }}>
        Metriquee problem: {down.map((p) => `${p.component} (${p.message})`).join(" · ")}
      </span>
      <Link to="/system" style={{ color: "inherit", textDecoration: "underline", whiteSpace: "nowrap" }}>
        Open System status
      </Link>
    </div>
  );
}
