using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Portfolio.Domain;

namespace Portfolio.Application;

/// <summary>Live counters of a run. Written to the database with every heartbeat.</summary>
public sealed class SyncProgress
{
    public int Organisations, Repositories, Projects, WorkItems, ProjectItems;
}

/// <summary>
/// Reads the connected organisations and stores what it finds. Rules:
/// repeating a run changes nothing; a failed listing never marks anything as missing; manual decisions are never touched.
/// A full run reads everything. Other runs read only what changed since the checkpoints of the last successful read,
/// and never mark issues or pull requests as missing, because they do not see all of them.
/// </summary>
public partial class Discovery(IPortfolioDbFactory databases, IGitHubReader gitHub, TimeProvider clock, ILogger<Discovery> logger)
{
    private const int ParallelListings = 8;
    /// <summary>The reporting time zone, which decides when the first day of a sprint ends.</summary>
    private TimeZoneInfo zone = TimeZoneInfo.Utc;

    /// <returns>True when everything could be read.</returns>
    public async Task<bool> RunAsync(long runId, SyncProgress progress, CancellationToken ct)
    {
        List<Organisation> organisations;
        Run run;
        await using (var db = databases.Create())
        {
            var settings = await db.Settings.AsNoTracking().Where(s => s.OrganisationId == null).ToListAsync(ct);
            zone = TimeZoneInfo.TryFindSystemTimeZoneById(SettingCatalogue.Resolve(SettingCatalogue.Find(SettingCatalogue.TimeZone)!, settings, null), out var found) ? found : TimeZoneInfo.Utc;
            organisations = await db.Organisations.AsNoTracking().Where(o => o.IsConnected).OrderBy(o => o.Login).ToListAsync(ct);
            run = new Run(runId, progress, clock.GetUtcNow(), await db.SyncRuns.Where(r => r.Id == runId).Select(r => r.IsFull).SingleAsync(ct));
        }
        if (organisations.Count == 0) await ReportAsync(run, null, false, "Organisations", "No organisation is connected yet.", ct);

        // All repositories first: a board can contain work from a repository in another organisation.
        var repositories = new Dictionary<long, IReadOnlyList<RepositoryData>>();
        foreach (var o in organisations) repositories[o.Id] = await RepositoriesAsync(run, o, ct);
        foreach (var o in organisations)
        {
            await ParallelAsync(repositories[o.Id], r => RepositoryDetailsAsync(run, o, r, ct), ct);
            await ProjectsAsync(run, o, ct);
            Interlocked.Increment(ref progress.Organisations);
        }
        // After all boards: an issue's history covers every board it is on, in any organisation.
        await HistoryAsync(run, organisations, ct);
        await LinksAsync(run, organisations, ct);
        await using (var db = databases.Create())
        {
            // Under the same lock as decisions, so that a decision cannot insert the same row at the same moment.
            await db.ExclusiveAsync(RelationshipService.Lock, async () => { await db.RecalculateRelationshipsAsync(ct); return 0; }, ct);
            foreach (var o in await db.Organisations.Where(o => o.IsConnected).ToListAsync(ct))
                if (organisations.Any(x => x.Id == o.Id))
                {
                    if (!run.Troubled.Contains(o.Id)) o.LastSuccessfulSync = run.StartedAt;
                    // Also after a failed part: that part keeps its checkpoint and is read again from there. Otherwise one
                    // part that always fails, such as a repository the token may not read, would make every run a full one.
                    if (run.IsFull) o.LastFullSync = run.StartedAt;
                }
            await db.SaveChangesAsync(ct);
        }
        await SnapshotsAsync(run, organisations, ct);
        return run.Troubled.Count == 0;
    }

    private async Task<IReadOnlyList<RepositoryData>> RepositoriesAsync(Run run, Organisation organisation, CancellationToken ct)
    {
        if (await ReadAsync(run, organisation.Id, false, organisation.Login, () => gitHub.RepositoriesAsync(organisation.Login, ct), ct) is not { } listing) return [];
        await using var db = databases.Create();
        var known = await db.Repositories.Where(r => r.OrganisationId == organisation.Id).ToDictionaryAsync(r => r.GitHubId, ct);
        // A repository that moved here from another organisation keeps its row.
        var ids = listing.Items.Select(i => i.GitHubId).ToArray();
        foreach (var moved in await db.Repositories.Where(r => ids.Contains(r.GitHubId) && r.OrganisationId != organisation.Id).ToListAsync(ct)) known[moved.GitHubId] = moved;
        foreach (var r in known.Values) run.Checkpoints[r.GitHubId] = (r.IssuesReadAt, r.PullRequestsReadAt);
        var suggestions = new List<(long Id, RepositoryRole Role)>();
        foreach (var d in listing.Items)
        {
            var suggested = Repository.SuggestRole(d.IsFork, d.IsEmpty, d.PrimaryLanguage, d.TotalIssues);
            if (!known.TryGetValue(d.GitHubId, out var r)) db.Repositories.Add(r = new Repository { GitHubId = d.GitHubId, Role = suggested });
            // An Editor may set the role while this run is busy, so the suggestion is written separately, only where no role was set by hand.
            else if (r.RoleSetBy is null && r.Role != suggested) suggestions.Add((r.Id, suggested));
            (r.OrganisationId, r.Name, r.FullName, r.Description, r.Url, r.IsPrivate) = (organisation.Id, d.Name, d.FullName, d.Description, d.Url, d.IsPrivate);
            (r.PrimaryLanguage, r.DefaultBranch, r.IsFork, r.IsEmpty, r.IsArchived) = (d.PrimaryLanguage, d.DefaultBranch, d.IsFork, d.IsEmpty, d.IsArchived);
            (r.CreatedAt, r.LastCommitAt, r.LastHumanCommitAt) = (d.CreatedAt, d.LastCommitAt, d.LastHumanCommitAt);
            (r.OpenIssues, r.OpenPullRequests, r.TagCount, r.LatestTag) = (d.OpenIssues, d.OpenPullRequests, d.Tags, d.LatestTag);
            if (!r.Topics.SequenceEqual(d.Topics)) r.Topics = [.. d.Topics];
            r.MissingSince = null;
        }
        if (listing.IsComplete) foreach (var gone in known.Values.Where(r => !ids.Contains(r.GitHubId))) gone.MissingSince ??= run.StartedAt;
        await db.SaveChangesAsync(ct);
        foreach (var (id, role) in suggestions)
            await db.Repositories.Where(r => r.Id == id && r.RoleSetBy == null).ExecuteUpdateAsync(s => s.SetProperty(r => r.Role, role), ct);
        Interlocked.Add(ref run.Progress.Repositories, listing.Items.Count);
        return listing.Items;
    }

    private async Task<Func<Task>> RepositoryDetailsAsync(Run run, Organisation organisation, RepositoryData data, CancellationToken ct)
    {
        var name = data.FullName;
        Task<Listing<T>?> Read<T>(string what, bool any, Func<Task<Listing<T>>> read) =>
            any ? ReadAsync(run, organisation.Id, data.IsPrivate, $"{name}: {what}", read, ct) : Task.FromResult<Listing<T>?>(new([], []));
        var (issuesSince, pullRequestsSince) = run.IsFull ? default : run.Checkpoints.GetValueOrDefault(data.GitHubId);
        var issues = Read("issues", data.TotalIssues > 0, () => gitHub.IssuesAsync(name, issuesSince, ct));
        var pullRequests = Read("pull requests", data.TotalPullRequests > 0, () => gitHub.PullRequestsAsync(name, pullRequestsSince, ct));
        var releases = Read("releases", data.Releases > 0, () => gitHub.ReleasesAsync(name, ct));
        var workflows = await Read("workflows", true, () => gitHub.WorkflowsAsync(name, ct));
        var runs = new Dictionary<long, IReadOnlyList<WorkflowRunData>>();
        var unread = new HashSet<long>();
        // Runs of archived repositories are left out on purpose: they cannot change any more.
        if (workflows is not null && !data.IsArchived && data.DefaultBranch is { } branch)
            foreach (var (id, list) in await Task.WhenAll(workflows.Items.Where(w => w.IsActive).Select(async w => (w.GitHubId, await ReadAsync(run, organisation.Id, data.IsPrivate, $"{name}: runs of {w.Name}",
                async () => new Listing<WorkflowRunData>(await gitHub.RunsAsync(name, w.GitHubId, branch, ct), []), ct)))))
                if (list is not null) runs[id] = list.Items; else unread.Add(id);
        await Task.WhenAll(issues, pullRequests, releases);

        return async () =>
        {
            await using var db = databases.Create();
            var repository = await db.Repositories.SingleAsync(r => r.GitHubId == data.GitHubId, ct);
            var repositoryId = repository.Id;
            foreach (var (listing, kind, since) in new[] { (await issues, WorkItemKind.Issue, issuesSince), (await pullRequests, WorkItemKind.PullRequest, pullRequestsSince) })
            {
                if (listing is null) continue;
                await StoreWorkItemsAsync(db, listing.Items, ct);
                await db.SaveChangesAsync(ct);
                Interlocked.Add(ref run.Progress.WorkItems, listing.Items.Count);
                if (!listing.IsComplete) continue;
                // The checkpoint only moves after a complete read, so a failed or interrupted read is repeated next time.
                if (kind == WorkItemKind.Issue) repository.IssuesReadAt = run.StartedAt; else repository.PullRequestsReadAt = run.StartedAt;
                if (since is not null) continue;
                var ids = listing.Items.Select(i => i.GitHubId).ToArray();
                await db.WorkItems.Where(w => w.RepositoryId == repositoryId && w.Kind == kind && w.MissingSince == null && !ids.Contains(w.GitHubId))
                    .ExecuteUpdateAsync(s => s.SetProperty(w => w.MissingSince, run.StartedAt), ct);
            }
            if (await releases is { } r) await StoreReleasesAsync(db, run, repositoryId, r, ct);
            if (workflows is not null)
            {
                await StoreWorkflowsAsync(db, run, repositoryId, workflows, runs, unread, ct);
                repository.WorkflowsReadAt = run.StartedAt;
            }
            await db.SaveChangesAsync(ct);
        };
    }

    private async Task StoreReleasesAsync(IPortfolioDb db, Run run, long repositoryId, Listing<ReleaseData> listing, CancellationToken ct)
    {
        var known = await db.Releases.Where(x => x.RepositoryId == repositoryId).ToDictionaryAsync(x => x.GitHubId, ct);
        foreach (var d in listing.Items)
        {
            if (!known.Remove(d.GitHubId, out var r)) db.Releases.Add(r = new Release { GitHubId = d.GitHubId, RepositoryId = repositoryId });
            (r.Name, r.Tag, r.Url, r.IsPrerelease, r.IsDraft, r.PublishedAt, r.MissingSince) = (d.Name, d.Tag, d.Url, d.IsPrerelease, d.IsDraft, d.PublishedAt, null);
        }
        if (listing.IsComplete) foreach (var gone in known.Values) gone.MissingSince ??= run.StartedAt;
    }

    private async Task StoreWorkflowsAsync(IPortfolioDb db, Run run, long repositoryId, Listing<WorkflowData> listing, Dictionary<long, IReadOnlyList<WorkflowRunData>> runs, HashSet<long> unread, CancellationToken ct)
    {
        var known = await db.Workflows.Where(x => x.RepositoryId == repositoryId).ToDictionaryAsync(x => x.GitHubId, ct);
        var stored = new List<(Workflow Workflow, WorkflowData Data)>();
        foreach (var d in listing.Items)
        {
            if (!known.Remove(d.GitHubId, out var w)) db.Workflows.Add(w = new Workflow { GitHubId = d.GitHubId, RepositoryId = repositoryId, State = CiState.Unknown });
            (w.Name, w.Path, w.Url, w.IsActive, w.MissingSince) = (d.Name, d.Path, d.Url, d.IsActive, null);
            w.IsGitHubManaged = d.Path.StartsWith("dynamic/", StringComparison.Ordinal);
            // Runs that could not be read leave the last known state alone, like every other failed read.
            if (runs.TryGetValue(d.GitHubId, out var latest)) w.State = Ci.OfWorkflow([.. latest.Select(r => (r.Status, r.Conclusion))]);
            else if (!unread.Contains(d.GitHubId)) w.State = CiState.Unknown;
            stored.Add((w, d));
        }
        if (listing.IsComplete) foreach (var gone in known.Values) gone.MissingSince ??= run.StartedAt;
        await db.SaveChangesAsync(ct);

        var ids = runs.Values.SelectMany(x => x).Select(x => x.GitHubId).ToArray();
        var knownRuns = await db.WorkflowRuns.Where(x => ids.Contains(x.GitHubId)).ToDictionaryAsync(x => x.GitHubId, ct);
        foreach (var (w, d) in stored)
            foreach (var x in runs.GetValueOrDefault(d.GitHubId, []))
            {
                if (!knownRuns.TryGetValue(x.GitHubId, out var r)) db.WorkflowRuns.Add(knownRuns[x.GitHubId] = r = new WorkflowRun { GitHubId = x.GitHubId });
                (r.WorkflowId, r.Status, r.Conclusion, r.Branch, r.Event, r.Url, r.StartedAt, r.DurationSeconds) = (w.Id, x.Status, x.Conclusion, x.Branch, x.Event, x.Url, x.StartedAt, x.DurationSeconds);
            }
    }

    private async Task ProjectsAsync(Run run, Organisation organisation, CancellationToken ct)
    {
        if (await ReadAsync(run, organisation.Id, false, $"{organisation.Login}: projects", () => gitHub.ProjectsAsync(organisation.Login, ct), ct) is not { } listing) return;
        await using (var db = databases.Create())
        {
            var known = await db.Projects.Include(p => p.Statuses).Include(p => p.Iterations).Where(p => p.OrganisationId == organisation.Id).ToDictionaryAsync(p => p.GitHubId, ct);
            foreach (var p in known.Values) run.ProjectCheckpoints[p.GitHubId] = p.ItemsReadFor;
            foreach (var d in listing.Items)
            {
                if (!known.Remove(d.GitHubId, out var p)) db.Projects.Add(p = new Project { GitHubId = d.GitHubId, OrganisationId = organisation.Id });
                (p.Number, p.Title, p.Description, p.Url, p.IsPrivate, p.IsClosed, p.UpdatedAt, p.MissingSince) = (d.Number, d.Title, d.Description, d.Url, d.IsPrivate, d.IsClosed, d.UpdatedAt, null);
                foreach (var s in p.Statuses) s.IsCurrent = false;
                foreach (var (name, position) in d.Statuses.Select((n, i) => (n, i)))
                {
                    var status = p.Statuses.SingleOrDefault(s => s.Name == name);
                    if (status is null) p.Statuses.Add(status = new ProjectStatus { Name = name, FirstSeen = run.StartedAt });
                    (status.Position, status.IsCurrent, status.LastSeen) = (position, true, run.StartedAt);
                }
                foreach (var i in p.Iterations) i.MissingSince ??= run.StartedAt;
                foreach (var i in d.Iterations?.Iterations ?? [])
                {
                    var iteration = p.Iterations.SingleOrDefault(x => x.GitHubId == i.GitHubId);
                    if (iteration is null) p.Iterations.Add(iteration = new ProjectIteration { GitHubId = i.GitHubId });
                    (iteration.Title, iteration.StartDate, iteration.Days, iteration.MissingSince) = (i.Title, i.StartDate, i.Days, null);
                }
            }
            if (listing.IsComplete) foreach (var gone in known.Values) gone.MissingSince ??= run.StartedAt;
            await db.SaveChangesAsync(ct);
        }
        await ParallelAsync(listing.Items, p => ProjectDetailsAsync(run, organisation, p, ct), ct);
    }

    private async Task<Func<Task>> ProjectDetailsAsync(Run run, Organisation organisation, ProjectData data, CancellationToken ct)
    {
        var subject = $"{organisation.Login} project {data.Number}";
        // Moving, adding or removing a card changes the project's update time: in Phase 1 this covered all 2,283 cards checked.
        // So an unchanged board needs no reading. The weekly full run reads it anyway.
        var unchanged = !run.IsFull && run.ProjectCheckpoints.GetValueOrDefault(data.GitHubId) == data.UpdatedAt;
        var listing = unchanged ? null : await ReadAsync(run, organisation.Id, data.IsPrivate, $"{subject}: items", () => gitHub.ProjectItemsAsync(organisation.Login, data.GitHubId, data.Iterations?.Name, ct), ct);
        return async () =>
        {
            await using var db = databases.Create();
            var projectId = await db.Projects.Where(p => p.GitHubId == data.GitHubId).Select(p => p.Id).SingleAsync(ct);
            await db.ExclusiveAsync(RelationshipService.Lock, async () =>
            {
                await StoreLinksAsync(run, db, organisation, subject, projectId, data, ct);
                return await db.SaveChangesAsync(ct);
            }, ct);
            if (listing is not null)
            {
                var workItems = await StoreWorkItemsAsync(db, [.. listing.Items.Select(i => i.Content).OfType<WorkItemData>()], ct);
                await db.SaveChangesAsync(ct);
                var known = await db.ProjectItems.Where(i => i.ProjectId == projectId).ToDictionaryAsync(i => i.GitHubId, ct);
                foreach (var d in listing.Items)
                {
                    if (!known.Remove(d.GitHubId, out var i)) db.ProjectItems.Add(i = new ProjectItem { GitHubId = d.GitHubId, ProjectId = projectId });
                    (i.WorkItemId, i.CurrentStatus, i.IsArchived, i.AddedAt, i.UpdatedAt, i.MissingSince) = (d.Content is null ? null : workItems[d.Content.GitHubId].Id, d.Status, d.IsArchived, d.AddedAt, d.UpdatedAt, null);
                }
                if (listing.IsComplete) foreach (var gone in known.Values) gone.MissingSince ??= run.StartedAt;
                await db.SaveChangesAsync(ct);
                await StorePlanningAsync(run, db, projectId, listing, ct);
                // Saved together with the planning: a run that stops before that must read the board again.
                if (listing.IsComplete) (await db.Projects.SingleAsync(p => p.Id == projectId, ct)).ItemsReadFor = data.UpdatedAt;
                Interlocked.Add(ref run.Progress.ProjectItems, listing.Items.Count);
                if (listing.Items.Count(i => i.Content is null) is > 0 and var hidden)
                    await ReportAsync(run, organisation.Id, data.IsPrivate, subject, $"{hidden} board items have content this token may not read.", ct, troubles: false);
            }
            if (unchanged || listing is { IsComplete: true })
                foreach (var i in await db.ProjectIterations.Where(i => i.ProjectId == projectId && i.MissingSince == null).ToListAsync(ct))
                {
                    var firstDayEnds = FlowMetrics.StartOf(i.StartDate.AddDays(1), zone);
                    // Also decided again when the dates of the sprint were moved.
                    if (!(i.ScopeFixedAt >= firstDayEnds)) i.ScopeFixedAt = run.StartedAt >= firstDayEnds ? run.StartedAt : null;
                }
            await db.SaveChangesAsync(ct);
            Interlocked.Increment(ref run.Progress.Projects);
        };
    }

    private static async Task StorePlanningAsync(Run run, IPortfolioDb db, long projectId, Listing<ProjectItemData> listing, CancellationToken ct)
    {
        var iterations = await db.ProjectIterations.Where(i => i.ProjectId == projectId).ToDictionaryAsync(i => i.GitHubId, i => i.Id, ct);
        if (iterations.Count == 0) return;
        var cards = await db.ProjectItems.Where(i => i.ProjectId == projectId).ToDictionaryAsync(i => i.GitHubId, i => i.Id, ct);
        var ids = iterations.Values.ToArray();
        var known = await db.PlannedItems.Where(p => ids.Contains(p.IterationId) && p.RemovedAt == null).ToDictionaryAsync(p => (p.ProjectItemId, p.IterationId), ct);
        var read = new HashSet<long>();
        foreach (var d in listing.Items)
        {
            var card = cards[d.GitHubId];
            read.Add(card);
            var iteration = d.IterationId is { } id && iterations.TryGetValue(id, out var found) ? found : 0;
            foreach (var other in known.Values.Where(p => p.ProjectItemId == card && p.IterationId != iteration)) other.RemovedAt = run.StartedAt;
            if (iteration != 0 && !known.ContainsKey((card, iteration)))
                db.PlannedItems.Add(new PlannedItem { IterationId = iteration, ProjectItemId = card, FirstSeen = run.StartedAt });
        }
        // A card that left the board is no longer planned either.
        if (listing.IsComplete) foreach (var gone in known.Values.Where(p => !read.Contains(p.ProjectItemId))) gone.RemovedAt = run.StartedAt;
    }

    private async Task StoreLinksAsync(Run run, IPortfolioDb db, Organisation organisation, string subject, long projectId, ProjectData data, CancellationToken ct)
    {
        var linked = data.LinkedRepositories.ToArray();
        var ids = await db.Repositories.Where(r => linked.Contains(r.GitHubId)).Select(r => r.Id).ToListAsync(ct);
        if (ids.Count < linked.Length) await ReportAsync(run, organisation.Id, data.IsPrivate, subject, $"{linked.Length - ids.Count} linked repositories are outside the connected organisations or not readable.", ct, troubles: false);
        // GitHub returns at most 100 linked repositories. Without the full list, a missing link proves nothing.
        var complete = linked.Length >= data.LinkedTotal;
        if (!complete) await ReportAsync(run, organisation.Id, data.IsPrivate, subject, $"Only {linked.Length} of {data.LinkedTotal} linked repositories could be read; links are kept, not removed.", ct, troubles: false);
        var known = await db.ProjectRepositories.Where(x => x.ProjectId == projectId).ToListAsync(ct);
        foreach (var x in known) x.IsLinked = ids.Contains(x.RepositoryId) || (!complete && x.IsLinked);
        foreach (var id in ids.Except(known.Select(x => x.RepositoryId))) db.ProjectRepositories.Add(new ProjectRepository { ProjectId = projectId, RepositoryId = id, IsLinked = true });
    }

    private static async Task<Dictionary<string, WorkItem>> StoreWorkItemsAsync(IPortfolioDb db, IReadOnlyList<WorkItemData> items, CancellationToken ct)
    {
        var ids = items.Select(i => i.GitHubId).ToArray();
        var repositoryIds = items.Select(i => i.Repository?.GitHubId).OfType<string>().Distinct().ToArray();
        var known = await db.WorkItems.Where(w => ids.Contains(w.GitHubId)).ToDictionaryAsync(w => w.GitHubId, ct);
        var repositories = await db.Repositories.Where(r => repositoryIds.Contains(r.GitHubId)).ToDictionaryAsync(r => r.GitHubId, r => r.Id, ct);
        foreach (var d in items)
        {
            if (!known.TryGetValue(d.GitHubId, out var w)) db.WorkItems.Add(known[d.GitHubId] = w = new WorkItem { GitHubId = d.GitHubId, Kind = d.Kind });
            w.RepositoryId = d.Repository is not null && repositories.TryGetValue(d.Repository.GitHubId, out var id) ? id : null;
            (w.RepositoryName, w.IsPrivate, w.Number, w.Title, w.Url) = (d.Repository?.FullName, d.Repository?.IsPrivate ?? false, d.Number, d.Title, d.Url);
            (w.State, w.CloseReason, w.IssueType, w.CreatedAt, w.ClosedAt, w.UpdatedAt, w.MissingSince) = (d.State, d.CloseReason, d.IssueType, d.CreatedAt, d.ClosedAt, d.UpdatedAt, null);
            if (!w.Labels.SequenceEqual(d.Labels)) w.Labels = [.. d.Labels];
            if (d.ReferencedFrom is not null && !w.ReferencedFrom.SequenceEqual(d.ReferencedFrom)) w.ReferencedFrom = [.. d.ReferencedFrom];
            w.CreatedAtUnreliable = d.Labels.Contains("imported", StringComparer.OrdinalIgnoreCase);
        }
        return known;
    }

    private sealed record Run(long Id, SyncProgress Progress, DateTimeOffset StartedAt, bool IsFull)
    {
        public HashSet<long> Troubled { get; } = [];
        /// <summary>Issue and pull request checkpoints per repository, as they were when the run began.</summary>
        public Dictionary<string, (DateTimeOffset? Issues, DateTimeOffset? PullRequests)> Checkpoints { get; } = [];
        /// <summary>Per project: its update time when its cards were last read completely.</summary>
        public Dictionary<string, DateTimeOffset?> ProjectCheckpoints { get; } = [];
    }

    /// <summary>Reads several things at once, but stores them one by one so that they cannot create the same row twice.</summary>
    private static async Task ParallelAsync<T>(IEnumerable<T> items, Func<T, Task<Func<Task>>> read, CancellationToken ct)
    {
        using var storing = new SemaphoreSlim(1);
        await Parallel.ForEachAsync(items, new ParallelOptions { MaxDegreeOfParallelism = ParallelListings, CancellationToken = ct }, async (item, token) =>
        {
            var store = await read(item);
            await storing.WaitAsync(token);
            try { await store(); } finally { storing.Release(); }
        });
    }

    /// <returns>Null when nothing could be read. Problems are reported either way.</returns>
    private async Task<Listing<T>?> ReadAsync<T>(Run run, long organisationId, bool isPrivate, string subject, Func<Task<Listing<T>>> read, CancellationToken ct)
    {
        try
        {
            var listing = await read();
            foreach (var problem in listing.Problems) await ReportAsync(run, organisationId, isPrivate, subject, problem, ct);
            return listing;
        }
        catch (Exception e) when (e is GitHubException or JsonException or InvalidOperationException or KeyNotFoundException)
        {
            await ReportAsync(run, organisationId, isPrivate, subject, e is GitHubException ? e.Message : "GitHub answered in an unexpected form.", ct);
            return null;
        }
    }

    /// <param name="troubles">The organisation does not count as completely read.</param>
    private async Task ReportAsync(Run run, long? organisationId, bool isPrivate, string subject, string message, CancellationToken ct, bool troubles = true)
    {
        if (troubles) lock (run.Troubled) run.Troubled.Add(organisationId ?? 0);
        logger.LogWarning("Run {Run}: {Message}", run.Id, message);
        await using var db = databases.Create();
        db.SyncMessages.Add(new SyncMessage { SyncRunId = run.Id, OrganisationId = organisationId, IsPrivate = isPrivate, Subject = subject, Message = message });
        await db.SaveChangesAsync(ct);
    }
}
