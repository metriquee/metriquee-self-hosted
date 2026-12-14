import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { QueryClientProvider } from "@tanstack/react-query";
import { App } from "./App";
import { ErrorBoundary } from "./components/ErrorBoundary";
import { reportUncaughtErrors } from "./lib/clientErrors";
import { AppProvider } from "./lib/appContext";
import { queryClient } from "./lib/queryClient";
import "./fonts.css";
import "./index.css";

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
