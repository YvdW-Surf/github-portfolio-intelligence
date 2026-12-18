# Architecture

Phase 2 design, 2026-12-18. **Approved.** The [implementation plan](IMPLEMENTATION_PLAN.md) shows what has been built.

Related documents: [database](DATABASE.md), [metrics](METRICS.md), [user interface](USER_INTERFACE.md), [implementation plan](IMPLEMENTATION_PLAN.md), [discovery report](PHASE1_DISCOVERY_REPORT.md).

## 1. Overview

One ASP.NET Core application serves the API, the React frontend and the background synchronisation. PostgreSQL is the only other service.

```mermaid
flowchart LR
  user([User's browser])
  subgraph compose [Docker Compose]
    subgraph app [Application container]
      spa[React frontend]
      api[Web API]
      sync[Sync worker]
    end
    db[(PostgreSQL)]
  end
  oauth[GitHub OAuth]
  gh[GitHub REST and GraphQL]
  user --> spa --> api
  user -. sign in .-> oauth
  api --> db
  api -- request sync --> db
  sync --> db
  sync -- GitHub App token, read-only --> gh
  api -. verify login .-> oauth
```

Dashboards read only from PostgreSQL, never directly from GitHub. They stay fast, and they keep working when GitHub is down.

## 2. Main decisions

| Decision | Why | Alternative rejected |
|---|---|---|
| .NET 10 | LTS with a year of fixes; supported until November 2028 | .NET 11 is newer but its support ends at about the same time |
| One application container | One thing to deploy and monitor. API and sync share the same rules | Separate worker: useful only if sync slows the API |
| Built-in background service; jobs stored in PostgreSQL | One daily job and one manual trigger do not need a scheduler | Quartz or Hangfire: extra tables and concepts |
| Own small GitHub client on `HttpClient` | About ten REST endpoints and a few GraphQL queries. Octokit's GraphQL package has no stable release | Octokit for REST only: two styles side by side |
| Metrics calculated when requested, from stored status periods | A changed mapping applies at once to all history | Stored metric results: must be recalculated after every mapping change |
| Polling, no webhooks, in version 1 | GitHub keeps the time of each status change, so a daily sync does not lose them. No public address is needed | Webhooks: can be added later as a sync trigger |
| Cookie login | Tokens never reach browser code | Tokens in browser storage |

## 3. Code structure

```mermaid
flowchart TD
  web[web: React and TypeScript] -- generated types --> Api
  Api[Portfolio.Api: endpoints, auth, hosting] --> Application
  Api --> Infrastructure
  Infrastructure[Portfolio.Infrastructure: EF Core, GitHub client] --> Application
  Application[Portfolio.Application: use cases, sync steps] --> Domain
  Domain[Portfolio.Domain: mapping, metrics, health rules]
```

`Portfolio.Domain` has no dependencies, so all metric and health rules can be tested without a database. Inside each project, code is grouped by feature: Organisations, Portfolio, Sync, Flow, Health, Configuration and Identity.

TypeScript types are generated from the OpenAPI description, so a changed API contract breaks the frontend build rather than the running application.

| Area | Choice |
|---|---|
| Frontend | React, Vite, React Router, TanStack Query |
| Components and charts | Mantine, Recharts |
| Drag and drop | dnd-kit, with a keyboard and menu alternative |
| Tests | xUnit, Testcontainers (real PostgreSQL), Vitest, Playwright |

Exact versions are fixed at the start of Phase 3, after checking that they work together.

## 4. GitHub integration

Login and data access are separate:

| | GitHub OAuth app | GitHub App |
|---|---|---|
| Purpose | Prove who the user is | Read organisation data |
| Permissions | None beyond the public profile | Read-only, listed in the [discovery report](PHASE1_DISCOVERY_REPORT.md#8-what-needs-to-be-configured) |
| Credential | Client secret | Private key |
| Token lifetime | Used once at sign-in, then discarded | One hour, kept in memory only |

Rules learned from discovery:

- **Request archived project items explicitly.** GitHub hides them by default, and they are 61% of all items.
- **Use GraphQL** for repositories, projects, items, issues and status history; **REST** for workflows and runs.
- **Never use search for counts.** It can differ from the issue list.
- A GraphQL response can contain both data and errors. Treat any error as an incomplete result.
- Record content the App cannot read, for example a board item from another organisation, as inaccessible instead of skipping it.

**Request limits:** at most 16 requests at a time, with retries that wait longer each time and respect GitHub's `Retry-After`. Sync pauses when less than 10% of the hourly quota remains.

## 5. Synchronisation

```mermaid
sequenceDiagram
  participant T as Startup, daily schedule or Sync Now
  participant DB as PostgreSQL
  participant W as Sync worker
  participant G as GitHub
  T->>DB: Add sync run (only one may be active)
  W->>DB: Claim run and take lock
  loop Each organisation, independently
    W->>G: Repositories, projects and fields
    W->>G: Project items, including archived
    W->>G: Changed issues and pull requests
    W->>G: Status history of changed items
    W->>G: Workflows, runs and releases
    W->>DB: Save each page and checkpoint together
    W->>DB: Rebuild status periods of changed items
  end
  W->>DB: Daily snapshots, then mark run finished
```

- **Startup:** the application starts straight away with the existing data, labelled "Updating, last successful sync ...". It does not wait for GitHub. On first use it shows sync progress instead of empty charts.
- **Daily:** if the scheduled time was missed, the sync runs at the next start. The startup sync covers this.
- **No conflicts:** a database rule allows one active run. A second request shows the run in progress.
- **Crash recovery:** a run without a heartbeat for five minutes is marked as interrupted. The next run continues from the checkpoints.
- **Safe to repeat:** every record has a unique GitHub ID, so processing it twice changes nothing.
- **Partial failure:** one failing organisation does not stop the others. The run ends as "completed with errors" and lists them.
- **Nothing is deleted.** A record is marked "no longer on GitHub" only after a complete, error-free listing that does not contain it. Its history remains.

### What counts as changed

Moving a card often does **not** update the issue's own "updated" time. In the discovery data, the last status change was later than that time for 952 of 2,211 issues (43%). Fetching only updated issues would miss these changes without any error. The sync therefore uses:

| Data | Fetched again when | Evidence |
|---|---|---|
| Project | Its update time changed | Covered all 2,283 board items checked |
| Status history | The board item's update time changed | Missed 5 of 2,283 |
| Issue details, labels, closing date | The issue's update time changed | Standard GitHub filter |
| Everything | Weekly full check | Finds the few missed changes and removed items |

**Size of the first full sync:** 9,115 issues, about 11,500 open and merged pull requests, 8,271 board items and 2,370 releases. Workflow runs are limited to the last 90 days at first, because there are over 30,000 on default branches. This should fit within one hour's quota; Phase 4 will measure it.

## 6. Incomplete historical data

The application never invents a status change. It applies these rules instead:

| Situation | Behaviour |
|---|---|
| Status history exists on GitHub | Use GitHub's timestamps. Quality: **GitHub history** |
| Status changed between syncs, but GitHub has no event | Record that it changed between two sync times. Quality: **Observed** |
| Only daily snapshots are available | Show trends from the first snapshot onwards. Quality: **Estimated** |
| Item was already in progress when first seen, without history | Age is shown as "at least N days". Cycle time is unavailable |
| Item has no WIP period | Not included in cycle time; counted in the coverage figure |
| Issue has the `imported` label | Lead time is unavailable by default |

Every metric response contains its value, the number of items used, the number left out with reasons, and a quality level. The interface shows these together. See [METRICS.md](METRICS.md).

## 7. Security

### Sign-in and roles

- Signing in with GitHub does not give access by itself. An administrator must first add the user. The first administrator is set through configuration.
- Sessions use a secure, HTTP-only cookie. Requests that change data also need an anti-forgery token.
- Roles are checked on the server for every request:

| | Viewer | Editor | Administrator |
|---|:---:|:---:|:---:|
| View, filter, export, own views | yes | yes | yes |
| Mappings, relationships, health rules | | yes | yes |
| Start a sync | | yes | yes |
| Organisations, users, shared settings, schedule, audit log | | | yes |

### Private data

This matters here: 20 of 32 open projects are private, and the visible private SURFnet repositories hold the planning.

- An administrator grants each user access **per organisation**: none, public data only, or public and private data. The default is none.
- The filter is applied in one place, before metrics are calculated. Totals therefore cover only what the user may see, and the page says so when something is left out.
- A public board item from a private repository is shown as "1 private item", without title or link.
- Exports follow the same rule.

This is a manual grant, not a live copy of GitHub permissions. GitHub has an endpoint for checking a user's repository access, but no equivalent for private projects was found. Administrators must remove access when someone leaves.

### Secrets and other controls

- Secrets come from environment variables or Docker secrets: OAuth client secret, GitHub App private key and database password. None are stored in the database, so there are no stored credentials to encrypt.
- Keys that protect the login cookie are kept in a persistent volume.
- Logs never contain headers, tokens or response bodies. An automated test checks this.
- Text from GitHub is shown as plain text, never as HTML. A content security policy blocks external scripts.
- CSV cells that start with a formula character are escaped.
- Errors return a reference number, not technical details.
- Mapping, relationship, user, organisation and health rule changes are written to the audit log with the old and new value.
- No names of issue assignees, commit authors or people who moved cards are stored.

## 8. Operations

- `GET /health/live` reports that the process runs; `GET /health/ready` also checks the database. GitHub being unavailable does not make the application unhealthy.
- Database migrations run at startup under a lock. A failed migration stops the start.
- Backup is a daily `pg_dump`, with a tested restore procedure. Configuration and snapshots cannot be fetched again from GitHub, so backups matter.

## 9. Technical risks

| Risk | Likelihood | Mitigation |
|---|---|---|
| An organisation refuses the GitHub App | Medium | Ask now. The test organisation allows development to continue |
| Status history is not readable with an App token | Low | First task of Phase 3, before anything depends on it. GitHub documents read access to projects for Apps, but not this event specifically |
| Board habits differ, so comparisons mislead | High | Coverage next to each figure; no ranking of teams |
| GitHub changes or limits its API | Medium | One client module; contract tests on recorded, anonymised responses |
| Private data reaches the wrong user | Low, high impact | Central filter with tests for every endpoint and export |
| Calculating on request becomes slow | Low at about 9,000 issues | Target: portfolio page under one second. Add a cache only if measured |
