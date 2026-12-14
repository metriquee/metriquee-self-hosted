import { useParams } from "react-router-dom";
import { BodySearchCard } from "../components/BodySearchCard";
import { LogLevelsCard } from "../components/LogLevelsCard";
import { RetentionCard } from "../components/RetentionCard";
import css from "./AppSettingsPage.module.css";

// Per-app settings that the platform and the app's SDK apply at runtime.
export function AppSettingsPage() {
  const { appId = "" } = useParams();
  return (
    <div className={css.box}>
      <div className={css.box2}>
        <h1 className={css.appSettings}>App settings</h1>
        <p className={css.text}>Settings for this app only.</p>
      </div>
      <RetentionCard appId={appId} />
      <LogLevelsCard appId={appId} />
      <BodySearchCard appId={appId} />
    </div>
  );
}
