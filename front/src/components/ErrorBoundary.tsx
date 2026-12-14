// Two levels of error boundary. A page or a chart that throws shows "did not load, try again" in
// its own place and the rest of the dashboard keeps working; anything that escapes those reaches
// the app-wide fallback (reload, technical details). Every caught error is reported to System logs.

import { Component, type ErrorInfo, type ReactNode } from "react";
import { asError, reportClientError } from "../lib/clientErrors";
import css from "./ErrorBoundary.module.css";

interface BoundaryProps {
  children: ReactNode;
  // section: a chart or card; page: the routed page; app: the whole dashboard;
  // quiet: a decoration too small for a message (a KPI's trend line), which is just left out.
  level: "quiet" | "section" | "page" | "app";
  // A change of this value clears the error, e.g. the route, so moving to another page retries.
  resetKey?: unknown;
  // The section's height while it shows the fallback, so the layout does not jump.
  height?: number;
}

interface BoundaryState {
  error: unknown;
  componentStack: string | null;
  resetKey: unknown;
}

export class ErrorBoundary extends Component<BoundaryProps, BoundaryState> {
  state: BoundaryState = { error: null, componentStack: null, resetKey: this.props.resetKey };

  static getDerivedStateFromError(error: unknown): Partial<BoundaryState> {
    return { error: error ?? new Error("Unknown error") };
  }

  static getDerivedStateFromProps(props: BoundaryProps, state: BoundaryState): Partial<BoundaryState> | null {
    if (props.resetKey === state.resetKey) return null;
    return { error: null, componentStack: null, resetKey: props.resetKey };
  }

  componentDidCatch(error: unknown, info: ErrorInfo) {
    this.setState({ componentStack: info.componentStack ?? null });
    reportClientError(error, info.componentStack);
  }

  private retry = () => this.setState({ error: null, componentStack: null });

  render() {
    const { error, componentStack } = this.state;
    if (!error) return this.props.children;
    const { level, height } = this.props;

    if (level === "app") return <AppFallback error={error} componentStack={componentStack} />;
    if (level === "quiet") return <div style={{ height }} />;
    return (
      <div
        role="alert"
        className={level === "page" ? `${css.section} ${css.page}` : css.section}
        style={height ? { minHeight: height } : undefined}
      >
        <p className={css.title}>{level === "page" ? "This page did not load." : "This section did not load."}</p>
        <span>The error was sent to System logs.</span>
        <button type="button" className={`btn ${css.retry}`} onClick={this.retry}>
          Try again
        </button>
      </div>
    );
  }
}

function AppFallback({ error, componentStack }: { error: unknown; componentStack: string | null }) {
  const e = asError(error);
  const details = [`${e.name ?? "Error"}: ${e.message}`, e.stack, componentStack && "Component stack:" + componentStack]
    .filter(Boolean)
    .join("\n\n");
  return (
    <div className={css.full}>
      <div className={css.fullBox} role="alert">
        <h1>The dashboard hit an error</h1>
        <p>Reloading usually fixes it. The error was sent to System logs for your administrator.</p>
        <button type="button" className="btn btn-primary" onClick={() => window.location.reload()}>
          Reload
        </button>
        <details className={css.details}>
          <summary>Technical details</summary>
          <pre>{details}</pre>
        </details>
      </div>
    </div>
  );
}
