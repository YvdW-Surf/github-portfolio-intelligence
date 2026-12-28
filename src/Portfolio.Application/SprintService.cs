using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

/// <param name="AgeDays">For an item in development: days since it started. For a delivered item: days since its delivery.</param>
/// <param name="AgeIsMinimum">The item was already there when first seen.</param>
/// <param name="MovedDays">Days since the last status move.</param>
/// <param name="LastActivityAt">The last change of the issue on GitHub, such as a comment.</param>
/// <param name="Attention">Why the item needs attention today. Empty for most items.</param>
/// <param name="ColumnDays">Days in each column of the board, in the order of its statuses. Empty when never there or not known.</param>
/// <param name="Sprints">In how many of the listed sprints the item was in development.</param>
public sealed record SprintItemView(long WorkItemId, string Title, string? Url, string? Repository, string WorkType, string? Status, SprintStage Stage, DateTimeOffset? StartedAt, DateTimeOffset? DeliveredAt,
    DateTimeOffset? DoneAt, double? DevelopmentDays, double? ReleaseDays, double? AgeDays, bool AgeIsMinimum, int Sprints, bool SkippedDevelopment, bool SkippedDelivery, IReadOnlyList<string> Labels,
    double? MovedDays, bool MovedIsMinimum, DateTimeOffset? LastActivityAt, IReadOnlyList<AttentionReason> Attention, IReadOnlyList<double?> ColumnDays);

public sealed record BoardStatus(string Name, SprintStage Stage);

/// <param name="HasIterations">Otherwise the sprints are fixed periods of two weeks.</param>
/// <param name="Statuses">What each column counts as, in the order of the board.</param>
/// <param name="LeftOut">Issues that count nowhere, because they are excluded or have a status without a meaning.</param>
/// <param name="Columns">Time in each column, except the done ones.</param>
/// <param name="Items">Every item that a figure or chart refers to.</param>
public sealed record SprintReportView(long ProjectId, string Title, bool HasIterations, IReadOnlyList<BoardStatus> Statuses, int LeftOut, SprintReport Report, IReadOnlyList<ColumnTime> Columns, int StalledDays, IReadOnlyList<SprintItemView> Items);

/// <summary>The sprint report of one board, calculated on request from the same status history as the flow figures.</summary>
public class SprintService(IPortfolioDb db, FlowService flow)
{
    /// <summary>A year of sprints of two weeks.</summary>
    private const int MaxSprints = 26;

    public async Task<SprintReportView> ReportAsync(AccessScope scope, long projectId, CancellationToken ct)
    {
        // Loads only issues on boards the user may see, and refuses a board they may not see.
        var data = await flow.LoadAsync(scope, new FlowFilter(null, projectId, null, null), ct);
        var project = await db.Projects.AsNoTracking().Include(p => p.Statuses).SingleAsync(p => p.Id == projectId, ct);
        var (now, zone) = (data.Options.Now, data.Options.Zone);

        var columns = project.Statuses.Where(s => s.IsCurrent).OrderBy(s => s.Position).ToList();
        var mappings = new MappingSet(data.Mappings);
        Mapping? Resolve(string status) => mappings.Resolve(projectId, project.OrganisationId, status)?.Mapping;
        var delivered = new DeliveredStatuses([.. columns.Select(s => StatusKeys.Of(s.Name))]);
        var bulk = FlowMetrics.BulkChanges(data.Issues, data.Options.BulkSize);
        var items = data.Issues.Select(i => SprintMetrics.Evaluate(i, Resolve, delivered, data.Rules, data.Options.ExcludeClosedAsNotPlanned, bulk)).OfType<SprintItem>().ToList();

        // GitHub fills a new iteration field with three iterations. A board where no card was ever put in one does not work with them.
        var iterations = await db.ProjectIterations.AsNoTracking().Where(i => i.ProjectId == projectId && i.MissingSince == null && i.Days > 0).OrderBy(i => i.StartDate).ToListAsync(ct);
        var all = iterations.Select(i => i.Id).ToArray();
        if (!await db.PlannedItems.AnyAsync(p => all.Contains(p.IterationId), ct)) iterations.Clear();
        var periods = iterations.Count == 0 ? SprintMetrics.FixedPeriods(now, zone, MaxSprints)
            : [.. iterations.Select(i => SprintMetrics.Period(i.Id, i.Title, i.StartDate, i.Days, zone)).Where(p => p.From <= now).TakeLast(MaxSprints)];
        var starts = periods.Where(p => p.IterationId is not null).ToDictionary(p => p.IterationId!.Value, p => p.From);
        var ids = starts.Keys.ToArray();
        var cards = data.Issues.SelectMany(i => i.Cards.Select(c => (c.CardId, i.WorkItemId))).ToDictionary(x => x.CardId, x => x.WorkItemId);
        // Taken out before the sprint began: not planned in it after all.
        var stays = (await db.PlannedItems.AsNoTracking().Where(p => ids.Contains(p.IterationId)).ToListAsync(ct)).Where(p => cards.ContainsKey(p.ProjectItemId)).ToList();
        var planned = stays.Where(p => p.RemovedAt is null || p.RemovedAt > starts[p.IterationId]).ToLookup(p => p.IterationId, p => cards[p.ProjectItemId]);

        var fixedAt = iterations.ToDictionary(i => i.Id, i => i.ScopeFixedAt);
        var scopes = periods.Where(p => p.IterationId is not null).ToDictionary(p => p.IterationId!.Value, p => SprintMetrics.Scope(p,
            stays.Where(s => s.IterationId == p.IterationId).Select(s => new PlannedStay(cards[s.ProjectItemId], s.FirstSeen, s.RemovedAt)), fixedAt[p.IterationId!.Value], now, zone));
        IReadOnlyList<BoardStatus> statuses = [.. columns.Select(s => (s.Name, Mapping: Resolve(s.Name))).Where(x => x.Mapping is { Category: not StatusCategory.Excluded }).Select(x => new BoardStatus(x.Name, x.Mapping!.Category switch
        {
            StatusCategory.Done => SprintStage.Done, StatusCategory.ToDo => SprintStage.Backlog, _ => delivered.Contains(StatusKeys.Of(x.Name), x.Mapping) ? SprintStage.Delivered : SprintStage.Development,
        }))];
        var keys = statuses.Select(s => StatusKeys.Of(s.Name)).ToArray();

        var report = SprintMetrics.Report(items, periods, planned, now, zone, scopes);
        var used = report.Sprints.SelectMany(s => new[] { s.Started, s.InProgress, s.Delivered, s.Done, s.Returned, s.Planned, s.ScopeAtStart, s.ScopeAdded, s.ScopeRemoved }.SelectMany(x => x)).ToHashSet();
        var since = now.AddMonths(-12);
        var views = items.Where(i => used.Contains(i.Issue.WorkItemId) || i.InProgressAt(now) || i.Stage == SprintStage.Delivered || i.DeliveredAt >= since || i.DoneAt >= since).Select(i =>
        {
            var inProgress = i.InProgressAt(now);
            // Already delivered before it was first seen: it waits for at least that long.
            var unknown = inProgress ? i.StartIsMinimum : i.Stage == SprintStage.Delivered && i.DeliveredAt is null;
            // An archived card no longer waits for a release.
            var from = inProgress ? i.StartedAt : i.IsOnBoard ? i.WaitingSince : null;
            return new SprintItemView(i.Issue.WorkItemId, i.Issue.Title, i.Issue.Url, i.Issue.Repository, i.WorkType, i.Status, i.Stage, i.StartIsMinimum ? null : i.StartedAt, i.DeliveredAt, i.DoneAt,
                i.DevelopmentDays, i.ReleaseDays, from is null ? null : (now - from.Value).TotalDays, unknown,
                periods.Count(p => i.StartedAt < p.To && p.From <= now && (i.DeliveredAt is null || i.DeliveredAt >= p.From)), i.SkippedDevelopment, i.SkippedDelivery, i.Issue.Labels,
                (now - i.MovedAt)?.TotalDays, i.MoveIsMinimum, i.Issue.UpdatedAt, SprintMetrics.Attention(i, report.DevelopmentTarget.Days, data.Options.StalledDays, now),
                [.. keys.Select(k => i.DaysIn(k, now) is { } d ? Math.Round(d, 2) : (double?)null)]);
        }).ToList();
        return new(projectId, project.Title, iterations.Count > 0, statuses, data.Issues.Count - items.Count, report,
            SprintMetrics.Columns(items, [.. statuses.Where(s => s.Stage != SprintStage.Done).Select(s => (s.Name, s.Stage))], [.. report.Sprints.Select(s => s.Period)], now), data.Options.StalledDays, views);
    }
}
