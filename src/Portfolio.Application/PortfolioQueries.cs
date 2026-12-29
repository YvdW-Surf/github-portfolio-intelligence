using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

/// <param name="Ci">Null for archived repositories: their runs are not read.</param>
public sealed record RepositoryView(long Id, string Organisation, string Name, string? Description, string Url, bool IsPrivate, string? Language, RepositoryRole Role, bool IsArchived, bool IsEmpty,
    DateTimeOffset? LastCommitAt, DateTimeOffset? LastHumanCommitAt, int OpenIssues, int OpenPullRequests, string? LatestRelease, DateTimeOffset? LatestReleaseAt, string? LatestTag, CiState? Ci, int Projects, DateTimeOffset? MissingSince, IReadOnlyList<string> Topics);
public sealed record StatusCount(string Name, bool IsCurrent, int Items);
public sealed record RunView(string Status, string? Conclusion, string Event, string Url, DateTimeOffset StartedAt, int? DurationSeconds);
/// <param name="IsGitHubManaged">Such as Dependabot Updates: shown, but not counted as the repository's own CI.</param>
/// <param name="Runs">The latest runs on the default branch, newest first.</param>
public sealed record WorkflowView(string Name, string Url, bool IsActive, bool IsGitHubManaged, CiState State, IReadOnlyList<RunView> Runs);
public sealed record ReleaseView(string? Name, string Tag, string Url, bool IsPrerelease, DateTimeOffset PublishedAt);
public sealed record RepositoryDetailView(long Id, IReadOnlyList<WorkflowView> Workflows, IReadOnlyList<ReleaseView> Releases);
public sealed record ProjectView(long Id, string Organisation, int Number, string Title, string? Description, string Url, bool IsPrivate, bool IsClosed, DateTimeOffset UpdatedAt,
    int Items, int ArchivedItems, int WithoutStatus, int Unreadable, IReadOnlyList<StatusCount> Statuses, int Repositories, DateTimeOffset? MissingSince, bool HasIterations);
public sealed record CiCount(CiState State, int Repositories);
public sealed record NotCounted(IReadOnlyList<string> Organisations, int Forks, int Archived, int Missing);
public sealed record OverviewView(int Organisations, int Projects, int Repositories, int OpenIssues, int OpenPullRequests, IReadOnlyList<CiCount> Ci, NotCounted NotCounted);
/// <param name="CardsWithHistory">Cards whose status changes GitHub recorded.</param>
/// <param name="CardsDifferingFromHistory">Cards whose current status differs from the last change GitHub recorded, so the change was observed instead.</param>
public sealed record ReportRow(string Organisation, bool IsConnected, bool IncludesPrivate, bool SelectedProjectsOnly, DateTimeOffset? LastSuccessfulSync, DateTimeOffset? LastFullSync,
    int CardsWithHistory, int CardsDifferingFromHistory, int Repositories, int PrivateRepositories, int ArchivedRepositories, int Forks, int EmptyRepositories,
    int Projects, int ClosedProjects, int BoardItems, int ArchivedBoardItems, int UnreadableBoardItems, int Issues, int PullRequests, int Workflows, int Releases, int UnreliableCreationDates, int Missing);

/// <summary>Read-only pages. Every query starts from what the user may see, so that totals never include hidden data.</summary>
public class PortfolioQueries(IPortfolioDb db)
{
    public async Task<OverviewView> OverviewAsync(AccessScope scope, CancellationToken ct)
    {
        var organisations = await Organisations(scope).ToListAsync(ct);
        var counted = organisations.Where(o => o.CountsInTotals).Select(o => o.Login).ToHashSet();
        var all = (await RepositoriesAsync(scope, ct)).Where(r => counted.Contains(r.Organisation)).ToList();
        // One reason per repository, so that the numbers add up.
        var present = all.Where(r => r.MissingSince is null).ToList();
        var active = present.Where(r => !r.IsArchived).ToList();
        var included = active.Where(r => r.Role != RepositoryRole.Fork).ToList();
        var projects = (await ProjectsAsync(scope, ct)).Count(p => counted.Contains(p.Organisation) && p is { MissingSince: null, IsClosed: false });
        return new(counted.Count, projects, included.Count, included.Sum(r => r.OpenIssues), included.Sum(r => r.OpenPullRequests),
            [.. included.GroupBy(r => r.Ci!.Value).OrderByDescending(g => g.Key).Select(g => new CiCount(g.Key, g.Count()))],
            new([.. organisations.Where(o => !o.CountsInTotals).Select(o => o.Login)], active.Count - included.Count, present.Count - active.Count, all.Count - present.Count));
    }

    public async Task<IReadOnlyList<RepositoryView>> RepositoriesAsync(AccessScope scope, CancellationToken ct)
    {
        var organisations = await Organisations(scope).ToDictionaryAsync(o => o.Id, o => o.Login, ct);
        var repositories = await db.VisibleRepositories(scope).AsNoTracking().OrderBy(r => r.FullName).ToListAsync(ct);
        var visible = db.VisibleRepositories(scope).Select(r => r.Id);
        var ci = (await db.Workflows.Where(w => visible.Contains(w.RepositoryId) && w.IsActive && !w.IsGitHubManaged && w.MissingSince == null)
            .Select(w => new { w.RepositoryId, w.State }).ToListAsync(ct)).ToLookup(w => w.RepositoryId, w => w.State);
        var releases = (await db.Releases.Where(r => visible.Contains(r.RepositoryId) && r.PublishedAt != null && !r.IsDraft && r.MissingSince == null)
            .Select(r => new { r.RepositoryId, r.Tag, r.PublishedAt }).ToListAsync(ct)).GroupBy(r => r.RepositoryId).ToDictionary(g => g.Key, g => g.MaxBy(r => r.PublishedAt)!);
        var projects = (await ConfirmedAsync(scope, ct)).CountBy(x => x.RepositoryId).ToDictionary();
        return [.. repositories.Select(r => new RepositoryView(r.Id, organisations[r.OrganisationId], r.Name, r.Description, r.Url, r.IsPrivate, r.PrimaryLanguage, r.Role, r.IsArchived, r.IsEmpty,
            r.LastCommitAt, r.LastHumanCommitAt, r.OpenIssues, r.OpenPullRequests, releases.GetValueOrDefault(r.Id)?.Tag, releases.GetValueOrDefault(r.Id)?.PublishedAt, r.LatestTag,
            r.IsArchived ? null : Domain.Ci.OfRepository(ci[r.Id]), projects.GetValueOrDefault(r.Id), r.MissingSince, r.Topics))];
    }

    /// <summary>Workflows with their latest runs, and the latest releases, of one repository the user may see.</summary>
    public async Task<RepositoryDetailView> RepositoryAsync(AccessScope scope, long id, CancellationToken ct)
    {
        if (!await db.VisibleRepositories(scope).AnyAsync(r => r.Id == id, ct)) throw new RuleException("Repository not found.", RuleError.NotFound);
        var workflows = await db.Workflows.AsNoTracking().Where(w => w.RepositoryId == id && w.MissingSince == null).OrderBy(w => w.IsGitHubManaged).ThenBy(w => w.Name).ToListAsync(ct);
        var ids = workflows.Select(w => w.Id).ToArray();
        var runs = (await db.WorkflowRuns.AsNoTracking().Where(r => ids.Contains(r.WorkflowId)).OrderByDescending(r => r.StartedAt).ToListAsync(ct)).ToLookup(r => r.WorkflowId);
        var releases = await db.Releases.AsNoTracking().Where(r => r.RepositoryId == id && r.PublishedAt != null && !r.IsDraft && r.MissingSince == null)
            .OrderByDescending(r => r.PublishedAt).Take(10).ToListAsync(ct);
        return new(id,
            [.. workflows.Select(w => new WorkflowView(w.Name, w.Url, w.IsActive, w.IsGitHubManaged, w.State,
                [.. runs[w.Id].Take(5).Select(r => new RunView(r.Status, r.Conclusion, r.Event, r.Url, r.StartedAt, r.DurationSeconds))]))],
            [.. releases.Select(r => new ReleaseView(r.Name, r.Tag, r.Url, r.IsPrerelease, r.PublishedAt!.Value))]);
    }

    public async Task<IReadOnlyList<ProjectView>> ProjectsAsync(AccessScope scope, CancellationToken ct)
    {
        var organisations = await Organisations(scope).ToDictionaryAsync(o => o.Id, o => o.Login, ct);
        var projects = await db.VisibleProjects(scope).AsNoTracking().Include(p => p.Statuses).OrderBy(p => p.Title).ToListAsync(ct);
        var counts = (await BoardItems(scope).GroupBy(i => new { i.ProjectId, i.CurrentStatus })
            .Select(g => new { g.Key.ProjectId, g.Key.CurrentStatus, Items = g.Count(), Archived = g.Count(i => i.IsArchived), Unreadable = g.Count(i => i.WorkItemId == null) }).ToListAsync(ct)).ToLookup(x => x.ProjectId);
        var repositories = (await ConfirmedAsync(scope, ct)).CountBy(x => x.ProjectId).ToDictionary();
        var withIterations = (await db.ProjectIterations.Where(i => i.MissingSince == null && db.PlannedItems.Any(p => p.IterationId == i.Id)).Select(i => i.ProjectId).Distinct().ToListAsync(ct)).ToHashSet();
        return [.. projects.Select(p =>
        {
            var rows = counts[p.Id].ToList();
            return new ProjectView(p.Id, organisations[p.OrganisationId], p.Number, p.Title, p.Description, p.Url, p.IsPrivate, p.IsClosed, p.UpdatedAt,
                rows.Sum(r => r.Items), rows.Sum(r => r.Archived), rows.Where(r => r.CurrentStatus is null).Sum(r => r.Items), rows.Sum(r => r.Unreadable),
                [.. p.Statuses.OrderByDescending(s => s.IsCurrent).ThenBy(s => s.Position)
                    .Select(s => new StatusCount(s.Name, s.IsCurrent, rows.Where(r => r.CurrentStatus == s.Name).Sum(r => r.Items))).Where(s => s.IsCurrent || s.Items > 0)],
                repositories.GetValueOrDefault(p.Id), p.MissingSince, withIterations.Contains(p.Id));
        })];
    }

    public async Task<IReadOnlyList<ReportRow>> ReportAsync(AccessScope scope, CancellationToken ct)
    {
        var organisations = await Organisations(scope).ToListAsync(ct);
        var repositories = await db.VisibleRepositories(scope).AsNoTracking().ToListAsync(ct);
        var projects = await db.VisibleProjects(scope).AsNoTracking().ToListAsync(ct);
        var visible = db.VisibleRepositories(scope);
        var work = await (from w in db.WorkItems
                          join r in visible on w.RepositoryId equals (long?)r.Id
                          group w by r.OrganisationId into g
                          select new
                          {
                              g.Key,
                              Issues = g.Count(w => w.Kind == WorkItemKind.Issue && w.MissingSince == null),
                              PullRequests = g.Count(w => w.Kind == WorkItemKind.PullRequest && w.MissingSince == null),
                              Unreliable = g.Count(w => w.CreatedAtUnreliable && w.MissingSince == null),
                              Missing = g.Count(w => w.MissingSince != null),
                          }).ToDictionaryAsync(x => x.Key, ct);
        var history = await (from i in BoardItems(scope)
                             join p in db.Projects on i.ProjectId equals p.Id
                             where p.MissingSince == null
                             let github = db.EventRecords.Any(e => e.Source == EventSource.GitHub && e.ProjectItemId == i.Id)
                             let observed = db.StatusPeriods.Any(x => x.ProjectItemId == i.Id && x.EndedAt == null && x.Quality == DataQuality.Observed)
                             group new { github, observed } by p.OrganisationId into g
                             select new { g.Key, WithHistory = g.Count(x => x.github), Differing = g.Count(x => x.github && x.observed) }).ToDictionaryAsync(x => x.Key, ct);
        var board = await (from i in BoardItems(scope)
                           join p in db.Projects on i.ProjectId equals p.Id
                           where p.MissingSince == null
                           group i by p.OrganisationId into g
                           select new { g.Key, Items = g.Count(), Archived = g.Count(i => i.IsArchived), Unreadable = g.Count(i => i.WorkItemId == null) }).ToDictionaryAsync(x => x.Key, ct);
        var workflows = await (from w in db.Workflows where w.MissingSince == null join r in visible on w.RepositoryId equals r.Id group w by r.OrganisationId into g select new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var releases = await (from x in db.Releases where x.MissingSince == null join r in visible on x.RepositoryId equals r.Id group x by r.OrganisationId into g select new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return [.. organisations.Select(o =>
        {
            var ours = repositories.Where(x => x.OrganisationId == o.Id).ToLookup(x => x.MissingSince is null);
            var boards = projects.Where(x => x.OrganisationId == o.Id).ToLookup(x => x.MissingSince is null);
            var (r, p, w, b, h) = (ours[true].ToList(), boards[true].ToList(), work.GetValueOrDefault(o.Id), board.GetValueOrDefault(o.Id), history.GetValueOrDefault(o.Id));
            return new ReportRow(o.Login, o.IsConnected, scope.WithPrivate.Contains(o.Id), scope.Selected.Contains(o.Id), o.LastSuccessfulSync, o.LastFullSync, h?.WithHistory ?? 0, h?.Differing ?? 0, r.Count, r.Count(x => x.IsPrivate), r.Count(x => x.IsArchived), r.Count(x => x.IsFork), r.Count(x => x.IsEmpty),
                p.Count, p.Count(x => x.IsClosed), b?.Items ?? 0, b?.Archived ?? 0, b?.Unreadable ?? 0, w?.Issues ?? 0, w?.PullRequests ?? 0,
                workflows.GetValueOrDefault(o.Id), releases.GetValueOrDefault(o.Id), w?.Unreliable ?? 0, ours[false].Count() + boards[false].Count() + (w?.Missing ?? 0));
        })];
    }

    private IQueryable<Organisation> Organisations(AccessScope scope)
    {
        var ids = scope.Organisations.ToArray();
        return db.Organisations.AsNoTracking().Where(o => ids.Contains(o.Id)).OrderBy(o => o.Login);
    }

    private IQueryable<ProjectItem> BoardItems(AccessScope scope) => db.BoardItems(scope).AsNoTracking();

    private async Task<IEnumerable<ProjectRepository>> ConfirmedAsync(AccessScope scope, CancellationToken ct)
    {
        var projects = db.VisibleProjects(scope).Select(p => p.Id);
        var repositories = db.VisibleRepositories(scope).Select(r => r.Id);
        return (await db.ProjectRepositories.AsNoTracking().Where(x => projects.Contains(x.ProjectId) && repositories.Contains(x.RepositoryId)).ToListAsync(ct))
            .Where(x => ProjectRepository.StateOf(x.IsLinked, x.ItemCount, x.InferredReferences, x.Decision) == RelationshipState.Confirmed);
    }
}
