# Database design

Phase 2 design, 2026-12-18. **Approved.** The [implementation plan](IMPLEMENTATION_PLAN.md) shows what has been built.

PostgreSQL with Entity Framework Core migrations. The model has 28 tables, against more than 40 in the original concept. [Section 5](#5-differences-from-the-original-concept) explains what was combined.

## 1. Portfolio, work and history

```mermaid
erDiagram
  organisation ||--o{ repository : owns
  organisation ||--o{ project : owns
  project ||--o{ project_status : has
  project ||--o{ project_iteration : has
  project_iteration ||--o{ planned_item : plans
  project_item ||--o{ planned_item : "planned in"
  project ||--o{ project_repository : relates
  repository ||--o{ project_repository : relates
  repository |o--o{ work_item : contains
  project ||--o{ project_item : contains
  work_item ||--o{ project_item : "appears on"
  work_item ||--o{ dismissed_link : "needs no link with"
  project_item ||--o{ status_period : "passes through"
  work_item |o--o{ event_record : has
  project |o--o{ event_record : has
  repository ||--o{ workflow : has
  workflow ||--o{ workflow_run : has
  repository ||--o{ release : has
  repository ||--o{ repository_snapshot : "recorded daily"
  project ||--o{ project_snapshot : "recorded daily"

  organisation {
    bigint id PK
    text github_id UK
    text login
    bigint installation_id
    boolean is_connected
    boolean counts_in_totals
    timestamptz last_successful_sync
  }
  repository {
    bigint id PK
    text github_id UK
    text full_name
    text visibility
    text role "Code, Planning, Fork, Infrastructure"
    bigint role_set_by FK "empty while suggested"
    timestamptz last_commit_at
    timestamptz last_human_commit_at
    boolean is_archived
    timestamptz missing_since
  }
  project {
    bigint id PK
    text github_id UK
    int number
    boolean is_private
    boolean is_closed
    boolean is_hidden
    timestamptz missing_since
  }
  project_status {
    bigint id PK
    bigint project_id FK
    text name
    boolean is_current
    timestamptz first_seen
    timestamptz last_seen
  }
  project_iteration {
    bigint id PK
    bigint project_id FK
    text github_id "unique per project"
    text title
    date start_date
    int days
    timestamptz missing_since
    timestamptz scope_fixed_at "first synchronisation after day one"
  }
  planned_item {
    bigint id PK
    bigint iteration_id FK
    bigint project_item_id FK
    timestamptz first_seen
    timestamptz removed_at "kept, because GitHub has no history of it; coming back adds a row"
  }
  project_repository {
    bigint id PK
    bigint project_id FK
    bigint repository_id FK
    boolean is_linked
    int item_count
    int inferred_references
    text decision "none, confirmed, rejected, added"
  }
  work_item {
    bigint id PK
    text github_id UK
    text kind "issue, pull request, draft"
    text state
    text close_reason
    text issue_type
    text_array labels
    text_array referenced_from
    text parent_github_id "may be unknown here"
    text_array blocked_by "GitHub IDs"
    text_array checklist "such as acme/api#12"
    text_array mentioned_in "GitHub IDs"
    date due_on "of its milestone"
    timestamptz created_at
    timestamptz closed_at
    boolean created_at_unreliable
    timestamptz missing_since
  }
  dismissed_link {
    bigint id PK
    bigint first_id FK "the lower work item id"
    bigint second_id FK
  }
  project_item {
    bigint id PK
    text github_id UK
    bigint project_id FK
    bigint work_item_id FK
    text current_status
    jsonb fields
    boolean is_archived
    timestamptz missing_since
  }
  event_record {
    bigint id PK
    text source "github or observed"
    text external_id
    bigint project_id FK
    bigint work_item_id FK
    bigint project_item_id FK
    text previous_status
    text status
    timestamptz occurred_at
    timestamptz observed_at
    timestamptz observed_after
  }
  status_period {
    bigint id PK
    bigint project_item_id FK
    bigint project_id FK
    text status
    timestamptz started_at
    timestamptz ended_at
    boolean start_is_known
    text quality
  }
  workflow {
    bigint id PK
    text github_id UK
    text name
    boolean is_github_managed
    text state
  }
  workflow_run {
    bigint id PK
    text github_id UK
    text conclusion
    text branch
    timestamptz started_at
    int duration_seconds
  }
  release {
    bigint id PK
    text github_id UK
    text tag
    boolean is_prerelease
    timestamptz published_at
  }
  repository_snapshot {
    bigint repository_id PK
    date day PK
    int open_issues
    int open_pull_requests
    text ci_state
  }
  project_snapshot {
    bigint project_id PK
    date day PK
    text status PK
    int item_count
  }
```

## 2. Identity, configuration and synchronisation

```mermaid
erDiagram
  app_user ||--o{ organisation_access : granted
  organisation ||--o{ organisation_access : grants
  organisation_access ||--o{ project_access : "limited to"
  project ||--o{ project_access : "chosen in"
  app_user ||--o{ saved_view : owns
  app_user ||--o{ audit_log : causes
  organisation |o--o{ status_mapping : overrides
  project |o--o{ status_mapping : overrides
  organisation |o--o{ classification_rule : overrides
  project |o--o{ classification_rule : overrides
  organisation |o--o{ setting : overrides
  repository |o--o{ setting : overrides
  organisation |o--o{ health_rule : overrides
  sync_run ||--o{ sync_message : reports

  app_user {
    bigint id PK
    bigint github_user_id UK
    text login
    text role
    boolean is_active
  }
  organisation_access {
    bigint user_id PK
    bigint organisation_id PK
    boolean include_private
    boolean selected_only "only the projects in project_access"
  }
  project_access {
    bigint user_id PK
    bigint organisation_id PK
    bigint project_id PK
  }
  saved_view {
    bigint id PK
    bigint user_id FK
    text kind "filter or dashboard"
    text name
    jsonb content
  }
  audit_log {
    bigint id PK
    bigint user_id FK
    text action
    jsonb old_value
    jsonb new_value
    timestamptz occurred_at
  }
  status_mapping {
    bigint id PK
    bigint organisation_id FK "empty for the portfolio"
    bigint project_id FK "empty unless project level"
    text status_key
    text category "ToDo, Wip, Done, Excluded"
    text activity "Active, Waiting, Blocked"
    boolean after_development "empty: name and column order decide"
    bigint confirmed_by FK
    timestamptz confirmed_at
  }
  classification_rule {
    bigint id PK
    bigint organisation_id FK
    bigint project_id FK
    text purpose "WorkType or Blocked"
    text match_on "IssueType or Label"
    text match_value
    text result
    int priority
  }
  setting {
    bigint id PK
    text scope
    text key
    jsonb value
  }
  health_rule {
    bigint id PK
    bigint organisation_id FK "empty for the portfolio"
    text role "Code, Fork, Infrastructure"
    text indicator
    int weight "0 to 100"
    boolean is_enabled
    bigint changed_by FK
    timestamptz changed_at
  }
  sync_run {
    bigint id PK
    text state
    timestamptz started_at
    timestamptz finished_at
    timestamptz heartbeat_at
    timestamptz waiting_until
    int requests "and counters per kind"
  }
  sync_message {
    bigint id PK
    bigint sync_run_id FK
    bigint organisation_id FK
    boolean is_private
    text subject
    text message
  }
```

## 3. Important rules

**Mapping uses names, not option IDs.** Status history contains only names, and 544 recorded changes use names that no longer exist. `status_key` is the name in lower case, without leading emoji or extra spaces. `Done`, `✅ Done` and `done` therefore share a mapping.

**Events are the source; periods are derived.** `event_record` is only added to. `status_period` can be rebuilt from it at any time. It stores status names without a category, so changing a mapping needs no rebuild.

**Manual decisions are separate columns.** Sync writes `is_linked`, `item_count` and `inferred_references`. It never writes `decision`. A rejected relationship stays rejected, even when GitHub reports it again, and the conflict is shown.

**Links between tickets are GitHub IDs, not foreign keys.** A parent or blocking issue can be one that is read later or that the application does not know. The page leaves out links to tickets that the user may not see. `checklist` and `mentioned_in` hold what may become a link. They and `due_on` are read while an issue is open. The text of an issue is not stored, only the issues that its checklists name.

**Nothing disappears.** Sync sets `missing_since` instead of deleting rows.

**Two times per event.** `occurred_at` is GitHub's time and `observed_at` is when the application saw it. `occurred_at` is empty when only the second is known.

## 4. Uniqueness and indexes

| Table | Unique on | Purpose |
|---|---|---|
| Tables from GitHub | `github_id` | Repeating a sync creates no duplicates |
| `event_record` | `source`, `external_id` | Same. Observed changes use a key made of item, old status, new status and sync run |
| `project_repository` | `project_id`, `repository_id` | One row for each pair |
| `dismissed_link` | `first_id`, `second_id` | One row for each pair of tickets, whichever names the other |
| `status_mapping` | `scope`, organisation or project, `status_key` | One mapping per level |
| `sync_run` | Partial index on active runs | Only one active sync |

| Index | Used by |
|---|---|
| `status_period (project_item_id, started_at)` | Cycle time, rebuilding |
| `status_period (started_at, ended_at)` | WIP on a given date |
| `work_item (closed_at)`, `work_item (repository_id, state)` | Throughput, open work |
| `work_item (labels)` as GIN | Label filters |
| `project_item (project_id, current_status)` | Boards, unmapped statuses |
| `workflow_run (workflow_id, started_at)` | Latest state, failure trend |
| `event_record (work_item_id, occurred_at)` | Item timeline |

## 5. Differences from the original concept

| Original | Now | Reason |
|---|---|---|
| A table per event type | `event_record` | Same shape, and new types need no migration |
| Issues and PullRequests | `work_item` with `kind` | Both appear on boards and have the same history |
| Labels, IssueLabels | `labels` array | Only used for filtering and matching |
| ProjectFields | `fields` in `project_item` | Field names differ per project |
| Roles, UserRoles | `role` on the user | Three fixed roles |
| Global, organisation and project settings | `setting` with a scope | One way to handle overrides |
| MetricSnapshots | Left out | Calculated on request; see [ARCHITECTURE.md](ARCHITECTURE.md#2-main-decisions) |
| `sync_checkpoint` table | Checkpoint columns: `issues_read_at`, `pull_requests_read_at` and `workflows_read_at` on `repository`, `items_read_for` on `project`, `history_read_for` on `project_item` | Each repository, board and card continues from its own point. Built in phase 5 |
| `event_record.data`, `event_type` | Columns for the old and new status | Status changes are the only kind of event so far; plain columns are easier to query |
| `scope` column on `status_mapping` and `classification_rule` | `organisation_id` and `project_id`, both empty for the whole portfolio | Real foreign keys; a check allows at most one. Built in phase 6 |
| `classification_rule` matching a project field | Issue type and labels only | The synchronisation reads only the Status field. Can be added when a team needs it |
| `health_rule.scope` and `thresholds` | `organisation_id` (empty for the portfolio) and the stale-age settings | Ages were already settings per organisation, so the rule holds only a weight and whether it counts. Built in phase 7 |
| `status_period.is_bulk_change` | Computed with the metrics | Depends on other cards and a setting, so storing it would need a rebuild after every change |
| GitHubAppInstallations, GitHubConnections | `is_connected` on the organisation; `installation_id` stays empty until a GitHub App is used | One token for all organisations |
| SavedViews, DashboardLayouts, UserPreferences | `saved_view` with `kind` | All are personal, named content |
| Not present | `organisation_access` | Private data needs explicit permission |
