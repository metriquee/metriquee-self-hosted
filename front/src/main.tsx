// The global styles come first, so a component's CSS module (loaded with its import) wins over them.
import "./fonts.css";
import "./index.css";
import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { QueryClientProvider } from "@tanstack/react-query";
import { App } from "./App";
import { ErrorBoundary } from "./components/ErrorBoundary";
import { reportUncaughtErrors } from "./lib/clientErrors";
import { AppProvider } from "./lib/appContext";
import { queryClient } from "./lib/queryClient";

reportUncaughtErrors();

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <ErrorBoundary level="app">
      <QueryClientProvider client={queryClient}>
        <AppProvider>
          <App />
        </AppProvider>
      </QueryClientProvider>
    </ErrorBoundary>
  </StrictMode>,
);
