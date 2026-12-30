using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

/// <param name="Days">Since it started, was delivered or was done, for the stage it is in now. Empty for the backlog, or when not known.</param>
/// <param name="DaysAreMinimum">GitHub gives no date for the move into this stage, so it may have been there for longer.</param>
/// <param name="UnknownStatuses">Statuses without a meaning that it is or was in.</param>
public sealed record QualityCard(long WorkItemId, long ProjectId, string Project, string Organisation, string Title, string? Url, string? Repository, string? Status, bool IsClosed,
    double? Days, bool DaysAreMinimum, IReadOnlyList<QualityProblem> Problems, IReadOnlyList<string> UnknownStatuses, IReadOnlyList<string> Labels);

/// <param name="Cards">Issues on the board that were checked.</param>
/// <param name="SprintsEndedOn">The last day of the newest iteration, when cards still move after it.</param>
public sealed record QualityBoard(long ProjectId, string Title, string Organisation, string Url, int Cards, DateOnly? SprintsEndedOn);

/// <param name="LongDays">The setting for "too long".</param>
/// <param name="Cards">Only cards with a problem.</param>
public sealed record QualityView(int LongDays, IReadOnlyList<QualityBoard> Boards, IReadOnlyList<QualityCard> Cards);

/// <summary>The cards on open boards that make figures less reliable. Changes nothing: people fix them on GitHub.</summary>
public class QualityService(IPortfolioDb db, FlowService flow)
{
    public async Task<QualityView> ReportAsync(AccessScope scope, CancellationToken ct)
    {
        var data = await flow.LoadAsync(scope, new FlowFilter(null, null, null, null), ct);
        var (now, zone) = (data.Options.Now, data.Options.Zone);
        var settings = await db.Settings.AsNoTracking().Where(s => s.Key == SettingCatalogue.LongDays).ToListAsync(ct);
        var longDays = int.Parse(SettingCatalogue.Resolve(SettingCatalogue.Find(SettingCatalogue.LongDays)!, settings, null));
        var projects = await db.VisibleProjects(scope).AsNoTracking().Include(p => p.Statuses).Where(p => p.MissingSince == null && !p.IsClosed).OrderBy(p => p.Title).ThenBy(p => p.Id).ToListAsync(ct);
        var organisations = await db.Organisations.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Login, ct);

        var ids = projects.Select(p => p.Id).ToArray();
        var iterations = await db.ProjectIterations.AsNoTracking().Where(i => ids.Contains(i.ProjectId) && i.MissingSince == null && i.Days > 0).ToListAsync(ct);
        var iterationIds = iterations.Select(i => i.Id).ToArray();
        var planned = await db.PlannedItems.AsNoTracking().Where(p => iterationIds.Contains(p.IterationId)).Select(p => new { p.IterationId, p.ProjectItemId, p.RemovedAt }).ToListAsync(ct);
        var used = planned.Select(p => p.IterationId).ToHashSet();
        var periods = iterations.ToLookup(i => i.ProjectId, i => SprintMetrics.Period(i.Id, i.Title, i.StartDate, i.Days, zone));
        var over = iterations.Where(i => SprintMetrics.Period(i.Id, i.Title, i.StartDate, i.Days, zone).To <= now).Select(i => i.Id).ToHashSet();
        var inEnded = planned.Where(p => p.RemovedAt is null && over.Contains(p.IterationId)).Select(p => p.ProjectItemId).ToHashSet();

        var boards = new List<QualityBoard>();
        var cards = new List<QualityCard>();
        foreach (var board in BoardFlow.All(data, projects))
        {
            var project = board.Project;
            var issues = board.Issues.Where(i => i.Cards[0].IsOpen).ToList();
            // GitHub makes iterations by itself. A board where no card was ever put in one does not work with them.
            SprintPeriod[] sprints = periods[project.Id].Any(p => used.Contains(p.IterationId!.Value)) ? [.. periods[project.Id]] : [];
            var hasNoSprint = sprints.Length > 0 && sprints.All(s => s.To <= now);
            boards.Add(new(project.Id, project.Title, organisations[project.OrganisationId], project.Url, issues.Count, BoardQuality.SprintsEnded(sprints, issues, now)));
            var items = board.Items.ToDictionary(i => i.Issue.WorkItemId);
            foreach (var issue in issues)
            {
                var item = items.GetValueOrDefault(issue.WorkItemId);
                // Without a sprint to move to, every card would be listed for what is one problem of the board.
                var problems = BoardQuality.Check(issue, item, board.Resolve, longDays, data.Options.ExcludeClosedAsNotPlanned, !hasNoSprint && inEnded.Contains(issue.Cards[0].CardId), now);
                if (problems.Count == 0) continue;
                var (since, isMinimum) = item?.Stage switch
                {
                    SprintStage.Development => (item.StartedAt, item.StartIsMinimum),
                    SprintStage.Delivered => (item.WaitingSince, item.DeliveredAt is null),
                    SprintStage.Done => (item.DoneAt ?? item.DoneBy, item.DoneAt is null && item.DoneBy is not null),
                    _ => ((DateTimeOffset?)null, false),
                };
                cards.Add(new(issue.WorkItemId, project.Id, project.Title, organisations[project.OrganisationId], issue.Title, issue.Url, issue.Repository,
                    issue.Cards[0].Periods.OrderBy(p => p.StartedAt ?? DateTimeOffset.MinValue).ThenBy(p => p.EndedAt ?? DateTimeOffset.MaxValue).LastOrDefault()?.Status, issue.State == WorkItemState.Closed,
                    since is { } s ? (now - s).TotalDays : null,
                    // Noticed at a synchronisation, without a date from GitHub: it may have been there for longer.
                    isMinimum || issue.Cards[0].Periods.Any(p => p.StartedAt == since && p.Quality == DataQuality.Observed), problems, BoardQuality.UnknownStatuses(issue, board.Resolve), issue.Labels));
            }
        }
        return new(longDays, boards, [.. cards.OrderBy(c => c.Project).ThenByDescending(c => c.Days ?? 0)]);
    }
}
