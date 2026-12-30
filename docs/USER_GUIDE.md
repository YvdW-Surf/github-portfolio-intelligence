# User guide

For everyone who reads the figures. Editors also find here how to give statuses their meaning. Administrators set up the application with [AUTHENTICATION.md](AUTHENTICATION.md), [CONFIGURATION.md](CONFIGURATION.md) and [DOCKER.md](DOCKER.md).

## What you see

You see only the organisations an administrator gave you access to, and private data only where you were given that too. An administrator can also give you access to selected projects only; you then see those projects with all their cards, and the public repositories linked to them. Totals cover only what you may see. A public card from a private repository shows as "1 private item", without title or link.

The figures are as fresh as the last synchronisation, which runs every day. The time of the last successful one is at the top of the page. When a synchronisation fails, the older data stays visible and the page says so.

## Where to look first

The **Portfolio** page starts with **Needs attention**:

| Signal | Means |
|---|---|
| Ageing work | In progress longer than 85% of the completed items took. Shown from 20 completed items |
| Blocked | In a status that means blocked, or with a blocking label |
| Failing CI | The latest run on the default branch failed |
| Poor health | A health score below 50 |
| Status without a meaning | Items left out of the figures until an editor maps their status |

Every figure and every count is a link. It opens the items behind it, with the same filters. Items that are left out are listed with the reason, and an item opens its full history: each board, each status, and when it changed.

## Reading the figures

- **Completed** means the item entered a status that means *done*, on every board it is on, and stayed there. Closing the issue alone does not count. Only issues count, not pull requests.
- **No known date:** GitHub does not record the date of every move. Such an item is done, but it is not counted in a week or sprint, or in the times. The pages say how many there are.
- **Cycle time** runs from the first time an item was in progress until it was done. The median is the main figure, because a few very long items would make an average misleading.
- **From 62% of items** next to a figure says how many items it is based on. Items without a known start, or that skipped *in progress*, are not in it.
- **Estimated** or **Incomplete** says how far the data can be trusted. [METRICS.md](METRICS.md) explains every rule.
- **Health** is a score from 0 to 100. Select it to see each part of the calculation. Unknown parts are left out, and the score is marked incomplete.

## Sprint report

**Sprint report** shows one board per sprint. Sprints come from the iterations of the board; without iterations it uses periods of two weeks. The counts follow the moves of issues on the board, also when an issue was never put in the iteration.

- **Needs attention today** lists open work that is blocked, takes longer than the SLE or has not moved for a week, with the reason. Useful in a daily stand-up. The last activity on GitHub shows whether someone is working on it all the same.
- **Started, still in progress, delivered, done:** select a figure to list its items below it.
- **Development lead time** runs from started to delivered, **release lead time** from delivered to done. Each says for how many items it is known. Items that skip a column have no lead time; "How well the board was kept" counts them.
- **Suggested SLE** (service level expectation): 85% of past items were delivered within this many days. Use it as a starting point for a team agreement.
- **Work item age** shows open work against that SLE. Items close to or above the line are worth discussing first.
- **Scope change** shows what was in the sprint at its start, what was added or removed later, and how much of each was delivered. It works for sprints that began after this was installed, and needs the daily synchronisation.
- **Time per column** shows where work spends its time, over six months and in the chosen sprint. **Slowest deliveries** shows the same for the five items that took longest.
- **Waiting for release** shows what is delivered but not done, and for how long.
- **Forecast** says how many items the team will probably deliver in a next sprint, from its own pace.

The line under the sprint choice names which columns count as in development, delivered and done. If that is wrong for a board, an editor can set it under **Configuration** on the level of that project: "After development" or "Still in development".

## What changed

**What changed** shows one week on all boards. It opens on the last full week; step to other weeks with the buttons beside the dates. The Portfolio page shows the same totals.

- Select a total to see only those cards. A card is listed once per project, with everything that happened to it and its column before and after.
- **Moved and returned** means that a card changed stage and ended the week where it began.
- **Past the SLE** lists work that became older than the suggested SLE in that week.
- Many cards moved in one go, such as a clean-up, are shown as one line and are not part of the totals.

## Data quality

**Data quality** lists cards that make the figures less reliable, such as work that has been in Delivered for more than 90 days. Select a number to list the cards behind it, then correct them on GitHub with the link at the end of the row. They leave the list after the next synchronisation. An administrator can change the 90 days under **Settings**.

## Relationships

**Relationships** shows which repositories belong to which boards, as a map: boards on the left, repositories on the right. A solid line is confirmed, and thicker with more cards. A dashed line is a suggestion, because issues refer to each other.

- Select a board or repository to see only what is connected to it, and one step further. Select it again, or press Escape, to see everything.
- The panel says why each relationship is there. For a board it also names other boards with the same cards.
- Select a line to see one relationship.
- Closed boards are left out until you tick **Closed boards**. Rejected relationships are only in the table and in the panel.
- **Table** has all relationships as a list, to sort, filter and export. Editors can add a relationship there: choose a project and a repository that are not related yet.
- Editors confirm or reject a suggestion in the panel or in the table, and can undo it. A synchronisation never changes a decision.

## Ticket tree

**Ticket tree** shows how tickets belong together: a higher ticket on top, and the tickets below it grouped per repository. The page starts with all tickets that have tickets below them, epics first. The search also looks inside the trees.

- Select a ticket to open its tree. A ticket with its own tickets below it opens as a new tree; any other ticket shows its details in the panel, with links to its history and to GitHub.
- The colour and the four steps show how far a ticket is: to do, in development, in review or test, delivered, done. They follow the meaning of the status on its board, so a closed ticket that is not in a done status is marked "closed" and does not count as done. A status without a meaning has no colour.
- "Waits for" appears while a ticket is blocked by another open ticket.
- "3 of 8 done" counts the tickets at the ends of the branches, not the ones in between.
- A ticket on several boards shows the status of an open board, the one that changed last.

The links come from GitHub: **sub-issues** for the tree and **blocked by** for waiting. Change them there; they appear here after the next synchronisation. Links to tickets you may not see are left out, without a mention.

## Ticket timeline

**Ticket timeline** shows when the work on tickets started and ended. It starts with all open tickets that have tickets below them.

- Choose what to see under **Tickets**: all open trees, one tree, the tickets that wait for each other, or only tickets that you add yourself. **Timeline** in the panel of the ticket tree opens the same tree here.
- **Add a ticket** finds any ticket by its name or number, such as `api#12`, also one without links. The cross behind a name takes it off the timeline. This changes only your view. Save it under **Views** to keep it.
- Switch between weeks, months and quarters, and move with the arrows. The vertical line is today.

| You see | It means |
|---|---|
| A bar | From the first status in progress until done. Its colour is the current stage, as in the ticket tree |
| A thin bar | A ticket with tickets below it: from the first start below it until the last end |
| A bar without a rounded end | Still in progress |
| A dotted left side | It started then or earlier; the exact day is not known |
| A dashed box at today | Open, without dates: not started, or nothing shows when |
| A red arrow | The ticket at its point waits for the other one. Grey when it no longer has to. A ticket outside the visible period has its end of the arrow at the edge |
| A diamond | The due date of the milestone on GitHub |

A bar ends when the ticket is done, when it is closed without being done, or when it goes back to the backlog; the panel says which. Start and end follow the same rules as **Flow analytics**. The timeline shows what happened. The only date in the future is that of a milestone; the application does not read planned dates from boards.

## Missing links

**Missing links** lists relationships that people wrote in open tickets but did not make a link on GitHub. These are suggestions; the application never changes a ticket.

| Part | What to do |
|---|---|
| In its checklist | The other ticket is probably a child. Add it as a sub-issue |
| Mentions it | Often only "see also", and then nothing has to change. Look first at mentions between different repositories |
| Epics that may belong together | Open epics without a parent whose titles start with the same two words. Put one ticket above them, or close a duplicate |
| Work as an epic, without the type | They have tickets below them. Give them the type Epic on GitHub if they are one |

- Titles open the ticket on GitHub, where you make the link. The suggestion leaves the list after the next synchronisation.
- Editors can take a suggestion off the list with **Not a link**. That counts for everyone, and nothing changes on GitHub. **Dismissed too** shows them again, with **Undo**.
- A ticket that already has a parent is not suggested as a child, because GitHub allows only one parent.
- GitHub can put a sub-issue on the board of its parent by itself. Turn off **Auto-add sub-issues to project** in the workflows of that board first if you do not want that.
- When a ticket you may not see is involved, the suggestion is left out.

## Filters, views and exports

- **Search** looks through everything known about every item, also what no column shows: descriptions, topics, labels, board names, tags. Several words must all match, in any order.
- **Sort** by clicking a column name: ascending, descending, then the standard order again. Hold Shift and click to sort by a second or third column. Without a keyboard, use the icon beside the name and "Then sort by this". Empty values always come last.
- **Filter a column** with the icon beside its name. All filters and the search work together, on all items and not only on the rows on screen. The labels above the table show what is active; click one to remove it.
- CI sorts from the worst state to the best.
- The **audit log** has its own filters. They search the whole log, also the part that is not shown yet.
- Filters and sorting are part of the page address. Copy the address to share what you see; the receiver sees only what they may see.
- **Views** saves the page with its filters under a name. Your views are yours alone.
- **Arrange** on the Portfolio page moves or hides widgets, for you only.
- **Export CSV** on Projects, Repositories, Relationships, Missing links and the item lists downloads all rows that match, with the filters and the order of the page. Dates are written as `2026-12-21` and decimals with a point. In Excel, open the file through **Data > From Text/CSV** if everything lands in one column.

## For editors: give statuses their meaning

Board statuses have names that differ per team. The figures only use them once each name has a meaning: *to do*, *in progress* (active, waiting or blocked), *done* or *excluded*.

1. Open **Configuration** and choose the level. Each status is listed with its number of cards, the meaning that applies now and a suggestion.
2. Choose a meaning, or accept the suggestion. Nothing changes until you save.
3. Before saving, the page shows the effect over the last twelve weeks: completed items, median cycle time, coverage and items left out.

A meaning can be set for all organisations, one organisation or one project; the most specific one applies. Only administrators change the level of all organisations. Every change is recorded in the audit log.

Editors also confirm or reject the suggested links between projects and repositories, and can set the role of a repository, such as *planning* or *infrastructure*, which changes how its health is calculated.
