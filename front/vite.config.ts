import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import { fileURLToPath, URL } from "node:url";

// https://vitejs.dev/config/
export default defineConfig({
  plugins: [react()],
  resolve: {
    alias: {
      "@": fileURLToPath(new URL("./src", import.meta.url)),
    },
  },
  server: {
    port: 5173,
    // Mirrors the production nginx rule so the dashboard is same-origin in dev
    // too. Without this, QUERY_API_BASE falls back to http://localhost:5173 and
    // every /api call lands on the SPA fallback instead of the Query API.
    proxy: {
      "/api": {
        target: process.env.VITE_DEV_API_TARGET ?? "http://localhost:5001",
        // Keep the browser's Host: the Query API refuses writes whose Origin
        // names another host, so a rewritten Host would break LAN access.
        changeOrigin: false,
      },
      // The MCP endpoint and its sign-in live at the root, not under /api.
      "^/(mcp$|oauth/|\\.well-known/oauth-)": {
        target: process.env.VITE_DEV_API_TARGET ?? "http://localhost:5001",
        changeOrigin: false,
      },
    },
  },
});
