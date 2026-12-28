# Contributing

Thanks for helping. This file is short on purpose; the details are in [`instructions/`](instructions/README.md).

## Before you start

- **Bugs and ideas:** open an issue first for anything bigger than a small fix, so we can agree on the
  approach before you spend time on it.
- **Security problems:** never in a public issue. See [SECURITY.md](SECURITY.md).

## Contributor License Agreement

Metriquee self-hosted is licensed under [AGPL-3.0](LICENSE). Before your first pull request can be
merged, you sign our Contributor License Agreement (CLA) once. The CLA Assistant bot comments on the
pull request with a link; signing takes a minute with your GitHub account and covers all your later
pull requests.

## Development

- Run the stack and the dashboard locally: [04 — Local development](instructions/04-local-development.md).
- Follow the [conventions](instructions/06-conventions.md): auth, configuration, data, and the dashboard's
  CSS modules and accessibility rules.
- Everything is .NET 10 (`infrastructure/`) and React + TypeScript + Vite (`front/`).

## Checks

CI runs on every pull request and must be green. Run the same checks locally:

```bash
# .NET: build and all tests (Testcontainers starts real Mongo, Elasticsearch and RabbitMQ; needs Docker)
cd infrastructure && dotnet test Metriquee.sln

# Dashboard: types, lint, format, unit tests
cd front && npm run typecheck && npm run lint && npm run format:check && npm test

# The whole stack with the sample apps (needs metriquee-netcore, metriquee-sample, metriquee-node and
# metriquee-sample-node next to this repo)
node tests/e2e/run.mjs
```

## Pull requests

- One topic per pull request, with a short description of what changes and why.
- Add or update tests for behaviour you change, and the docs in `instructions/` or the READMEs when
  setup, configuration or behaviour changes.
- No compatibility layers or dead code: when something is replaced, the old code goes.
- Never commit secrets. `.env` is ignored; `.env.example` holds names only, no real values.

## Releases and changelog

There is no `CHANGELOG` file. Each GitHub release gets notes generated from the merged pull requests,
so a clear pull request title is the changelog entry.
