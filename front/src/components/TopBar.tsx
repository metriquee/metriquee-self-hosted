import { useState } from "react";
import { useLocation, useNavigate } from "react-router-dom";
import { useApp } from "../lib/appContext";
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
  const { theme, toggleTheme, range, setRange, env, setEnv, release, setRelease, autoRefresh, toggleAutoRefresh, refreshNow } = useApp();
  const [menuOpen, setMenuOpen] = useState(false);
  const [traceQ, setTraceQ] = useState("");

  const current = apps.find((a) => a.appId === appId);
  const screen = currentScreen(pathname);
  const { data: dims } = useDimensions(appId);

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
        padding: "10px 18px",
        borderBottom: "1px solid var(--border)",
        background: "var(--surface)",
        flex: "none",
        position: "relative",
        zIndex: 20,
      }}
    >
      {/* app switcher */}
      <div style={{ position: "relative" }}>
        <button
          onClick={() => setMenuOpen((o) => !o)}
          className="btn"
          style={{ display: "flex", alignItems: "center", gap: 9, padding: "6px 10px" }}
        >
          <span style={{ width: 8, height: 8, borderRadius: "50%", background: hm.color, boxShadow: `0 0 0 3px ${hm.soft}` }} />
          <span style={{ fontWeight: 600 }}>{current?.name ?? "Select app"}</span>
          <Icon name="chevronDown" size={14} stroke="var(--text-3)" strokeWidth={2} />
        </button>
        {menuOpen && (
          <>
            <div onClick={() => setMenuOpen(false)} style={{ position: "fixed", inset: 0, zIndex: 30 }} />
            <div
              style={{
                position: "absolute",
                top: 42,
                left: 0,
                width: 300,
                background: "var(--surface)",
                border: "1px solid var(--border-2)",
                borderRadius: 12,
                boxShadow: "var(--shadow)",
                padding: 6,
                zIndex: 40,
                animation: "mq-fade .12s",
              }}
            >
              <div style={{ fontSize: 10, fontWeight: 600, letterSpacing: ".07em", textTransform: "uppercase", color: "var(--text-3)", padding: "8px 10px 6px" }}>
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
                      padding: "8px 10px",
                      border: "none",
                      borderRadius: 8,
                      background: a.appId === appId ? "var(--surface-2)" : "transparent",
                      color: "var(--text)",
                      cursor: "pointer",
                      font: "inherit",
                      textAlign: "left",
                    }}
                  >
                    <span style={{ width: 8, height: 8, borderRadius: "50%", background: am.color, flex: "none" }} />
                    <span style={{ flex: 1, minWidth: 0 }}>
                      <span style={{ display: "block", fontSize: 13, fontWeight: 600 }}>{a.name}</span>
                      <span className="mono" style={{ display: "block", fontSize: 10, color: "var(--text-3)" }}>
                        {a.appId} · {relTime(a.lastSeenAt)}
                      </span>
                    </span>
                    {!a.registered && (
                      <span className="mono" style={{ fontSize: 10, color: "var(--warn)" }}>unregistered</span>
                    )}
                  </button>
                );
              })}
              {apps.length === 0 && <div style={{ padding: "10px", fontSize: 12, color: "var(--text-3)" }}>No apps reporting yet.</div>}
            </div>
          </>
        )}
      </div>

      <span style={{ width: 1, height: 22, background: "var(--border)" }} />

      {/* time range */}
      <div style={{ display: "flex", alignItems: "center", gap: 2, background: "var(--surface-2)", border: "1px solid var(--border)", borderRadius: 9, padding: 2 }}>
        {RANGES.map((r) => {
          const active = range === r.key;
          return (
            <button
              key={r.key}
              onClick={() => setRange(r.key)}
              className="mono"
              style={{
                padding: "5px 9px",
                border: "none",
                borderRadius: 7,
                cursor: "pointer",
                font: "inherit",
                fontSize: 12,
                fontWeight: active ? 600 : 500,
                background: active ? "var(--surface)" : "transparent",
                color: active ? "var(--text)" : "var(--text-3)",
              }}
            >
              {r.label}
            </button>
          );
        })}
      </div>

      {/* env / release filters — shown only when the app reports those tags */}
      {(dims?.environments.length || dims?.releases.length) ? (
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
        style={{
          display: "flex",
          alignItems: "center",
          gap: 7,
          padding: "6px 11px",
          border: `1px solid ${autoRefresh ? "var(--ok)" : "var(--border-2)"}`,
          borderRadius: 9,
          background: autoRefresh ? "var(--ok-soft)" : "var(--surface-2)",
          color: autoRefresh ? "var(--ok)" : "var(--text-2)",
          cursor: "pointer",
          font: "inherit",
          fontSize: 12,
          fontWeight: 500,
        }}
      >
        <span style={{ width: 7, height: 7, borderRadius: "50%", background: autoRefresh ? "var(--ok)" : "var(--text-3)", animation: autoRefresh ? "mq-pulse 2s infinite" : undefined }} />
        {autoRefresh ? "Live" : "Paused"}
      </button>

      <button onClick={refreshNow} title="Refresh now" className="btn" style={{ width: 34, height: 34, display: "flex", alignItems: "center", justifyContent: "center", padding: 0, color: "var(--text-2)" }}>
        <Icon name="refresh" size={16} />
      </button>

      <div style={{ flex: 1 }} />

      {/* trace search */}
      <div style={{ position: "relative", width: 270 }}>
        <SearchIcon style={{ position: "absolute", left: 10, top: "50%", transform: "translateY(-50%)" }} />
        <input
          value={traceQ}
          onChange={(e) => setTraceQ(e.target.value)}
          onKeyDown={submitTrace}
          placeholder="Search by traceId…"
          className="mono"
          style={{ width: "100%", padding: "7px 10px 7px 32px", fontSize: 12 }}
        />
      </div>

      {/* theme toggle */}
      <button onClick={toggleTheme} title="Toggle theme" className="btn" style={{ width: 34, height: 34, display: "flex", alignItems: "center", justifyContent: "center", padding: 0, color: "var(--text-2)" }}>
        <Icon name={theme === "dark" ? "moon" : "sun"} size={17} />
      </button>
    </header>
  );
}

// Compact dropdown for a single global filter dimension (env / release). "" = all.
function FilterPicker({ label, value, options, onChange }: { label: string; value: string; options: string[]; onChange: (v: string) => void }) {
  const [open, setOpen] = useState(false);
  const active = value !== "";

  const pick = (v: string) => {
    onChange(v);
    setOpen(false);
  };

  return (
    <div style={{ position: "relative" }}>
      <button
        onClick={() => setOpen((o) => !o)}
        className="btn"
        title={`Filter by ${label}`}
        style={{
          display: "flex",
          alignItems: "center",
          gap: 7,
          maxWidth: 190,
          padding: "6px 10px",
          borderColor: active ? "var(--accent)" : "var(--border-2)",
          background: active ? "var(--accent-soft)" : "var(--surface-2)",
        }}
      >
        <span className="mono" style={{ fontSize: 10, fontWeight: 600, letterSpacing: ".05em", textTransform: "uppercase", color: "var(--text-3)" }}>
          {label}
        </span>
        <span style={{ fontSize: 12, fontWeight: 600, color: active ? "var(--accent-2)" : "var(--text-2)", overflow: "hidden", textOverflow: "ellipsis", whiteSpace: "nowrap" }}>
          {value || "All"}
        </span>
        <Icon name="chevronDown" size={13} stroke="var(--text-3)" strokeWidth={2} />
      </button>
      {open && (
        <>
          <div onClick={() => setOpen(false)} style={{ position: "fixed", inset: 0, zIndex: 30 }} />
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
              borderRadius: 12,
              boxShadow: "var(--shadow)",
              padding: 6,
              zIndex: 40,
              animation: "mq-fade .12s",
            }}
          >
            <PickerItem active={value === ""} onClick={() => pick("")}>All {label}s</PickerItem>
            {options.map((o) => (
              <PickerItem key={o} active={value === o} onClick={() => pick(o)}>{o}</PickerItem>
            ))}
          </div>
        </>
      )}
    </div>
  );
}

function PickerItem({ active, onClick, children }: { active: boolean; onClick: () => void; children: React.ReactNode }) {
  return (
    <button
      onClick={onClick}
      className="row-hover mono"
      style={{
        display: "block",
        width: "100%",
        padding: "7px 10px",
        border: "none",
        borderRadius: 8,
        background: active ? "var(--surface-2)" : "transparent",
        color: active ? "var(--text)" : "var(--text-2)",
        cursor: "pointer",
        font: "inherit",
        fontSize: 12,
        fontWeight: active ? 600 : 500,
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
