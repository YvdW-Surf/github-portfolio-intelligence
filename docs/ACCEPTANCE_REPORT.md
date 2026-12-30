# Phase 10: acceptance report

**Status: in progress, started 2026-12-21.** It needs your approval when complete.

The acceptance test compares what the application stored and shows with GitHub itself, on real data. It uses read-only calls to GitHub and read-only queries on the application's database.

## Scope so far

| Organisation | Connected | Read | Checked |
|---|---|---|---|
| OpenConext | Yes | Full sync on 2026-12-21, 10:16 UTC; last sync 10:20 UTC | Repositories, CI |
| SURFnet | No | | Needs the token below |
| SURFscz | No | | |
| testing-hyarchie | No | | Decide whether it belongs in the portfolio (decision 5) |

What OpenConext holds in the application: 70 repositories, 15 projects, 4,929 board cards, all with status history read, 15,574 status periods and 20 status mappings.

## Results

| # | Check | Method | Result |
|---|---|---|---|
| 1 | Every repository is there | All OpenConext repositories from GitHub against the database | **Pass.** 70 on GitHub, 70 in the application, none missing or extra |
| 2 | Archived, fork and private are right | The same 70 repositories | **Pass.** No differences |
| 3 | Open issues per repository | The same 70 repositories | **Pass.** 654 open issues in the 62 active repositories on both sides |
| 4 | Open pull requests per repository | The same 70 repositories | **Pass.** One difference, OpenConext-manage: 4 in the application, 5 on GitHub. At the last sync four were open (780 to 783); two closed and three opened at 11:21 UTC, after it |
| 5 | CI state per workflow | 20 workflows: all 8 the application calls failing, and 12 of the 79 it calls passing. Compared with the latest completed default-branch run on GitHub, passing over skipped runs, as the application does | **Pass.** All 20 match |
| 6 | Board cards per project, archived included | Needs a GitHub login with `read:project` | To do |
| 7 | Status history of sampled cards | Status change events on GitHub against the stored periods; needs `read:project` | To do |
| 8 | Flow figures by hand | Completed items and cycle time of one board, recalculated from GitHub for a short period | To do |
| 9 | Health scores by hand | Five repositories, each indicator checked on GitHub | To do |
| 10 | Private data stays private | A viewer without private access signs in and checks totals, lists, details and exports | To do |
| 11 | Portfolio page speed | Load times with the whole portfolio, target under one second | To do once all organisations are read |
| 12 | Daily backup and restore | The backup service runs for a day; one backup is restored into a copy | To do |

## Findings in the data

These are not faults of the application, but they affect the figures:

- **PHP development** has no work completed in the last 12 weeks. The team closes issues while they are in *Delivered*, which counts as in progress (decision 2), and the last issue moved to *Done* in August 2026. 24 issues were closed in the period while still in *Delivered*. To be discussed with the team.
- 4,214 of 4,378 issues had a card without a status at some point. That is normal on GitHub, and the application now treats it as no status. Before the fix of 2026-12-21, these items were left out of every figure.

## Needed from you

1. **A token with access to all organisations**, including the 36 private SURFnet repositories that the current login cannot see. See [GITHUB_TOKEN_SETUP.md](GITHUB_TOKEN_SETUP.md). Put it in `.env` and restart the application.
2. **Connect SURFnet and SURFscz** under Organisations, give yourself access, and run a sync. Say whether testing-hyarchie belongs in the portfolio.
3. For checks 6 and 7: give the GitHub CLI the `read:project` scope with `gh auth refresh -s read:project`, so that boards can be compared with GitHub.
4. For check 10: a second GitHub account to sign in as a viewer.
5. Restart with `docker compose up --build --wait`, so that the backup service of phase 9 starts.
