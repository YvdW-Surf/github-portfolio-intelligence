# User interface

Phase 2 design, 2026-12-18. **Approved.** The [implementation plan](IMPLEMENTATION_PLAN.md) shows what has been built.

## 1. Navigation

```mermaid
flowchart LR
  P[Portfolio] --> PL[Projects] --> PD[Project detail]
  P --> RL[Repositories] --> RD[Repository detail]
  P --> F[Flow analytics]
  P --> REL[Relationships]
  P --> TT[Ticket tree] --> W
  P --> TL[Ticket timeline] --> W
  P --> ML[Missing links] --> GH
  PD --> L[Work item list]
  F --> L
  L --> W[Work item history] --> GH([GitHub])
  PD <--> RD
  REL --> PD
  REL --> RD
  P --> C[Configuration]
```

| Menu | Content | Visible to |
|---|---|---|
| Portfolio | Key figures, trends and what needs attention | Everyone |
| What changed | One week on all boards: new, started, delivered, done, moved back, past the SLE | Everyone |
| Projects | Searchable list, then detail | Everyone |
| Repositories | Searchable list, then detail | Everyone |
| Flow analytics | Compare organisations, projects, periods and work types | Everyone |
| Sprint report | One board per sprint: counts, lead times, SLE, ageing, forecast | Everyone |
| Data quality | Cards and boards that make figures less reliable, with a link to correct them on GitHub | Everyone |
| Relationships | Map of boards and repositories that narrows on a click, with a table as second view | Everyone; editing for Editors |
| Ticket tree | Tickets with the tickets below them, per repository, coloured by how far they are | Everyone |
| Ticket timeline | When the work on chosen tickets started and ended, per week, month or quarter, with arrows between tickets that wait | Everyone |
| Missing links | Tickets that name each other without a link, similar epics, and parents without the type Epic | Everyone; dismissing for Editors |
| Discovery report | What was found, what could not be read, and messages of the latest synchronisation | Everyone |
| Configuration | Statuses, work types, blocked rules and health weights per level | Editors |
| Administration | Organisations, users, sync, audit log | Administrators |

On every page: filters, data freshness, Sync Now (for Editors) and theme.

## 2. Portfolio page

```text
┌──────────────────────────────────────────────────────────────────┐
│ Portfolio      [Organisation] [Project] [Last 12 weeks] [Views]  │
│ Last successful sync: today 06:02                    [Sync now]  │
├──────────────────────────────────────────────────────────────────┤
│ NEEDS ATTENTION                                                  │
│ ! Ageing work        ! Failing CI       ! Unmapped statuses      │
├────────────────┬────────────────┬────────────────┬───────────────┤
│ In progress    │ Completed      │ Median cycle   │ Blocked       │
│ count, trend   │ count, trend   │ days, coverage │ count, age    │
├────────────────┴────────────────┼────────────────┴───────────────┤
│ Completed per week              │ Work in progress over time     │
├─────────────────────────────────┼────────────────────────────────┤
│ Cycle time trend                │ Work by type                   │
├─────────────────────────────────┼────────────────────────────────┤
│ Project health                  │ CI state                       │
└─────────────────────────────────┴────────────────────────────────┘
```

**Needs attention** comes first, because it answers where to look today: ageing work, blocked work, failing CI, repositories in poor health and items left out because a status has no meaning yet. Totals for the whole portfolio are in a smaller line below the key figures.

**Arrange** moves widgets up or down and hides them. The layout is personal; "Restore the standard layout" removes it. Widgets move with buttons rather than by dragging, so it also works with a keyboard.

**Views** save the current page with its filters under a name, at most 50 per person. The menu is on the Portfolio, Flow analytics, Projects, Repositories, Relationships, Ticket tree, Ticket timeline and Missing links pages and on the item lists.

**Detail pages** open from the lists:

- A project: its flow figures, cards by status, confirmed repositories and the oldest work in progress.
- A repository: the health calculation, workflows with their latest five runs, the latest releases and the projects it belongs to.
- A work item: its periods on every board you may see, what each status means with the mapping as it is now, and which starts are estimated.

## 3. Status configuration

```text
┌ Status mapping: PHP development ─────── inherits: OpenConext ────┐
│ ! 1 status needs a decision                                      │
├─────────────┬──────────────────────┬──────────────┬──────────────┤
│ TO DO       │ WIP                  │ DONE         │ EXCLUDED     │
│ New      33 │ In Progress  active  │ Done         │              │
│ Backlog  17 │ In Review    active  │              │              │
│             │ Ready for    waiting │              │              │
│             │ release              │              │              │
├─────────────┴──────────────────────┴──────────────┴──────────────┤
│ UNMAPPED: Delivered   suggestion: DONE      [Accept] [Choose...] │
│ Effect: completed +24, median cycle time 12.8 → 9.2 days         │
│                                         [Cancel] [Save changes]  │
└──────────────────────────────────────────────────────────────────┘
```

The figures above are examples. The effect is calculated before saving. Statuses can be dragged, or moved with a menu and the keyboard.

## 4. Patterns used everywhere

- **Every figure opens the list of items behind it,** with the same filters. The list also shows the items left out and why.
- **Every list sorts and filters per column,** by several columns at once. Search covers all details of all items. Clicking a name sorts; filtering has its own icon, so both work with a keyboard and on a phone.
- **Filters and sorting are part of the page address,** so a view can be shared. The receiver sees only what they are allowed to see.
- **Coverage sits next to the figure,** for example "9.2 days, from 62% of items".
- **Status is never shown by colour alone.** An icon and a word go with it.
- **States:** loading placeholders, an empty state that says what to do next, and errors with a retry button.
- **Old data stays visible** when a sync fails, with the time of the last success.
- **Small screens:** cards stack and tables show the main columns. On the relationship map the details come above the two columns. A wide ticket tree and the timeline scroll inside their own area.
- Personal layouts and views never change shared settings.

## 5. Colours

| Meaning | Colour | Icon |
|---|---|---|
| TO DO | Grey | Empty circle |
| WIP | Blue | Half circle |
| DONE, healthy | Green | Check |
| Warning | Amber | Triangle |
| Critical, blocked | Red | Stop |
| Unknown | Grey, striped | Question mark |

Colours are CSS variables for light and dark mode, checked for WCAG AA contrast.
