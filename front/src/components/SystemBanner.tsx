import { Link, useLocation } from "react-router-dom";
import { useRole, useSystemStatus } from "../lib/hooks";
import css from "./SystemBanner.module.css";

// Superadmins, on every page: a red strip while part of Metriquee is down (System status "critical").
export function SystemBanner() {
  const { isSuperAdmin } = useRole();
  const { pathname } = useLocation();
  const { data } = useSystemStatus(isSuperAdmin);
  if (!isSuperAdmin || data?.status !== "critical" || pathname === "/system") return null;

  const down = data.problems.filter((p) => p.status === "critical");
  return (
    <div role="alert" className={css.row}>
      <span className={css.box}>Metriquee problem: {down.map((p) => `${p.component} (${p.message})`).join(" · ")}</span>
      <Link to="/system" style={{ color: "inherit", textDecoration: "underline", whiteSpace: "nowrap" }}>
        Open System status
      </Link>
    </div>
  );
}
