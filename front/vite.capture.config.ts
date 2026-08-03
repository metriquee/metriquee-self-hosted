import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import { fileURLToPath, URL } from "node:url";

// Documentation-screenshot config. Serves the real app unmodified, but swaps the
// Query API client for the fixture-backed mock so every surface renders in a
// populated state without a backend. Used only by `npm run capture` — the
// production config (vite.config.ts) never sees any of this.
export default defineConfig({
  plugins: [react()],
  resolve: {
    alias: [
      { find: "@", replacement: fileURLToPath(new URL("./src", import.meta.url)) },
      // Matches the `./api` / `../lib/api` specifiers used across src/lib.
      {
        find: /^(\.{1,2}\/)+(lib\/)?api$/,
        replacement: fileURLToPath(new URL("./capture/mockApi.ts", import.meta.url)),
      },
    ],
  },
  server: {
    port: 5399,
    strictPort: true,
  },
});
