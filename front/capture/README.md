# Documentation screenshot capture

Regenerates every dashboard screenshot in [`../../docs/screenshots`](../../docs/screenshots),
which the top-level [README](../../README.md) embeds.

```bash
npm run capture
```

Output is 21 PNGs at **2880×1800** — 1440×900 CSS pixels at `deviceScaleFactor: 2`.

## How it works

| File                        | Role                                                                     |
| --------------------------- | ------------------------------------------------------------------------ |
| `fixtures.ts`               | A deterministic demo dataset shaped exactly like `src/lib/types.ts`.     |
| `mockApi.ts`                | Drop-in replacement for `src/lib/api.ts` that answers from the fixtures. |
| `capture.mjs`               | Starts Vite, drives headless Chrome over CDP, writes the PNGs.           |
| `../vite.capture.config.ts` | Aliases `lib/api` → `mockApi` for this run only.                         |

The **real app renders unmodified** — only its Query API client is swapped, so the
screenshots show exactly what ships. None of this reaches the production bundle:
the alias lives solely in `vite.capture.config.ts`, which `npm run build` never loads.

There are no npm dependencies. CDP is spoken over Node's global `WebSocket`
(Node 18+), and the browser is whatever Chrome or Edge is already installed —
set `CHROME_PATH` to point somewhere specific.

## Keeping it honest

- `fixtures.ts` is type-checked against `src/lib/types.ts` by `npm run build`, so a
  Query API contract change breaks the build rather than silently producing
  empty screenshots.
- Every shot is asserted before it is written: no error banner, no unresolved
  loading skeleton, and no horizontal overflow in the content area.
- All data is seeded from a fixed PRNG and anchored to one `NOW`, so reruns
  produce the same charts. Relative timestamps ("4 minutes ago") still move.

## Changing what is captured

Add an entry to `SHOTS` in `capture.mjs`. A shot is a route plus an optional
`type` step for inputs the page reads from local state rather than the URL
(the search box is the only one today) and an optional `click` step, a selector
clicked before the shot (Uptime and SLOs open their first row with it). Ids referenced by routes — the featured
request, trace and exception group — are exported from `fixtures.ts`; keep the
two in sync or the run fails with a missing-fixture error.
