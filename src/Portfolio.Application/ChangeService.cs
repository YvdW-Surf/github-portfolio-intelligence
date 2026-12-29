using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

/// <param name="StatusBefore">Its column when the week began. Empty when it was not on the board, or had no status.</param>
/// <param name="StatusAfter">Its column when the week ended, or now while it runs.</param>
public sealed record ChangedCard(long WorkItemId, string Title, string? Url, string? Repository, string WorkType, IReadOnlyList<string> Labels, string? StatusBefore, string? StatusAfter, IReadOnlyList<CardChange> Changes);

/// <param name="TargetDays">The suggested SLE for development. Empty when there are too few deliveries.</param>
public sealed record ChangedBoard(long ProjectId, string Title, string Organisation, int? TargetDays, IReadOnlyList<ChangedCard> Cards);

/// <param name="Cards">Without the ones in a bulk change.</param>
/// <param name="Before">The same for the week before.</param>
public sealed record ChangeCount(ChangeKind Kind, int Cards, int InBulk, int Before);

/// <param name="Monday">The first day of the week.</param>
/// <param name="IsRunning">The figures are until now.</param>
/// <param name="Boards">Boards on which something changed.</param>
/// <param name="Quiet">Titles of the other open boards.</param>
/// <param name="Undated">Cards found in another stage in this week, while GitHub does not say when they moved. They may have moved long before, so they do not count.</param>
public sealed record ChangesView(DateOnly Monday, DateOnly Sunday, bool IsRunning, IReadOnlyList<ChangeCount> Totals, IReadOnlyList<ChangedBoard> Boards, IReadOnlyList<string> Quiet, int Undated);

/// <summary>What happened on the boards in one week, from the same status history as the sprint report.</summary>
public class ChangeService(IPortfolioDb db, FlowService flow)
{
    /// <param name="day">Any day of the week. Default: the last full week.</param>
    public async Task<ChangesView> WeekAsync(AccessScope scope, DateOnly? day, long? organisation, long? project, CancellationToken ct)
    {
        // Loads only issues on boards the user may see, and refuses a board they may not see.
        var data = await flow.LoadAsync(scope, new FlowFilter(organisation, project, null, null), ct);
        var (now, zone) = (data.Options.Now, data.Options.Zone);
        var thisWeek = FlowMetrics.WeekOf(now, zone);
        if (day is { } d && (d >= thisWeek.AddDays(7) || d < new DateOnly(2000, 1, 1))) throw new RuleException("Choose a week from 2000 until this week.");
        var monday = day is { } chosen ? chosen.AddDays(-(((int)chosen.DayOfWeek + 6) % 7)) : thisWeek.AddDays(-7);

        var projects = await db.VisibleProjects(scope).AsNoTracking().Include(p => p.Statuses)
            .Where(p => p.MissingSince == null && !p.IsClosed && (organisation == null || p.OrganisationId == organisation) && (project == null || p.Id == project)).OrderBy(p => p.Title).ThenBy(p => p.Id).ToListAsync(ct);
        var organisations = await db.Organisations.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Login, ct);
        var boards = BoardFlow.All(data, projects).Select(b => (Board: b, Target: SprintMetrics.DevelopmentTarget(b.Items, now).Days)).ToList();

        // Changes without a date from GitHub, in this week and the one before.
        var (earliest, latest, ids) = (FlowMetrics.StartOf(monday.AddDays(-7), zone).ToUniversalTime(), FlowMetrics.StartOf(monday.AddDays(7), zone).ToUniversalTime(), projects.Select(p => p.Id).ToArray());
        var observed = (await (from e in db.EventRecords.AsNoTracking()
                               join i in db.BoardItems(scope) on e.ProjectItemId equals (long?)i.Id
                               where e.Source == EventSource.Observed && ids.Contains(e.ProjectId) && e.ObservedAt >= earliest && e.ObservedAt < latest
                               select new { CardId = i.Id, e.ObservedAt, e.ObservedAfter, i.UpdatedAt }).ToListAsync(ct)).ToLookup(e => e.CardId);
        IReadOnlySet<DateTimeOffset> Undated(FlowIssue issue, DateTimeOffset from) =>
            observed[issue.Cards[0].CardId].Where(e => !WeeklyChanges.IsSince(from, e.ObservedAfter, e.UpdatedAt)).Select(e => e.ObservedAt).ToHashSet();

        List<ChangedBoard> Week(DateOnly first)
        {
            var (from, to) = (FlowMetrics.StartOf(first, zone), FlowMetrics.StartOf(first.AddDays(7), zone));
            return [.. boards.Select(b => new ChangedBoard(b.Board.Project.Id, b.Board.Project.Title, organisations[b.Board.Project.OrganisationId], b.Target, Cards(b.Board, b.Target, from, to, data, i => Undated(i, from)))).Where(b => b.Cards.Count > 0)];
        }
        static int Count(IEnumerable<ChangedBoard> all, ChangeKind kind, bool inBulk) => all.SelectMany(b => b.Cards).Count(c => c.Changes.Any(x => x.Kind == kind && x.InBulk == inBulk));

        var (week, before) = (Week(monday), Week(monday.AddDays(-7)));
        var start = FlowMetrics.StartOf(monday, zone);
        var changed = week.Select(b => b.ProjectId).ToHashSet();
        return new(monday, monday.AddDays(6), monday == thisWeek, [.. Enum.GetValues<ChangeKind>().Select(k => new ChangeCount(k, Count(week, k, false), Count(week, k, true), Count(before, k, false)))],
            week, [.. projects.Where(p => !changed.Contains(p.Id)).Select(p => p.Title)], boards.Sum(b => b.Board.Items.Count(i => HasUndated(i, Undated(i.Issue, start), start))));
    }

    private static bool HasUndated(SprintItem item, IReadOnlySet<DateTimeOffset> undated, DateTimeOffset from) =>
        undated.Count > 0 && Enumerable.Range(1, item.Stages.Count - 1).Any(i => item.Stages[i].Start >= from && undated.Contains(item.Stages[i].Start) && item.Stages[i].Stage != item.Stages[i - 1].Stage);

    private static List<ChangedCard> Cards(BoardFlow board, int? target, DateTimeOffset from, DateTimeOffset to, FlowService.Loaded data, Func<FlowIssue, IReadOnlySet<DateTimeOffset>> undated)
    {
        var now = data.Options.Now;
        var items = board.Items.ToDictionary(i => i.Issue.WorkItemId);
        // A new card counts also without a status, or with one that has no meaning yet. Left out as everywhere: closed as not planned.
        var added = board.Issues.Where(i => i.Cards[0].AddedAt is { } at && at >= from && at < to && !(data.Options.ExcludeClosedAsNotPlanned && FlowMetrics.IsClosedAsExcluded(i))).ToDictionary(i => i.WorkItemId, i => i.Cards[0].AddedAt!.Value);
        var together = FlowMetrics.Bulk(added.Values, data.Options.BulkSize).ToHashSet();
        var end = to < now ? to : now;
        return [.. board.Issues.Select(issue =>
        {
            var item = items.GetValueOrDefault(issue.WorkItemId);
            List<CardChange> changes = [.. added.TryGetValue(issue.WorkItemId, out var at) ? [new CardChange(ChangeKind.Added, at, together.Contains(at))] : Array.Empty<CardChange>(),
                .. item is null ? [] : WeeklyChanges.Of(item, from, to, target, now, data.Bulk, undated(issue))];
            string? StatusAt(DateTimeOffset moment) => issue.Cards[0].Periods.LastOrDefault(p => (p.StartedAt is null || p.StartedAt < moment) && (p.EndedAt is null || p.EndedAt >= moment))?.Status;
            return new ChangedCard(issue.WorkItemId, issue.Title, issue.Url, issue.Repository, item?.WorkType ?? data.Rules.WorkType(issue), issue.Labels, StatusAt(from), StatusAt(end), changes);
        }).Where(c => c.Changes.Count > 0).OrderByDescending(c => c.Changes.Max(x => x.At))];
    }
}
