# Phase 0 and 1: discovery report

Collected 2026-12-18, 15:25 UTC, using read-only API calls through an existing GitHub CLI login.

**Status: complete for everything this login can see.** All 235 visible repositories and all 46 projects were read without errors. 36 private SURFnet repositories remain invisible, and status mappings need your confirmation.

This repository is public, so the names of private repositories, private projects and their statuses are left out here. The full per-repository inventory is written to `discovery-output/inventory.md`, which is gitignored.

## 1. Repository and environment (Phase 0)

| Item | Finding |
|---|---|
| Codebase | New application: the repository held only a one-line README |
| .NET SDK | 8.0.206 only. .NET 8 support [ended on 10 November 2026](https://devblogs.microsoft.com/dotnet/dotnet-8-9-end-of-support/) |
| Node / npm | 24.15.0 / 11.12.1 |
| Docker / Compose | 29.4.2 (running) / 5.1.3 |
| PostgreSQL client | Not installed; not needed, because PostgreSQL will run in Docker |
| GitHub CLI | 2.108.0, signed in with scopes `gist`, `read:org`, `read:project`, `repo`, `workflow` |
| GitHub App / OAuth app | None configured for this project |

## 2. Organisation and repository inventory

| | OpenConext | SURFnet | SURFscz | testing-hyarchie | Total |
|---|---:|---:|---:|---:|---:|
| Role of the login | member | member | member | admin | |
| Repositories visible | 70 | 114 | 49 | 2 | **235** |
| Active / archived | 62 / 8 | 83 / 31 | 28 / 21 | 2 / 0 | **175 / 60** |
| Active forks | 2 | 11 | 5 | 0 | 18 |
| Private, visible | 0 | 3 | 1 | 2 | 6 |
| Private, reported by the organisation | 0 | **39** | 1 | 2 | 42 |
| Projects V2, open / closed | 13 / 2 | 16 / 7 | 1 / 4 | 2 / 1 | **32 / 14** |
| Open issues (active repositories) | 653 | 859 | 131 | 14 | 1,657 |
| Open pull requests (active repositories) | 267 | 73 | 58 | 0 | 398 |
| Stale: no default-branch commit for 7 months | 10 | 53 | 25 | 0 | **88** |

- **36 private SURFnet repositories are invisible** to this login. Their names and contents are unknown.
- The portfolio is about twice the "approximately 100 repositories" in the requirements.
- Four active repositories contain no code but do have open issues. They are planning repositories, not abandoned ones. The largest, a private SURFnet repository, has 376 open issues, the most of any repository.
- **All three visible private SURFnet repositories are planning repositories**, holding 564 open issues between them. Excluding private repositories would hide much of the planned work.
- Stale counts include forks.

## 3. Project and repository relationships

Two kinds of relationship come directly from GitHub: a repository can be **linked** on the project, or its issues and pull requests can be **on the board**. They often differ, so both are recorded.

| Open projects | Count |
|---|---:|
| Total | 32 |
| Private | 20 |
| Without any items | 7 |
| Without a linked repository | 6 |
| Not updated for 7 months | 11 |

| Active repositories | Count |
|---|---:|
| Linked to an open project | 39 |
| Not linked, but with items on an open board | 10 |
| Neither | **126** (SURFnet 73, OpenConext 30, SURFscz 23) |
| Neither, and with open issues | 16 |

- 14 repositories are shared: they relate to more than one open project.
- **Projects do span organisations.** The public "PHP development" project in OpenConext contains items from SURFnet and from `Tiqr`, an organisation outside the four. Three private SURFnet projects contain items from OpenConext, and one of those also from SURFscz.
- A closed project can still be in use: "SRAM development" in SURFscz is closed but was updated on the day of discovery.

**Inferred links:** a further 76 directed repository pairs come from issues referenced from another repository in the last 12 months; 26 cross an organisation boundary. These are unconfirmed, and most rest on one or a few references.

## 4. Status mapping inventory

There are **55 different status names** (50 if capitalisation is ignored), in English and Dutch. The 46 projects hold 8,271 items: 7,632 issues, 585 pull requests and 54 drafts.

The category below is a **suggestion that needs confirmation**. It covers statuses used on public projects. "Closed" is the share of issues with that status that are closed on GitHub.

| Suggested category | Status | Items | Closed | Note |
|---|---|---:|---:|---|
| TO DO | New | 331 | 1% | |
| TO DO | Icebox, icebox | 284 | 1% | May fit EXCLUDED better |
| TO DO | Backlog | 166 | 1% | |
| TO DO | To be refined, Needs refinement, Refining, Refinement | 99 | 6% | |
| TO DO | Todo | 49 | 5% | |
| WIP, active | In progress, In Progress | 76 | 4% | |
| WIP, active | In review, In Review | 39 | 13% | |
| WIP, waiting | To be deployed, Ready for release | 28 | 38% | |
| WIP, waiting | External Testing, In acc environment, In test2 environment | 13 | 33% | |
| WIP, blocked | Blocked | 5 | 20% | One project only |
| DONE | Done | 6,109 | 98% | |
| **Undecided** | Delivered | 378 | 93% | Finished, or waiting for acceptance? |
| **Undecided** | To Archive | 97 | 4% | Almost all still open |
| **Undecided** | To be tested | 76 | 82% | Mostly closed already |

Private projects use further names, including Dutch ones. They are in the local inventory.

### Status history

Status history **is readable**: 8,725 changes on 2,211 of the 2,435 issues updated in the last 12 months. Each has the old status, new status, project and time. The earliest is from November 2022.

| Check | Result |
|---|---|
| Last recorded change matches the current status | 2,146 of 2,283 board items (94%) |
| Completed issues that were ever "In progress" | 612 of 1,267 (48%) |
| Completed issues that were ever in any in-between status, counting Delivered | 1,035 of 1,267 (82%) |
| Changes to a status name that no longer exists | 544, across 18 names |
| Changes made in bulk (15 or more per project, status and hour) | 923 (11%) |
| Items marked Done while the issue is open | 101 |

### Work types

696 issues (29%) have a GitHub issue type: Task 224, Feature 204, Bug 196, Epic 32, Discussion 17, Design 13, others 10. 1,083 (44%) have no label. Label spelling varies: `not-ready`, `not ready` and `not_ready` all exist. No "blocked" label is in use.

## 5. GitHub Actions and releases

| Active repositories | OpenConext | SURFnet | SURFscz | testing-hyarchie | Total |
|---|---:|---:|---:|---:|---:|
| Passing | 26 | 14 | 6 | 0 | 46 |
| At least one failing workflow | 15 | 10 | 3 | 0 | 28 |
| Workflows, but no default-branch run | 4 | 8 | 3 | 0 | 15 |
| No workflow | 17 | 51 | 16 | 2 | 86 |
| No GitHub release | 35 | 63 | 25 | 2 | 125 |
| No release, but has tags | 14 | 18 | 2 | 0 | 34 |

"Failing" looks worse than it is. Of 41 failing workflows, 17 are GitHub's automatic "Dependabot Updates" jobs. The other 24 are in **13 repositories**, and 12 of those had a failing run in the last 90 days.

State is taken from each active workflow's latest conclusive run on the default branch. Runs on pull requests and feature branches are not counted.

## 6. Data quality gaps

| Gap | Effect | Resolution |
|---|---|---|
| 36 invisible private repositories | SURFnet totals are incomplete | GitHub App installed by a SURFnet owner |
| GitHub hides archived board items by default: 5,043 of 8,271 (61%) | Throughput would be far too low | Always request archived items; fixed in the discovery script |
| Bulk moves and renamed columns. One project moved 255 issues to Done within an hour on 27 October 2026 | False throughput peaks | Detect bulk moves; compare with the date the issue was closed |
| Half of completed issues were never "In progress" | Cycle time covers only part of the work | Show coverage next to every cycle time |
| 6% of items differ from their last recorded change | Some changes are missing from the history | Add snapshots; mark these items |
| 544 changes use removed status names | They cannot be mapped from current options | Keep historical names and let users map them |
| 2,565 issues carry an `imported` label; recent ones have creation dates clustered in late 2024 | Creation date is probably the import date, so lead time would be wrong | Flag them and exclude from lead time by default |
| GitHub's "automated change" flag was false on all 8,725 changes | It cannot identify automation | Do not use it |
| Draft items have no issue timeline | No cycle time for 54 items | Snapshots only |
| Pull request status history not collected | None yet: a Phase 2 sample found history on 40 of 40 pull requests | Collect in Phase 5 |
| More than 100 labels in 8 repositories | Label inventory is truncated there | Paginate labels in the application |
| Issue details cover 12 months only | Older issues are counted but not analysed | Full backfill in Phase 5 |
| Archived repositories' workflow runs not collected | No CI state for them | Intentional |
| Search index and issue list differ (72 against 73 open issues in one repository) | Search counts are unreliable | Count from synchronised data |

**API usage:** a complete run took 631 REST calls and 454 GraphQL points, out of 5,000 per hour for each, in just over a minute.

**Checks:** every project returned exactly the number of items GitHub reports. Open issue and pull request counts for four repositories matched separate live queries.

## 7. Recommended adjustments

1. **Use status change history as the main source for cycle time,** with snapshots as backup. Discovery confirmed that history from before the first sync is recoverable.
2. **Do not count throughput from status changes alone.** Use the closing date as a cross-check, and flag bulk moves.
3. **Treat work items and project items as separate entities.** 169 issues are on several boards and can have a different status on each. Portfolio metrics must count each issue once.
4. **Let projects span organisations,** and store "linked" and "has items" as separate relationship sources.
5. **Map historical status names as well as current ones.** Store names with their first and last use.
6. **Add a repository role:** code, planning, fork or infrastructure. It decides which health indicators apply.
7. **Hide empty and untitled projects by default,** without deleting them.
8. **Separate GitHub-managed workflows** such as Dependabot Updates from a repository's own CI.
9. **Use issue type first for work type,** then a project field, then labels.
10. **Distinguish closed from completed.** Of 1,461 closed issues, 133 were "not planned" and 61 duplicates. Suggest EXCLUDED for these.
11. **Use .NET 10 (LTS, supported until November 2028)** instead of the installed .NET 8.
12. **Start with far fewer tables** than the conceptual model: one event table with a type and provenance, rather than a table per event type.

## 8. What needs to be configured

### Step 1: discovery access (done)

`read:project` was granted on 2026-12-18. To repeat discovery, run these from the repository root, in order:

```powershell
node tools/discovery/discover.mjs
```

```powershell
node tools/discovery/status-history.mjs
```

```powershell
node tools/discovery/report.mjs
```

### Step 2: GitHub App (needed by Phase 4)

Register one App that any account can install, because a private App can only be installed on the account that owns it. Permissions, all read-only:

| Level | Permission | Used for |
|---|---|---|
| Repository | Metadata | Repository details (mandatory) |
| Repository | Contents | Commits, tags, releases |
| Repository | Issues | Issues and their timeline |
| Repository | Pull requests | Pull requests |
| Repository | Actions | Workflows and runs |
| Organisation | Projects | Projects V2, fields and items |

An **owner** of OpenConext, SURFnet and SURFscz must approve installation; this login is only a member there. That approval is the item most likely to delay the project, so ask early. `testing-hyarchie`, where the login is admin, can be used for development in the meantime.

### Step 3: user login (needed by Phase 3)

A GitHub OAuth app, separate from the GitHub App, with the callback URL of the deployment. Its secret and the App's private key go into environment variables or Docker secrets, never into this repository.

## 9. Open decisions

- Is "Delivered" finished work, or work waiting for acceptance? It covers 378 items and directly changes throughput and cycle time.
- What do "To Archive" and "To be tested" mean in practice?
- Are forks part of the portfolio? There are 18 active ones.
- May every application user see the private SURFnet planning repositories, or only people with access on GitHub?
- Is `testing-hyarchie` only a test organisation? If so, exclude it from portfolio figures.
- Should `Tiqr` be added? One of its repositories is already on an OpenConext board.
- Where will the application be hosted? This affects login callbacks and whether webhooks are possible.
