# Metriquee SelfHosted — Instructions

Documentation for the unified self-hosted telemetry platform, written to be read by humans **or** AI
assistants working in this repo. Read in order, or jump to what you need.

| Doc | Read it when you want to… |
|---|---|
| [01 — Overview](01-overview.md) | Understand what Metriquee is and how the pieces fit together |
| [02 — Architecture](02-architecture.md) | Trace telemetry end-to-end through the pipeline |
| [03 — Repository structure](03-repository-structure.md) | Find where code lives in this monorepo |
| [04 — Local development](04-local-development.md) | Run the backend and dashboard on your machine |
| [05 — Production guide](05-deployment.md) | Run it in production: server size, install, HTTPS, firewall, backup, upgrade, scaling, monitoring, security checklist, troubleshooting |
| [06 — Conventions](06-conventions.md) | Follow the project's auth, config, and data conventions |

## Canonical sources

These docs synthesize and cross-link the authoritative component docs — when in doubt, those win:

- [`../README.md`](../README.md) — monorepo umbrella readme
- [`../front/README.md`](../front/README.md) — dashboard (screens, scripts, config)
- [`../infrastructure/README.md`](../infrastructure/README.md) — backend (capabilities, quick start, alerting)
- [`../infrastructure/structure.md`](../infrastructure/structure.md) — full project structure with diagrams
- [`../infrastructure/docs/query-api-design.md`](../infrastructure/docs/query-api-design.md) — Query API design
