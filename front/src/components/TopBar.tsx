import { useState } from "react";
import { useLocation, useNavigate } from "react-router-dom";
import { useApp } from "../lib/appContext";
import { useDismiss } from "../lib/useDismiss";
import { useDimensions } from "../lib/hooks";
import { RANGES } from "../lib/time";
import { healthMeta, relTime } from "../lib/format";
import type { AppSummary } from "../lib/types";
import { Icon, SearchIcon } from "./Icon";

const SCREENS = ["overview", "requests", "endpoints", "exceptions", "metrics", "health"];

function currentScreen(pathname: string): string {
  const seg = SCREENS.find((s) => pathname.includes(`/${s}`));
  return seg ?? "overview";
}

export function TopBar({ apps, appId }: { apps: AppSummary[]; appId: string | undefined }) {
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
    <header
      style={{
        display: "flex",
        alignItems: "center",
        gap: 12,
        padding: "12px 18px",
        borderBottom: "1px solid var(--border)",
        background: "var(--surface)",
        flex: "none",
        position: "relative",
        zIndex: 20,
      }}
    >
      {/* app switcher */}
      <div ref={menuRef} style={{ position: "relative" }}>
        <button
          onClick={() => setMenuOpen((o) => !o)}
          aria-expanded={menuOpen}
          aria-haspopup="true"
          aria-label={`Application: ${current?.name ?? "none selected"}`}
          className="btn"
          style={{ display: "flex", alignItems: "center", gap: 9, padding: "7px 14px" }}
        >
          <span
            style={{
              width: 8,
              height: 8,
              borderRadius: "50%",
              background: hm.color,
              boxShadow: `0 0 0 3px ${hm.soft}`,
            }}
          />
          <span>{current?.name ?? "Select app"}</span>
          <Icon name="chevronDown" size={14} stroke="var(--text-3)" strokeWidth={2} />
        </button>
        {menuOpen && (
          <>
            <div
              style={{
                position: "absolute",
                top: 42,
                left: 0,
                width: 300,
                background: "var(--surface)",
                border: "1px solid var(--border-2)",
                borderRadius: "var(--r-xl)",
                boxShadow: "var(--shadow)",
                padding: 6,
                zIndex: 40,
                animation: "mq-fade .12s",
              }}
            >
              <div
                style={{
                  fontSize: "var(--fs-caption)",
                  fontWeight: "var(--fw-bold)",
                  letterSpacing: ".07em",
                  textTransform: "uppercase",
                  color: "var(--text-3)",
                  padding: "8px 10px 6px",
                }}
              >
                Applications · {apps.length}
              </div>
              {apps.map((a) => {
                const am = healthMeta(a.currentHealth);
                return (
                  <button
                    key={a.appId}
                    onClick={() => pickApp(a.appId)}
                    className="row-hover"
                    style={{
                      display: "flex",
                      alignItems: "center",
                      gap: 10,
                      width: "100%",
                      padding: "9px 12px",
                      border: "none",
                      borderRadius: "var(--r-lg)",
                      background: a.appId === appId ? "var(--surface-2)" : "transparent",
                      color: "var(--text)",
                      cursor: "pointer",
                      font: "inherit",
                      textAlign: "left",
                    }}
                  >
                    <span style={{ width: 8, height: 8, borderRadius: "50%", background: am.color, flex: "none" }} />
                    <span style={{ flex: 1, minWidth: 0 }}>
                      <span style={{ display: "block", fontSize: "var(--fs-sm)", fontWeight: "var(--fw-bold)" }}>
                        {a.name}
                      </span>
                      <span
                        className="mono"
                        style={{ display: "block", fontSize: "var(--fs-caption)", color: "var(--text-3)" }}
                      >
                        {a.appId} · {relTime(a.lastSeenAt)}
                      </span>
                    </span>
                  </button>
                );
              })}
              {apps.length === 0 && (
                <div style={{ padding: "10px", fontSize: "var(--fs-sm)", color: "var(--text-3)" }}>
                  No apps reporting yet.
                </div>
              )}
            </div>
          </>
        )}
      </div>

      {usesRange && <span style={{ width: 1, height: 22, background: "var(--border)" }} />}

      {/* time range — pill-tab group; the dark fill marks the active step */}
      {usesRange && (
        <div
          style={{
            display: "flex",
            alignItems: "center",
            gap: 2,
            background: "var(--surface-2)",
            border: "1px solid var(--border)",
            borderRadius: "var(--r-full)",
            padding: 3,
          }}
        >
          {RANGES.map((r) => {
            const active = range === r.key;
            return (
              <button
                key={r.key}
                onClick={() => setRange(r.key)}
                className="mono"
                style={{
                  padding: "5px 12px",
                  border: "none",
                  borderRadius: "var(--r-full)",
                  cursor: "pointer",
                  font: "inherit",
                  fontSize: "var(--fs-caption)",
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
          <span style={{ width: 1, height: 22, background: "var(--border)" }} />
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
        style={{
          display: "flex",
          alignItems: "center",
          gap: 7,
          padding: "7px 14px",
          border: `2px solid ${autoRefresh ? "var(--ok)" : "var(--border-2)"}`,
          borderRadius: "var(--r-full)",
          background: autoRefresh ? "var(--ok-soft)" : "transparent",
          color: autoRefresh ? "var(--ok-text)" : "var(--text-2)",
          cursor: "pointer",
          font: "inherit",
          fontSize: "var(--fs-caption)",
          fontWeight: "var(--fw-bold)",
          whiteSpace: "nowrap",
        }}
      >
        <span
          style={{
            width: 7,
            height: 7,
            borderRadius: "50%",
            background: autoRefresh ? "var(--ok)" : "var(--text-3)",
            animation: autoRefresh ? "mq-pulse 2s infinite" : undefined,
          }}
        />
        {autoRefresh ? "Live" : "Paused"}
      </button>

      {/* button-icon-circular — 40x40 utility */}
      <button
        onClick={refreshNow}
        title="Refresh now"
        aria-label="Refresh now"
        className="btn"
        style={{
          width: 40,
          height: 40,
          flex: "none",
          display: "flex",
          alignItems: "center",
          justifyContent: "center",
          padding: 0,
          color: "var(--text-2)",
        }}
      >
        <Icon name="refresh" size={16} />
      </button>

      <div style={{ flex: 1 }} />

      {/* trace search — search-pill */}
      <div style={{ position: "relative", width: 270 }}>
        <SearchIcon style={{ position: "absolute", left: 14, top: "50%", transform: "translateY(-50%)" }} />
        <input
          value={traceQ}
          onChange={(e) => setTraceQ(e.target.value)}
          onKeyDown={submitTrace}
          placeholder="Search by traceId…"
          aria-label="Open a trace by its trace id"
          className="mono"
          style={{
            width: "100%",
            height: 40,
            padding: "0 14px 0 36px",
            fontSize: "var(--fs-caption)",
            background: "var(--surface-2)",
            border: "1px solid transparent",
            borderRadius: "var(--r-full)",
          }}
        />
      </div>

      {/* theme toggle */}
      <button
        onClick={toggleTheme}
        title="Toggle theme"
        aria-label={theme === "dark" ? "Switch to the light theme" : "Switch to the dark theme"}
        className="btn"
        style={{
          width: 40,
          height: 40,
          flex: "none",
          display: "flex",
          alignItems: "center",
          justifyContent: "center",
          padding: 0,
          color: "var(--text-2)",
        }}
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
    <div ref={ref} style={{ position: "relative" }}>
      <button
        onClick={() => setOpen((o) => !o)}
        className="btn"
        title={`Filter by ${label}`}
        aria-expanded={open}
        aria-haspopup="true"
        style={{
          display: "flex",
          alignItems: "center",
          gap: 7,
          maxWidth: 190,
          padding: "7px 14px",
          borderColor: active ? "var(--accent)" : "var(--border-2)",
          background: active ? "var(--accent-soft)" : "transparent",
        }}
      >
        <span
          className="mono"
          style={{
            fontSize: "var(--fs-caption)",
            fontWeight: "var(--fw-bold)",
            letterSpacing: ".05em",
            textTransform: "uppercase",
            color: "var(--text-3)",
          }}
        >
          {label}
        </span>
        <span
          style={{
            fontSize: "var(--fs-caption)",
            fontWeight: "var(--fw-bold)",
            color: active ? "var(--accent)" : "var(--text-2)",
            overflow: "hidden",
            textOverflow: "ellipsis",
            whiteSpace: "nowrap",
          }}
        >
          {value || "All"}
        </span>
        <Icon name="chevronDown" size={13} stroke="var(--text-3)" strokeWidth={2} />
      </button>
      {open && (
        <>
          <div
            style={{
              position: "absolute",
              top: 42,
              left: 0,
              minWidth: 200,
              maxHeight: 340,
              overflow: "auto",
              background: "var(--surface)",
              border: "1px solid var(--border-2)",
              borderRadius: "var(--r-xl)",
              boxShadow: "var(--shadow)",
              padding: 6,
              zIndex: 40,
              animation: "mq-fade .12s",
            }}
          >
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
      className="row-hover mono"
      style={{
        display: "block",
        width: "100%",
        padding: "8px 12px",
        border: "none",
        borderRadius: "var(--r-lg)",
        background: active ? "var(--surface-2)" : "transparent",
        color: active ? "var(--text)" : "var(--text-2)",
        cursor: "pointer",
        font: "inherit",
        fontSize: "var(--fs-caption)",
        fontWeight: active ? "var(--fw-bold)" : "var(--fw-regular)",
        textAlign: "left",
        whiteSpace: "nowrap",
        overflow: "hidden",
        textOverflow: "ellipsis",
      }}
    >
      {children}
    </button>
  );
}
