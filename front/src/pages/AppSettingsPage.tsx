import { useParams } from "react-router-dom";
import { BodySearchCard } from "../components/BodySearchCard";
import { LogLevelsCard } from "../components/LogLevelsCard";
import { RetentionCard } from "../components/RetentionCard";

// Per-app settings that the platform and the app's SDK apply at runtime.
export function AppSettingsPage() {
  const { appId = "" } = useParams();
  return (
    <div style={{ padding: "18px 22px 40px", maxWidth: 840 }}>
      <div style={{ marginBottom: 18 }}>
        <h1 style={{ margin: 0, fontSize: "var(--fs-subtitle)", fontWeight: "var(--fw-bold)" }}>App settings</h1>
        <p style={{ margin: "4px 0 0", fontSize: "var(--fs-caption)", color: "var(--text-2)" }}>
          Settings for this app only.
        </p>
      </div>
      <RetentionCard appId={appId} />
      <LogLevelsCard appId={appId} />
      <BodySearchCard appId={appId} />
    </div>
  );
}
