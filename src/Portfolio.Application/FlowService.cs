using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

/// <param name="From">First day, in the reporting time zone. Default: the Monday twelve weeks before this week.</param>
/// <param name="To">Last day, included. Default: today.</param>
public sealed record FlowFilter(long? Organisation, long? Project, DateOnly? From, DateOnly? To);

/// <param name="IsProjectLevel">Each board on its own. Otherwise every issue counts once, over all boards it is on in the selection.</param>
/// <param name="Previous">The period of the same length just before, for trends.</param>
public sealed record FlowView(DateOnly From, DateOnly To, bool IsProjectLevel, FlowReport Report, DateOnly PreviousFrom, DateOnly PreviousTo, FlowSummary Previous);

public enum FlowMetric { Completed, CycleTime, LeadTime, InProgress, Blocked, Unmapped, Excluded, FlowEfficiency, Ageing }

/// <param name="Category">What the status meant with the mappings as they are now. Empty when it has no meaning yet.</param>
/// <param name="StartIsKnown">False for the status a card had when first seen: it may have started earlier.</param>
public sealed record PeriodView(string? Status, StatusCategory? Category, FlowActivity? Activity, DateTimeOffset? StartedAt, DateTimeOffset? EndedAt, bool StartIsKnown, DataQuality Quality);

/// <param name="IsOpen">The board is open and the card is not archived.</param>
public sealed record CardHistoryView(long ProjectId, string ProjectTitle, bool IsOpen, IReadOnlyList<PeriodView> Periods);

/// <param name="Item">The figures of the item; LeftOut says why it has no cycle time.</param>
public sealed record WorkItemHistoryView(FlowItemView Item, WorkItemState State, DateTimeOffset CreatedAt, DateTimeOffset? ClosedAt, IReadOnlyList<string> Labels, IReadOnlyList<CardHistoryView> Cards);

/// <param name="LeftOut">Why the item does not count in the figure that was asked for. Empty when it counts.</param>
/// <param name="Projects">Titles of the boards in the selection that the item is on, so that a search finds them.</param>
/// <param name="AgeIsMinimum">The item was already in WIP when first seen: its age is at least this.</param>
public sealed record FlowItemView(long WorkItemId, string Title, string? Url, string? Repository, string? Status, StatusCategory? Category, string WorkType,
    DateTimeOffset? CompletedAt, double? CycleDays, double? LeadDays, double? AgeDays, bool AgeIsMinimum, bool IsBlocked, double BlockedDays,
    DataQuality Quality, bool CompletedInBulk, IReadOnlyList<string> UnmappedStatuses, LeftOut? LeftOut, IReadOnlyList<string> Labels, IReadOnlyList<string> Projects);

/// <summary>The flow metrics of what a user may see. Calculated on request from status periods, mappings and rules.</summary>
public class FlowService(IPortfolioDb db, TimeProvider clock)
{
    public async Task<FlowView> ReportAsync(AccessScope scope, FlowFilter filter, CancellationToken ct)
    {
        var data = await LoadAsync(scope, filter, ct);
        var items = data.Evaluate(data.Mappings);
        var report = FlowMetrics.Report(items, data.Options);
        var days = data.To.DayNumber - data.From.DayNumber + 1;
        var (previousFrom, previousTo) = (data.From.AddDays(-days), data.From.AddDays(-1));
        var previous = FlowMetrics.Report(items, data.Options with
        {
            From = FlowMetrics.StartOf(previousFrom, data.Options.Zone), To = FlowMetrics.StartOf(data.From, data.Options.Zone),
        });
        return new(data.From, data.To, filter.Project is not null, report, previousFrom, previousTo,
            new FlowSummary(previous.Completed, previous.CycleTime.Median, previous.CycleCoverage.Share, previous.Unmapped));
    }

    /// <summary>One issue with its periods on every board the user may see, and what each status means now.</summary>
    public async Task<WorkItemHistoryView> HistoryAsync(AccessScope scope, long workItemId, CancellationToken ct)
    {
        var data = await LoadAsync(scope, new FlowFilter(null, null, null, null), ct, [workItemId]);
        var issue = data.Issues.SingleOrDefault() ?? throw new RuleException("Work item not found.", RuleError.NotFound);
        var item = data.Evaluate(data.Mappings).Single();
        var set = new MappingSet(data.Mappings);
        var titles = await TitlesAsync([issue], ct);
        var now = data.Options.Now;
        return new(View(item, now, item.CycleLeftOut, titles), issue.State, issue.CreatedAt, issue.ClosedAt, issue.Labels,
            [.. issue.Cards.OrderByDescending(c => c.IsOpen).ThenBy(c => titles[c.ProjectId]).Select(c => new CardHistoryView(c.ProjectId, titles[c.ProjectId], c.IsOpen,
                [.. c.Periods.OrderBy(p => p.StartedAt ?? DateTimeOffset.MinValue).Select(p =>
                {
                    var mapping = StatusKeys.Name(p.Status) is { } status ? set.Resolve(c.ProjectId, c.OrganisationId, status)?.Mapping : null;
                    return new PeriodView(p.Status, mapping?.Category, mapping?.Activity, p.StartedAt, p.EndedAt, p.StartIsKnown, p.Quality);
                })]))]);
    }

    /// <summary>The issues hold only cards on boards the user may see, so no other title can come out.</summary>
    private Task<Dictionary<long, string>> TitlesAsync(IEnumerable<FlowIssue> issues, CancellationToken ct)
    {
        var ids = issues.SelectMany(i => i.Cards).Select(c => c.ProjectId).Distinct().ToArray();
        return db.Projects.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Title, ct);
    }

    private static FlowItemView View(ItemFlow i, DateTimeOffset now, LeftOut? leftOut, Dictionary<long, string> titles) =>
        new(i.Issue.WorkItemId, i.Issue.Title, i.Issue.Url, i.Issue.Repository, i.CurrentStatus, i.Category, i.WorkType,
            i.CompletedAt, i.CycleDays, i.LeadDays, i.AgeDays(now), i.InProgress && i.WipStart is null, i.IsBlocked, i.BlockedDays,
            i.Quality, i.CompletedInBulk, i.UnmappedStatuses, leftOut,
            i.Issue.Labels, [.. i.Issue.Cards.Select(c => titles[c.ProjectId]).Distinct().Order()]);

    public async Task<IReadOnlyList<FlowItemView>> ItemsAsync(AccessScope scope, FlowFilter filter, FlowMetric metric, CancellationToken ct)
    {
        var data = await LoadAsync(scope, filter, ct);
        var o = data.Options;
        var now = o.Now;
        bool InPeriod(ItemFlow i) => i.CompletedAt is { } at && at >= o.From && at < o.To;
        // Completed items without a known completion time are listed with the left-out items, as in the coverage.
        bool Completed(ItemFlow i) => i.IsUsable && (InPeriod(i) || i.UnknownCompletionIn(o.From, o.To));
        var items = data.Evaluate(data.Mappings);
        var limit = metric == FlowMetric.Ageing ? FlowMetrics.Report(items, o).AgeingLimit : null;
        var selected = metric switch
        {
            FlowMetric.Completed => items.Where(i => i.IsUsable && InPeriod(i)).Select(i => (i, (LeftOut?)null)),
            FlowMetric.CycleTime => items.Where(Completed).Select(i => (i, i.CycleLeftOut)),
            FlowMetric.LeadTime => items.Where(Completed).Select(i => (i, i.LeadLeftOut)),
            FlowMetric.FlowEfficiency => items.Where(Completed).Select(i => (i, i.EfficiencyLeftOut)),
            FlowMetric.InProgress => items.Where(i => i.InProgress).Select(i => (i, (LeftOut?)null)),
            FlowMetric.Blocked => items.Where(i => i.IsUsable && i.IsBlocked).Select(i => (i, (LeftOut?)null)),
            FlowMetric.Ageing => items.Where(i => limit is not null && FlowMetrics.IsAgeing(i, now, limit.Value)).Select(i => (i, (LeftOut?)null)),
            FlowMetric.Unmapped => items.Where(i => i.UnmappedStatuses.Count > 0 && !i.IsExcluded).Select(i => (i, (LeftOut?)LeftOut.Unmapped)),
            _ => items.Where(i => i.IsExcluded).Select(i => (i, (LeftOut?)LeftOut.Excluded)),
        };
        var titles = await TitlesAsync(data.Issues, ct);
        return [.. selected.OrderBy(x => x.Item2 is not null).ThenByDescending(x => x.i.CompletedAt ?? DateTimeOffset.MinValue).ThenByDescending(x => x.i.AgeDays(now) ?? 0)
            .Select(x => View(x.i, now, x.Item2, titles))];
    }

    internal sealed record Loaded(IReadOnlyList<FlowIssue> Issues, List<StatusMapping> Mappings, FlowRules Rules, FlowOptions Options, DateOnly From, DateOnly To)
    {
        private HashSet<(long, DateTimeOffset)>? bulk;
        public HashSet<(long Project, DateTimeOffset Moment)> Bulk => bulk ??= FlowMetrics.BulkChanges(Issues, Options.BulkSize);

        /// <summary>The items as they would be with these mappings, so that a change can be previewed before it is saved.</summary>
        public List<ItemFlow> Evaluate(IEnumerable<StatusMapping> mappings)
        {
            var set = new MappingSet(mappings);
            return [.. Issues.Select(i => FlowMetrics.Evaluate(i, (card, status) => set.Resolve(card.ProjectId, card.OrganisationId, status)?.Mapping, Rules, Options, Bulk))];
        }
    }

    private static readonly DateOnly Earliest = new(2000, 1, 1);
    private const int MaxDays = 5 * 366;

    /// <summary>Issues on visible boards, with their periods. Pull requests and drafts are left out, as decided on 2026-12-21.</summary>
    /// <param name="only">Only these issues.</param>
    internal async Task<Loaded> LoadAsync(AccessScope scope, FlowFilter filter, CancellationToken ct, long[]? only = null)
    {
        var settings = await db.Settings.AsNoTracking().Where(s => s.OrganisationId == null).ToListAsync(ct);
        string Setting(string key) => SettingCatalogue.Resolve(SettingCatalogue.Find(key)!, settings, null);
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(Setting(SettingCatalogue.TimeZone), out var found) ? found : TimeZoneInfo.Utc;
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var to = filter.To ?? today;
        var from = filter.From ?? FlowMetrics.WeekOf(now, zone).AddDays(-7 * 12);
        if (from > to) throw new RuleException("The first day must not come after the last day.");
        // A longer range would make one request count every item for thousands of weeks.
        if (from < Earliest || to.DayNumber - from.DayNumber > MaxDays) throw new RuleException($"Choose a period from {Earliest:yyyy-MM-dd} onwards and of at most five years.");
        var end = FlowMetrics.StartOf(to.AddDays(1), zone);
        var options = new FlowOptions(now, zone, FlowMetrics.StartOf(from, zone), end < now ? end : now, Setting(SettingCatalogue.ExcludeNotPlanned) == "true", int.Parse(Setting(SettingCatalogue.BulkSize)), int.Parse(Setting(SettingCatalogue.StalledDays)));

        var projects = db.VisibleProjects(scope).AsNoTracking().Where(p => p.MissingSince == null
            && (filter.Organisation == null || p.OrganisationId == filter.Organisation) && (filter.Project == null || p.Id == filter.Project));
        if (filter.Project is not null && !await projects.AnyAsync(ct)) throw new RuleException("Project not found.", RuleError.NotFound);
        var cards = await (from i in db.BoardItems(scope).AsNoTracking()
                           join p in projects on i.ProjectId equals p.Id
                           join w in db.WorkItems on i.WorkItemId equals (long?)w.Id
                           where w.Kind == WorkItemKind.Issue && w.MissingSince == null && (only == null || only.Contains(w.Id))
                           // An archived card no longer counts as being on the board, like a card on a closed board.
                           select new { CardId = i.Id, i.ProjectId, i.AddedAt, i.UpdatedAt, p.OrganisationId, IsOpen = !p.IsClosed && !i.IsArchived, Work = w }).ToListAsync(ct);
        var periods = (await (from x in db.StatusPeriods.AsNoTracking()
                              join i in db.BoardItems(scope) on x.ProjectItemId equals i.Id
                              join p in projects on i.ProjectId equals p.Id
                              where only == null || (i.WorkItemId != null && only.Contains(i.WorkItemId.Value))
                              select x).ToListAsync(ct)).ToLookup(x => x.ProjectItemId);
        // Moves that GitHub gave no date, and that cannot be placed in the week in which they were noticed.
        var updated = cards.ToDictionary(c => c.CardId, c => c.UpdatedAt);
        var undated = (await (from e in db.EventRecords.AsNoTracking()
                              join i in db.BoardItems(scope) on e.ProjectItemId equals (long?)i.Id
                              join p in projects on i.ProjectId equals p.Id
                              where e.Source == EventSource.Observed && (only == null || (i.WorkItemId != null && only.Contains(i.WorkItemId.Value)))
                              select new { CardId = i.Id, e.ObservedAt, e.ObservedAfter }).ToListAsync(ct))
            .Where(e => updated.TryGetValue(e.CardId, out var at) && !FlowMetrics.IsDated(e.ObservedAt, e.ObservedAfter, at, zone)).Select(e => (e.CardId, (DateTimeOffset?)e.ObservedAt)).ToHashSet();
        var issues = cards.GroupBy(c => c.Work.Id).Select(g =>
        {
            var w = g.First().Work;
            return new FlowIssue(w.Id, w.Title, w.Url, w.RepositoryName, w.CreatedAt, w.CreatedAtUnreliable, w.State, w.ClosedAt, w.CloseReason, w.IssueType, w.Labels,
                [.. g.Select(c => new FlowCard(c.CardId, c.ProjectId, c.OrganisationId, c.IsOpen,
                    [.. periods[c.CardId].Select(x => new FlowPeriod(x.Status, x.StartedAt, x.EndedAt, x.StartIsKnown, x.Quality, undated.Contains((c.CardId, x.StartedAt)), undated.Contains((c.CardId, x.EndedAt))))], c.AddedAt))], w.UpdatedAt);
        }).ToList();
        var mappings = await db.StatusMappings.AsNoTracking().ToListAsync(ct);
        var rules = new FlowRules(await db.ClassificationRules.AsNoTracking().ToListAsync(ct));
        return new(issues, mappings, rules, options, from, to);
    }
}
