# Implementation plan

Status on 2026-12-21: Phases 0 and 1 are complete. The Phase 2 design is approved. Phase 3 is complete; item 3.1 is dropped, because the application uses a personal access token. Phase 4 is complete. Phase 5 is complete. Phase 6 is complete. Phase 7 is complete. Phase 8 is complete. Phase 9 is complete. Phase 10 is in progress; see the [acceptance report](ACCEPTANCE_REPORT.md).

Evidence is in the [discovery report](PHASE1_DISCOVERY_REPORT.md). The design is in [architecture](ARCHITECTURE.md), [database](DATABASE.md), [metrics](METRICS.md) and [user interface](USER_INTERFACE.md).

## Decisions needed

| # | Decision | Recommendation | Needed before |
|---|---|---|---|
| 1 | When is work completed? | **Decided 2026-12-21:** when it enters a DONE status and stays there. Closing the issue alone does not count | Phase 6 |
| 2 | Is "Delivered" done? | **Decided 2026-12-21:** no, it is WIP (waiting). A project can map it otherwise | Phase 6 |
| 3 | Who sees private data? | Administrators grant it per user and organisation | Phase 3 |
| 4 | Do pull requests count as work items? | **Decided 2026-12-21:** no, only issues | Phase 6 |
| 5 | Are forks and `testing-hyarchie` part of the figures? | Built: forks are left out of totals. An administrator can do the same for an organisation | Phase 4 |
| 6 | Where will the application run? | Undecided; determines the login address and HTTPS | Phase 3 sign-in |
| 7 | Add the `Tiqr` organisation? | Later, if its work belongs to the portfolio | Phase 4 |

Actions outside development:

- [ ] Create the [personal access token](GITHUB_TOKEN_SETUP.md)
- [ ] Register the OAuth app
- [ ] Before others depend on the application: choose a GitHub App or a separate read-only account

## Backlog

Every item includes its tests and documentation. A phase ends with a report and, where the instructions ask for it, your approval.

### Phase 3: foundation

State: 3.2 to 3.7 are done, and the automated checks pass on GitHub. 3.1 is only needed for a [GitHub App](GITHUB_APP_SETUP.md), which is a later option.

| ID | Item | Done when |
|---|---|---|
| 3.1 | Check that an App token can read projects, archived items and status history | Result recorded; fallback chosen if it fails |
| 3.2 | Solution, frontend and automated checks | Build and tests run on every push |
| 3.3 | Docker Compose with PostgreSQL, migrations and health checks | A fresh clone starts with one command |
| 3.4 | GitHub sign-in, users and three roles | Unknown users are refused; each role is tested |
| 3.5 | Access per organisation, including private data | Central filter is tested |
| 3.6 | Settings with scopes, audit log, logging and error handling | Changes are traceable; no secrets in logs |
| 3.7 | Page frame with navigation and themes | Works on phone, tablet and desktop |

### Phase 4: GitHub discovery

State: built and compared with the Phase 1 inventory. Repositories, projects, board items, issues and releases match exactly. The state of all 395 active workflows matches too. Fewer repositories are failing than in the Phase 1 report (13 instead of 28), because GitHub-managed workflows such as Dependabot Updates no longer count, as designed in [METRICS.md](METRICS.md).

| ID | Item | Done when |
|---|---|---|
| 4.1 | GitHub client with token, limits and retries | Tested against recorded responses |
| 4.2 | Organisations, repositories, projects, fields and items | Counts match the Phase 1 inventory |
| 4.3 | Issues, pull requests, workflows, runs and releases | Same |
| 4.4 | Relationships with manual decisions | Decisions survive a sync |
| 4.5 | Discovery report page | Shows gaps and inaccessible data |
| 4.6 | Simple read-only portfolio page | Shows wrong data early, before metrics are built on it |

### Phase 5: history and synchronisation

State: built and tested against a fake GitHub. Not yet run on real data, so the Phase 1 comparison of the last recorded change with the current status (6% differed) still has to be repeated with the report page.

- **5.1** Status changes of issues and pull requests are read from GitHub with their full history. Where the current status differs from the last recorded change, an observed change is added. Periods are rebuilt from the events. The report shows how many cards have history and how many differ. Bulk changes are not marked yet: that is computed with the metrics in phase 6, because it depends on other cards and on a setting.
- **5.2** Issues are read from their checkpoint with GitHub's `since` filter; pull requests newest change first, until an older one comes up. A board is only read again when its update time changed. A card's history is read when the card's update time changed, or when its status is not the one its periods end in, because the card's update time missed 5 of 2,283 moves in Phase 1.
- **5.3** A run starts at startup (unless one started in the last 15 minutes), at the daily time, and late when that time was missed. Checkpoints only move after a complete read, so an interrupted run loses nothing.
- **5.4** A run reads everything when an organisation had no full run for 7 days, or on request with **Check everything**. A full run counts even when a part failed, because that part keeps its checkpoint; otherwise one repository the token may not read would make every run a full one. Only such a run marks issues and pull requests as missing.
- History is read for up to 40 issues per request, per organisation and visibility. When GitHub leaves some out, each is read on its own, so one unreadable issue does not hold back the others.
- **5.5** One snapshot per repository and per board status each day, replaced by a later run on the same day. Every page warns when figures are older than 36 hours, or when an organisation was never read completely.

| ID | Item | Done when |
|---|---|---|
| 5.1 | Events and status periods, with full history | Last event compared with current status, as in Phase 1 |
| 5.2 | Incremental sync based on project and item update times | Finds a moved card whose issue did not change |
| 5.3 | Startup, manual and daily runs; crash recovery | Stopping halfway loses nothing |
| 5.4 | Weekly full check and missing items | A failed request never marks items as missing |
| 5.5 | Snapshots and freshness display | One per day, also after a repeated sync |

### Phase 6: metrics

State: built and tested with fixed examples and through the API. Not yet compared with the Phase 2 test on real data, because the statuses still have to be mapped; the Phase 2 figures used the earlier proposed completion rule, so cycle times will be longer.

- Status mapping on three levels, with suggestions that have no effect until accepted, and the effect on completed items, cycle time, coverage and unmapped items before saving. Only administrators change the level of the whole portfolio, because it also applies to organisations an editor may not see. For the same reason, an organisation's level needs access to its private data.
- Work types from the GitHub issue type, then label or issue type rules by priority. Blocked from a blocked status or a label rule.
- Throughput, cycle time, lead time, WIP, work item age, flow distribution, blocked work and flow efficiency, calculated on request. Each shows its coverage and data quality, and opens the items behind it with the reason an item is left out.
- Bulk changes are marked in the weekly chart; dates are not altered.
- A period starts in 2000 or later and lasts at most five years, so that one request cannot count every item for thousands of weeks.
- Left for later: blocked by a project field or a manual mark (the synchronisation reads only the Status field), and flow efficiency for issues on several boards, which is left out and named.

### Phase 7: repository health

State: built and tested with fixed examples, through the API and in the browser. Not yet run on real data.

- An explained score for every code, fork and infrastructure repository, from the weights in [METRICS.md](METRICS.md#6-repository-health). Unknown data is left out and marks the score incomplete.
- The score opens into its calculation: each indicator, its result, the reason and the points.
- Editors set the role of a repository; the synchronisation keeps a role set by hand.
- Weights per role for all organisations or per organisation, with the same access rules as status mapping, recorded in the audit log.
- The Portfolio page shows active repositories by health band, each opening the list behind it.

### Phase 8: dashboards

State: built and tested with fixed examples, through the API and in the browser. Not yet run on real data.

- The Portfolio page follows [USER_INTERFACE.md](USER_INTERFACE.md#2-portfolio-page): needs attention first, then key figures with the change from the period before, weekly charts, work types, health and CI. Organisation, project and period are in the address.
- Ageing work: items in progress longer than 85% of completed items took, from 20 completed items. See [METRICS.md](METRICS.md#3-definitions).
- Every figure opens its items, and every item opens its history: each board, each status period, what it means and what is estimated.
- Detail pages for a project (figures, cards by status, repositories, oldest work in progress) and a repository (health calculation, workflows with their latest runs, releases, projects).
- Personal views save a page with its filters. A personal layout moves and hides the widgets of the Portfolio page. Neither changes shared settings or is recorded in the audit log.
- Speed: with about 8,000 board cards and 300 repositories, everything the Portfolio page asks for returns in about 0.3 seconds on a development machine. A test keeps this under three seconds, to allow for slower build machines.
- Left for later: dragging widgets (they move with buttons, which also works with a keyboard) and views shared with others.

### Phase 9: finalisation

State: built and tested with fixed examples, through the API and in the browser.

- **CSV export** on Projects, Repositories, Relationships and every item list. An export holds the rows the page shows, with its filters, so it follows access. Formula characters are escaped.
- **Daily backup** by a `backup` service in Docker Compose, kept for 14 days. See [DOCKER.md](DOCKER.md#backup).
- **Restore tested:** an automated test restores a backup over a changed database with the documented commands and checks every table, the audit log, the figures and saved views.
- **Security review** in [SECURITY_REVIEW.md](SECURITY_REVIEW.md). One change: API answers are no longer kept in the browser's cache.
- **Guides:** a [user guide](USER_GUIDE.md) for readers and editors. Installation, access and operation were already covered.

### Addition: sprint report

State: built and tested with fixed examples, through the API and in the browser. The calculation was also checked on a copy of real data, without real iterations.

- Reads the iteration field of each board, and records which cards were in which iteration from then on.
- One page per board with counts per sprint, development and release lead time, a suggested SLE, work item age, the release queue, cumulative flow, a forecast, planned against delivered, and how well the board was kept. See [METRICS.md](METRICS.md#8-sprint-report).
- A status mapping can say whether development is finished in a status.
- A list of items that need attention today, the time per column and the slowest deliveries. Scope change per sprint is recorded from the first sprint that starts after its installation.

### Addition: access per project

State: built and tested through the API and in the browser. An administrator can limit a user to selected projects of an organisation. See [AUTHENTICATION.md](AUTHENTICATION.md#give-people-access).

### Addition: what changed and data quality

State: built and tested with fixed examples, through the API and in the browser. Nothing new is stored: both pages use the status history and the stages of the sprint report. See [METRICS.md](METRICS.md#9-what-changed).

- Left for later: work that became blocked. GitHub is not asked when a label was added, so only a blocked status has a date.

### Phase 10

| Phase | Items | Done when | Depends on |
|---|---|---|---|
| 10. Acceptance | Full test on real data | Acceptance report approved | Token with access to all organisations |

## Order and dependencies

```mermaid
flowchart LR
  P3[3 Foundation] --> P4[4 Discovery] --> P5[5 History and sync] --> P6[6 Metrics] --> P8[8 Dashboards] --> P9[9 Finalisation] --> P10[10 Acceptance]
  P4 --> P7[7 Health] --> P8
  Token([Personal access token]) --> P4
```

Risks are listed in [ARCHITECTURE.md](ARCHITECTURE.md#9-technical-risks).
