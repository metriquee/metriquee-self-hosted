# Platform tests outside the solution

The .NET tests live next to the services (`infrastructure/*.Tests`, `dotnet test Metriquee.sln`) and the
dashboard's in `front/` (`npm test`). This folder holds the two that drive a whole running stack. Both
need Docker and Node 20+, start their own compose project with random passwords, and remove it (volumes
included) when they finish. The stack uses fixed container names, so stop any other Metriquee stack on
the machine first.

## `e2e/`: the platform with the sample apps

```bash
node tests/e2e/run.mjs           # build from source, run, tear down
node tests/e2e/run.mjs --keep    # leave both stacks running to look around (dashboard on :18480)
```

Needs `metriquee-netcore`, `metriquee-sample`, `metriquee-node` and `metriquee-sample-node` checked out next
to this repository. It builds the stack from this checkout and the .NET sample with the SDK packed from `../metriquee-netcore`, registers an
operator, an app, a webhook channel (the sample's `/webhooks/alerts`) and a new-exception alert rule,
sends traffic with known counts through the sample, and checks through the Query API: every request
arrived once, requests group by route template, the password and card number are masked, each
exception is one group with every occurrence and its inner exception, and the alert was delivered.
`node-sample.mjs` then does the same with the Node.js sample as a second app, built with the SDK from
`../metriquee-node`; it also checks its logs (with the log levels set on the platform), metrics and health
checks, and that the last request is sent although the container is stopped right after it.
CI runs it on every pull request (`.github/workflows/ci.yml`, job `e2e`).

## `load/`: k6 load test of a resource profile

```bash
node tests/load/run.mjs                              # small profile, 20 batches/s × 50 http events, 2 min
LOAD_PROFILE=medium LOAD_RATE=60 node tests/load/run.mjs
```

A stack with the profile's memory limits (see `instructions/05-deployment.md`), SDK-shaped batches from
[k6](https://k6.io) (`load/ingest.js`, run in the `grafana/k6` image on the stack's network), then:
k6's thresholds (under 1% failed batches, p95 under 500 ms, no dropped iterations), every accepted
event stored within `DRAIN_SECONDS` (180), and no container killed for memory or restarted. It prints
`docker stats` at the end. The `Load test` workflow runs it nightly on `main` with the small profile and
by hand for any profile and rate. `load/ingest.js` also runs on its own against any stack:
`k6 run -e BASE_URL=http://host:8380 -e API_KEY=<key> tests/load/ingest.js`.
