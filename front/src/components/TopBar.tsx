import { useState } from "react";
import { useLocation, useNavigate } from "react-router-dom";
import { useApp } from "../lib/appContext";
import { useDismiss } from "../lib/useDismiss";
import { useDimensions } from "../lib/hooks";
import { RANGES } from "../lib/time";
import { healthMeta, relTime } from "../lib/format";
import type { AppSummary } from "../lib/types";
import { Icon, SearchIcon } from "./Icon";
import css from "./TopBar.module.css";

const SCREENS = ["overview", "requests", "endpoints", "exceptions", "metrics", "health"];

function currentScreen(pathname: string): string {
  const seg = SCREENS.find((s) => pathname.includes(`/${s}`));
  return seg ?? "overview";
}

export function TopBar({
  apps,
  appId,
  sidebarOpen,
  onOpenMenu,
}: {
  apps: AppSummary[];
  appId: string | undefined;
  sidebarOpen: boolean;
  onOpenMenu: () => void;
}) {
  const navigate = useNavigate();
  const { pathname } = useLocation();
  const {
    theme,
    toggleTheme,
    range,
    setRange,
    env,
    setEnv,
    release,
    setRelease,
    autoRefresh,
    toggleAutoRefresh,
    refreshNow,
  } = useApp();
  const [menuOpen, setMenuOpen] = useState(false);
  const menuRef = useDismiss(menuOpen, () => setMenuOpen(false));
  const [traceQ, setTraceQ] = useState("");

  const current = apps.find((a) => a.appId === appId);
  const screen = currentScreen(pathname);
  // The time range and the env/release filters apply to an app's pages (and the range to System logs);
  // elsewhere (Apps, Alerts, Settings, System status) they would change nothing, so they are not shown.
  const appScoped = /^\/apps\/[^/]+\//.test(pathname);
  const usesRange = appScoped || pathname === "/system/logs";
  const { data: dims } = useDimensions(appScoped ? appId : undefined);

  const pickApp = (id: string) => {
    setMenuOpen(false);
    navigate(`/apps/${id}/${screen}`);
  };

  const submitTrace = (e: React.KeyboardEvent) => {
    if (e.key !== "Enter") return;
    const q = traceQ.trim();
    if (!q || !appId) return;
    navigate(`/apps/${appId}/traces/${encodeURIComponent(q)}`);
  };

  const hm = healthMeta(current?.currentHealth);

  return (
    <header className={css.row}>
      {/* Below 1024 px the sidebar is a menu; this button opens it. */}
      <button
        id="menu-button"
        onClick={onOpenMenu}
        aria-label="Open the menu"
        aria-expanded={sidebarOpen}
        aria-controls="sidebar"
        className={`btn ${css.button4} ${css.menuButton}`}
      >
        <Icon name="menu" size={18} strokeWidth={2} />
      </button>
      {/* app switcher */}
      <div ref={menuRef} className={css.box}>
        <button
          onClick={() => setMenuOpen((o) => !o)}
          aria-expanded={menuOpen}
          aria-haspopup="true"
          aria-label={`Application: ${current?.name ?? "none selected"}`}
          className={`btn ${css.button}`}
        >
          <span className={css.box2} style={{ background: hm.color, boxShadow: `0 0 0 3px ${hm.soft}` }} />
          <span>{current?.name ?? "Select app"}</span>
          <Icon name="chevronDown" size={14} stroke="var(--text-3)" strokeWidth={2} />
        </button>
        {menuOpen && (
          <>
            <div className={css.box3}>
              <div className={css.label}>Applications · {apps.length}</div>
              {apps.map((a) => {
                const am = healthMeta(a.currentHealth);
                return (
                  <button
                    key={a.appId}
                    onClick={() => pickApp(a.appId)}
                    className={`row-hover ${css.button2}`}
                    style={{ background: a.appId === appId ? "var(--surface-2)" : "transparent" }}
                  >
                    <span className={css.box4} style={{ background: am.color }} />
                    <span className={css.box5}>
                      <span className={css.name}>{a.name}</span>
                      <span className={`mono ${css.text}`}>
                        {a.appId} · {relTime(a.lastSeenAt)}
                      </span>
                    </span>
                  </button>
                );
              })}
              {apps.length === 0 && <div className={css.text2}>No apps reporting yet.</div>}
            </div>
          </>
        )}
      </div>

      {usesRange && <span className={css.divider} />}

      {/* time range — pill-tab group; the dark fill marks the active step */}
      {usesRange && (
        <div className={css.ranges}>
          {RANGES.map((r) => {
            const active = range === r.key;
            return (
              <button
                key={r.key}
                onClick={() => setRange(r.key)}
                className={`mono ${css.label2}`}
                style={{
                  fontWeight: active ? "var(--fw-bold)" : "var(--fw-regular)",
                  background: active ? "var(--mq-ink-deep)" : "transparent",
                  color: active ? "var(--mq-canvas)" : "var(--text-3)",
                }}
              >
                {r.label}
              </button>
            );
          })}
        </div>
      )}

      {/* env / release filters — shown only when the app reports those tags */}
      {appScoped && (dims?.environments.length || dims?.releases.length) ? (
        <>
          <span className={css.divider} />
          {dims?.environments.length ? (
            <FilterPicker label="env" value={env} options={dims.environments} onChange={setEnv} />
          ) : null}
          {dims?.releases.length ? (
            <FilterPicker label="release" value={release} options={dims.releases} onChange={setRelease} />
          ) : null}
        </>
      ) : null}

      {/* auto refresh */}
      <button
        onClick={toggleAutoRefresh}
        title="Toggle auto-refresh"
        aria-pressed={autoRefresh}
        className={css.button3}
        style={{
          border: `2px solid ${autoRefresh ? "var(--ok)" : "var(--border-2)"}`,
          borderRadius: "var(--r-full)",
          background: autoRefresh ? "var(--ok-soft)" : "transparent",
          color: autoRefresh ? "var(--ok-text)" : "var(--text-2)",
        }}
      >
        <span
          className={css.box7}
          style={{
            background: autoRefresh ? "var(--ok)" : "var(--text-3)",
            animation: autoRefresh ? "mq-pulse 2s infinite" : undefined,
          }}
        />
        {autoRefresh ? "Live" : "Paused"}
      </button>

      {/* button-icon-circular — 40x40 utility */}
      <button onClick={refreshNow} title="Refresh now" aria-label="Refresh now" className={`btn ${css.button4}`}>
        <Icon name="refresh" size={16} />
      </button>

      <div className={css.spacer} />

      {/* trace search — search-pill */}
      <div className={css.search}>
        <SearchIcon style={{ position: "absolute", left: 14, top: "50%", transform: "translateY(-50%)" }} />
        <input
          value={traceQ}
          onChange={(e) => setTraceQ(e.target.value)}
          onKeyDown={submitTrace}
          placeholder="Search by traceId…"
          aria-label="Open a trace by its trace id"
          className={`mono ${css.input}`}
        />
      </div>

      {/* theme toggle */}
      <button
        onClick={toggleTheme}
        title="Toggle theme"
        aria-label={theme === "dark" ? "Switch to the light theme" : "Switch to the dark theme"}
        className={`btn ${css.button4}`}
      >
        <Icon name={theme === "dark" ? "moon" : "sun"} size={17} />
      </button>
    </header>
  );
}

// Compact dropdown for a single global filter dimension (env / release). "" = all.
function FilterPicker({
  label,
  value,
  options,
  onChange,
}: {
  label: string;
  value: string;
  options: string[];
  onChange: (v: string) => void;
}) {
  const [open, setOpen] = useState(false);
  const ref = useDismiss(open, () => setOpen(false));
  const active = value !== "";

  const pick = (v: string) => {
    onChange(v);
    setOpen(false);
  };

  return (
    <div ref={ref} className={css.box}>
      <button
        onClick={() => setOpen((o) => !o)}
        className={`btn ${css.filterPickerButton}`}
        title={`Filter by ${label}`}
        aria-expanded={open}
        aria-haspopup="true"
        style={{
          borderColor: active ? "var(--accent)" : "var(--border-2)",
          background: active ? "var(--accent-soft)" : "transparent",
        }}
      >
        <span className={`mono ${css.filterPickerLabel}`}>{label}</span>
        <span className={css.filterPickerText} style={{ color: active ? "var(--accent)" : "var(--text-2)" }}>
          {value || "All"}
        </span>
        <Icon name="chevronDown" size={13} stroke="var(--text-3)" strokeWidth={2} />
      </button>
      {open && (
        <>
          <div className={css.filterPickerBox}>
            <PickerItem active={value === ""} onClick={() => pick("")}>
              All {label}s
            </PickerItem>
            {options.map((o) => (
              <PickerItem key={o} active={value === o} onClick={() => pick(o)}>
                {o}
              </PickerItem>
            ))}
          </div>
        </>
      )}
    </div>
  );
}

function PickerItem({
  active,
  onClick,
  children,
}: {
  active: boolean;
  onClick: () => void;
  children: React.ReactNode;
}) {
  return (
    <button
      onClick={onClick}
      className={`row-hover mono ${css.pickerItemButton}`}
      style={{
        background: active ? "var(--surface-2)" : "transparent",
        color: active ? "var(--text)" : "var(--text-2)",
        fontWeight: active ? "var(--fw-bold)" : "var(--fw-regular)",
      }}
    >
      {children}
    </button>
  );
}
