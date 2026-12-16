# Security policy

## Supported versions

Security fixes go into the **latest release** only. Upgrade to it before reporting, and upgrade when a
fix is published (see [Upgrade](instructions/05-deployment.md#upgrade)).

| Version | Supported |
|---|---|
| Latest release ([Releases](https://github.com/metriquee/metriquee-self-hosted/releases/latest)) | Yes |
| Any older release | No |
| `main` between releases | Best effort |

## Reporting a vulnerability

**Do not open a public issue, discussion or pull request for a vulnerability.**

Report it privately through GitHub: open the repository's **Security** tab and choose
**Report a vulnerability** ([direct link](https://github.com/metriquee/metriquee-self-hosted/security/advisories/new)).
Only the maintainers see the report.

Please include:

- the affected version (`METRIQUEE_VERSION` in `.env`, or the commit),
- which part is affected (ingest API, query API, worker, dashboard, installer, compose files),
- steps to reproduce, or a proof of concept,
- the impact as you see it (what an attacker can read, change or break, and what they need first).

## What happens next

- We confirm we received the report within **3 working days**.
- We tell you whether we accept it, and our plan, within **10 working days**.
- We fix accepted issues in a new release and publish a GitHub security advisory with it. We credit you
  in the advisory unless you ask us not to.
- Please keep the issue private until the advisory is published. If a fix takes longer than 90 days,
  we agree a disclosure date with you.

## Scope

In scope: the code in this repository and the container images built from it
(`ghcr.io/metriquee/*`), with the default configuration from the installer or `.env.example`.

Out of scope:

- a stack exposed in ways the [Production guide](instructions/05-deployment.md) warns against
  (for example storage ports published to the internet, or no TLS in front of the dashboard),
- vulnerabilities in third-party images (Elasticsearch, MongoDB, RabbitMQ) without a Metriquee-specific
  impact: report those upstream,
- denial of service by sending a very large amount of valid traffic,
- missing hardening headers or best practices without a concrete attack.

The .NET SDK has its own policy: [metriquee-netcore](https://github.com/metriquee/metriquee-netcore/security/policy).
