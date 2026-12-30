# Metric calculation

Phase 2 design, 2026-12-18. **Approved.** The [implementation plan](IMPLEMENTATION_PLAN.md) shows what has been built. The rules were tested on 2,211 real issues with status history.

## 1. From status to category

1. Take the status name and look for a mapping on the project, then the organisation, then global. The first match wins.
2. If nothing matches, the item is **unmapped**. It is left out of the flow metrics and counted in a visible warning.
3. Issues closed as "not planned" or "duplicate" count as EXCLUDED, unless this is switched off.

A WIP status also has an activity: **active**, **waiting** or **blocked**. Suggested mappings have no effect until someone confirms them.

## 2. When is work completed?

**Decided on 2026-12-21: when the item enters a DONE status and stays there.** Closing the issue on GitHub does not complete it. This is the rule of the original requirement.

Phase 2 proposed the earlier of that move and closing the issue, because boards are often tidied up long after the work is finished. The test below shows what that would have changed. With the decided rule, cycle times are longer where boards are tidied up late, and bulk moves are marked instead of corrected. Testing on items completed since 18 June 2026, with "Delivered" counted as done:

| Same 358 items | Median cycle time | 85th percentile |
|---|---:|---:|
| **Move to DONE only (decided)** | **20.0 days** | **147 days** |
| Earlier of DONE and closing (proposed) | 9.2 days | 133 days |

Of 574 completed items, 133 (23%) were moved to DONE more than a day after they were closed. The proposed rule also removed the false weekly peaks caused by bulk moves: the highest week went from 74 to 36 items.

If an item leaves DONE, it is no longer completed. Only the last completion counts.

### The effect of "Delivered"

**Decided on 2026-12-21: "Delivered" is WIP (waiting).** A project can map it to DONE. The test below used the proposed completion rule, so the absolute figures differ, but the share stays about the same.

| Delivered counts as | Completed items | Median cycle time |
|---|---:|---:|
| DONE | 574 | 9.2 days |
| WIP, waiting | 436 | 12.8 days |

This choice changes throughput by about a quarter. It can be set per project.

## 3. Definitions

Time is measured in calendar days, including weekends. Dates are stored in UTC and grouped into weeks and months using one configurable time zone, by default Europe/Amsterdam. Weeks start on Monday.

| Metric | Calculation | Left out |
|---|---|---|
| Throughput | Items completed in the period | Excluded, unmapped |
| Cycle time | First entry into WIP until completion | No WIP period; WIP started after completion; unknown start |
| Lead time | Creation until completion | Unreliable creation date |
| WIP | Items in a WIP status at a moment | Closed issues |
| Work item age | First entry into WIP until now | Unknown start is shown as "at least N days" |
| Flow distribution | Items per work type, as count and share | Items without a type are shown as "Unclassified" |
| Blocked work | Items now blocked, and total blocked time | See below |
| Ageing work | Items in WIP for longer than the 85th percentile of cycle time in the period | Shown from 20 completed items with a known cycle time |
| Flow efficiency | Active time ÷ cycle time | Items where any part of the cycle time has no activity type |

- **Median first.** Cycle times are very uneven: in the test the average was 58 days against a median of 9. The median is the main figure, with the average beside it.
- **Percentiles** (85th and 95th) appear from 20 items. Below 5 items, only the individual items are shown.
- **Return to TO DO:** the clock keeps running from the first WIP entry.
- **Cycle time trend** is the median per week of completion, with the same rule: a week with fewer than 5 items has no median and leaves a gap in the line.
- **Change from the period before** compares with the period of the same length just before the selected one, for example the 12 weeks before the last 12 weeks.
- **Unknown start on one board:** when one board first saw the item already in WIP, a known WIP start on another board still counts if it lies before that moment.
- **Work type** comes from the GitHub issue type, then a project field, then labels.
- **Blocked** means a blocked status or a configured label. A configured field, a manual mark and GitHub's "blocked by" relation can be added later. Inactivity alone never means blocked.
- **Flow efficiency of an issue on several boards** is left out and named, because active time on different boards cannot be combined.
- **Flow efficiency is always marked as estimated.** A card in "In progress" does not prove that someone is working on it.

## 4. Items on several boards

169 issues are on more than one board.

- **Project level:** each board uses its own status and history.
- **Organisation and portfolio level:** each issue counts once.

| At portfolio level | Rule |
|---|---|
| Completed | DONE on every open board it is on, at the moment the last of them reached DONE. An archived card, or a card on a closed board, does not count |
| In progress | Not completed, and WIP on at least one board |
| Cycle time start | First entry into WIP on any board |
| Blocked | Blocked on at least one board |

Project figures therefore do not add up to the portfolio figure. The interface explains this.

**No status:** GitHub reports a card without a status as an empty name. That is stored as no status, not as a status that needs a mapping: a time without a status is simply not in any category.

**Pull requests and drafts** are left out of flow metrics, because a pull request is usually part of an issue (decided on 2026-12-21). 585 pull requests are on boards now.

## 5. Data quality

| Level | Meaning |
|---|---|
| GitHub history | Every time used comes from GitHub |
| Observed | At least one change was seen between two syncs |
| Estimated | Based on snapshots or assumptions |
| Incomplete | Coverage is below 70% |
| Unavailable | No usable items |

**Coverage** is the share of completed items that could be used. An item that was already DONE when first seen, or that moved to DONE without a date, has an unknown completion time; it counts against coverage only in the period in which that was noticed.

### Moves without a date

**Decided on 2026-12-29.** GitHub does not record every move. The application then notices the new column at a synchronisation, and the move may have been made long before. The moment it was noticed stands for the move only when the move was certainly made in that week, from Monday to Sunday: the synchronisation before it was in the same week, and GitHub's own date of the last change of the card is not older than that week. Otherwise the move has no known date. This holds for every page:

- The item is in its new status, but the move counts in no week and no sprint. Flow analytics, the sprint report and What changed name the number of items left out.
- A cycle time, lead time or time in a column that begins or ends with such a move is left out. So these items do not count for an SLE or the forecast.
- The age of open work is "at least" the days since it was noticed.
- Charts of open work over time can only show such an item in its old column until the week in which it was noticed.
- The date of the last change is the one GitHub gives now. When a card is edited later, a move that was left out for that reason alone can count after all.

**Data quality** of a figure comes from the periods it uses, from the first entry into WIP to completion. An estimate before that, such as the status a card had when first seen, does not lower it. In the test, cycle time covered 358 of 574 items (**62%**), so it would be shown as Incomplete:

| Reason | Items |
|---|---:|
| Used | 358 |
| Never in a WIP status | 141 |
| Moved to WIP only after being closed | 75 |

This is a fact about how the boards are used, not a software fault. It is useful input for a conversation with the teams.

**Bulk changes:** ten or more items moved to the same status on one project within ten minutes are marked as a bulk change. Dates are not altered, but the chart shows a marker. The test data contains 44 such groups. The limit is configurable.

**Comparing projects** shows coverage next to each figure. The application does not rank teams or show figures per person.

## 6. Repository health

The score is 100 × (weights of indicators met) ÷ (weights of indicators that apply).

| Indicator | Code | Planning | Fork | Infrastructure |
|---|:---:|:---:|:---:|:---:|
| Recent default-branch commit | 40 | – | 40 | 40 |
| Own workflows passing | 30 | – | – | 30 |
| Recent successful workflow | 20 | – | – | 20 |
| Related to a project | 10 | – | – | 10 |
| Release available | off | – | – | off |

- These weights are starting values and can be changed.
- A commit scores full points below the warning age (5 months), half until the critical age (7 months) and none after that. Only commits by people count: when the last 30 commits on the default branch were all made by bots, such as Renovate, the indicator is not met.
- **Unknown is not a failure.** An indicator without data is left out, and the score is marked as incomplete.
- A successful workflow run on the default branch is judged by the same ages as a commit.
- Planning and archived repositories get no score. Planning activity is visible in its tickets.
- GitHub-managed workflows, such as Dependabot Updates, are shown but do not count.
- The score always opens into its calculation.

**Results per indicator**

| Indicator | Not met | Unknown, so left out |
|---|---|---|
| Recent commit | The repository is empty, the last commit by a person is older than the critical age, or the last 30 commits were all by bots | The last commit could not be read |
| Own workflows passing | No workflows of its own, no runs on the default branch, or a failing run | Workflows never read, a run in progress, a cancelled run, or a result that could not be read |
| Recent successful workflow | No workflows of its own, or no successful run seen | Workflows or runs never read |
| Related to a project | No confirmed relationship with a project the reader can see | – |
| Release available | No published release | – |

**Roles.** The synchronisation suggests code, planning or fork from what GitHub shows. An Editor can choose another role, including infrastructure; the synchronisation then leaves it alone until the Editor restores the suggestion.

**Weights** can be changed per role for all organisations (Administrators) or per organisation (Editors with access to its private data), like status mapping. The organisation's weight comes first, then the portfolio's, then the starting weight. The stale ages are the per-organisation settings in [CONFIGURATION.md](CONFIGURATION.md).

**Bands** make a list easy to scan: healthy from 80, needs care from 50, poor below 50. Each band is shown with an icon and words, never colour alone.

A score depends on what the reader can see: a relationship with a project the reader may not see does not count for them.

## 7. Test cases

Each case gets a fixed example with a known answer:

1. Mapping on each level, with inheritance and reset
2. Completed normally; closed before the board moved (not completed until DONE); DONE while still open
3. Left DONE after completion
4. Never in WIP; WIP after closing; already in WIP when first seen
5. Removed status names; unmapped statuses
6. On two boards with different statuses
7. Imported creation date
8. Closed as not planned or duplicate
9. A week boundary and a daylight saving change
10. Health score with unknown, switched-off and inapplicable indicators

## 8. Sprint report

**Decided on 2026-12-28.** One board at a time, issues only, numbers of items without estimates, and calendar days. An iteration gives only the dates of a sprint and what was planned. Everything else comes from the status moves within those dates, for every issue on the board, because iterations are not always kept up to date. A board without iterations gets fixed periods of two weeks from a Monday. So does a board where no card was ever put in an iteration, because GitHub fills a new iteration field with three of them. Moves between two iterations, or after the last one, are in no sprint; the page says so when no sprint is running.

### Stages

| Stage | Statuses |
|---|---|
| In development | WIP statuses, except the ones below |
| Delivered | Development is finished: "Delivered", "Ready for release", "External testing", "To be deployed", "To be released", and every WIP column to the right of "Delivered" on that board |
| Done | DONE statuses |

A status mapping can say otherwise, on any level: "After development" or "Still in development". This changes only the sprint report. For flow analytics both are WIP.

### Figures

| Figure | Calculation |
|---|---|
| Started | First move into development, within the sprint |
| Still in progress | In development at the end of the sprint, or now while it runs. Closed issues are left out |
| Carried over | The part of it that started before the sprint |
| Delivered | Last delivery within the sprint. An item that goes to DONE without being delivered counts as delivered on that day |
| Done | Entered DONE within the sprint and stayed there |
| Returned | Moved from delivered or done back to development or to do |
| Development lead time | Started until delivered. Left out: items that skipped a step, or whose start is not known |
| Release lead time | Delivered until done. Left out in the same cases |
| Planned | In this iteration at some moment after the sprint began |
| Moved, date not known | Found in another stage in the sprint, by a move without a date. See section 5 |
| Unplanned | Delivered in the sprint without being planned in it |
| Scope at the start | In the iteration at the first synchronisation after the first day of the sprint. Planning on that day is no change |
| Added later | Came in after that, also when it left again |
| Removed | Was in the sprint at some moment and not at its end, or now. Work that moves on after the end does not count |

- **Suggested SLE:** the 85th percentile of the development lead time over the last six months, in whole days. With fewer than 20 items it uses twelve months; with fewer than 20 there too, there is none. Release has its own figure.
- **Work item age:** days since the start for items in development, and since the delivery for items waiting for release. Archived cards no longer wait. Closed issues do, because delivered work is often closed on GitHub before its release.
- **Forecast:** draws random days from the last six months until the length of a sprint is reached, 10,000 times. The figure is what 85% of those runs reach. Bulk changes are left out. The same data gives the same answer. Needs 20 deliveries.
- **Cumulative flow:** items per stage at the end of each of the last 26 weeks. Done counts from the start of the chart.
- **Needs attention today:** open items that are blocked, in development for longer than the suggested SLE, or in development without a status move for 7 days (a setting). It shows today, whichever sprint is chosen. Delivered items are listed only when they are blocked. Blocked follows the same statuses and labels as flow analytics.
- **Time per column:** days in a column, all visits added up. An item counts on the day it leaves the column for the last time. Left out: items that are still there, and items with a visit whose start is not known. DONE columns and columns that are no longer on the board are not shown.
- **Slowest deliveries:** the five longest development lead times of a sprint, split over the development columns. "Other columns" is the rest: back in the backlog, delivered and returned, or in a column that is no longer on the board.
- **Of which delivered**, in the scope table, counts items delivered before the end of the sprint, also those delivered before it began.
- **Scope is not recorded** when the synchronisation that fixes the start came more than two days after the first day, or when the sprint began before the application recorded it. The page then says so instead of showing zero. Changes are seen at a synchronisation: a change that is undone before the next one is missed.
- **What GitHub does not tell:** it keeps no history of the iteration of a card. The synchronisation records changes from the first run with this report. For sprints before that, a card that moved on to a later sprint is missing from Planned.

## 9. What changed

**Decided on 2026-12-29.** One week, from Monday to Sunday in the reporting time zone, for every open board. It uses the stages of the sprint report and only issues. The page compares the stage of a card at the start of the week with the stage at the end, or now while the week runs. A card counts at most once per kind, and on each board it is on.

| Kind | Calculation |
|---|---|
| New on the board | Added to the board in the week, also without a status |
| Started | Was in the backlog, and entered development in the week |
| Delivered | Was not delivered at the start, and is at the end. The last delivery gives the date. Straight to DONE counts too |
| Done | Was not DONE at the start, and is at the end |
| Moved back | Ended in an earlier stage than it began in |
| Moved and returned | Changed stage, and ended in the stage it began in |
| Past the SLE | Reached the suggested SLE in the week while in development. The SLE is the one of today, also for earlier weeks |

- A move between two columns of the same stage is no change.
- A card that was already in a column when first seen did not move there. Without a known start, it is not in "Past the SLE".
- **Moves without a date** count only when they were certainly made in this week. See section 5. The page names the number of cards left out for this reason.
- **Bulk changes**, as in section 5, are counted apart from the other cards, and shown as one line. New cards count as bulk when that many are added within ten minutes.
- The page does not show who moved a card, because the application shows no figures per person.

## 10. The data quality page

Every issue on an open board, except archived cards, excluded statuses and issues closed as not planned or duplicate.

| Problem | When |
|---|---|
| Delivered for too long | More than 90 days since its delivery (a setting) and not DONE. Whether the issue is closed does not matter |
| In development for too long | Open, and started more than 90 days ago (the same setting) |
| Closed, but not delivered or done | Closed on GitHub, with a card in the backlog or in development |
| Done, but still open | DONE on the board, open on GitHub |
| No status | The card has no status now |
| Status without a meaning | It is, or was, in a status without a mapping. Other problems are not checked then |
| In development in an ended sprint | Open and in development, in an iteration that is over |

**Boards without a current sprint** use iterations, but the newest one is over and cards moved after it. That is one message for the board; its cards are then not listed for the ended sprint.
