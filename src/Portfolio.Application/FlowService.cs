using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

/// <param name="From">First day, in the reporting time zone. Default: the Monday twelve weeks before this week.</param>
/// <param name="To">Last day, included. Default: today.</param>
public sealed record FlowFilter(long? Organisation, long? Project, DateOnly? From, DateOnly? To);

/// <param name="IsProjectLevel">Each board on its own. Otherwise every issue counts once, over all boards it is on in the selection.</param>
public sealed record FlowView(DateOnly From, DateOnly To, bool IsProjectLevel, FlowReport Report);

public enum FlowMetric { Completed, CycleTime, LeadTime, InProgress, Blocked, Unmapped, Excluded, FlowEfficiency }

/// <param name="LeftOut">Why the item does not count in the figure that was asked for. Empty when it counts.</param>
/// <param name="AgeIsMinimum">The item was already in WIP when first seen: its age is at least this.</param>
public sealed record FlowItemView(long WorkItemId, string Title, string? Url, string? Repository, string? Status, StatusCategory? Category, string WorkType,
    DateTimeOffset? CompletedAt, double? CycleDays, double? LeadDays, double? AgeDays, bool AgeIsMinimum, bool IsBlocked, double BlockedDays,
    DataQuality Quality, bool CompletedInBulk, IReadOnlyList<string> UnmappedStatuses, LeftOut? LeftOut);

/// <summary>The flow metrics of what a user may see. Calculated on request from status periods, mappings and rules.</summary>
public class FlowService(IPortfolioDb db, TimeProvider clock)
{
    public async Task<FlowView> ReportAsync(AccessScope scope, FlowFilter filter, CancellationToken ct)
    {
        var data = await LoadAsync(scope, filter, ct);
        return new(data.From, data.To, filter.Project is not null, FlowMetrics.Report(data.Evaluate(data.Mappings), data.Options));
    }

    public async Task<IReadOnlyList<FlowItemView>> ItemsAsync(AccessScope scope, FlowFilter filter, FlowMetric metric, CancellationToken ct)
    {
        var data = await LoadAsync(scope, filter, ct);
        var o = data.Options;
        var now = o.Now;
        bool InPeriod(ItemFlow i) => i.CompletedAt is { } at && at >= o.From && at < o.To;
        // Completed items without a known completion time are listed with the left-out items, as in the coverage.
        bool Completed(ItemFlow i) => i.IsUsable && (InPeriod(i) || i.UnknownCompletionIn(o.From, o.To));
        var items = data.Evaluate(data.Mappings);
        var selected = metric switch
        {
            FlowMetric.Completed => items.Where(i => i.IsUsable && InPeriod(i)).Select(i => (i, (LeftOut?)null)),
            FlowMetric.CycleTime => items.Where(Completed).Select(i => (i, i.CycleLeftOut)),
            FlowMetric.LeadTime => items.Where(Completed).Select(i => (i, i.LeadLeftOut)),
            FlowMetric.FlowEfficiency => items.Where(Completed).Select(i => (i, i.EfficiencyLeftOut)),
            FlowMetric.InProgress => items.Where(i => i.InProgress).Select(i => (i, (LeftOut?)null)),
            FlowMetric.Blocked => items.Where(i => i.IsUsable && i.IsBlocked).Select(i => (i, (LeftOut?)null)),
            FlowMetric.Unmapped => items.Where(i => i.UnmappedStatuses.Count > 0 && !i.IsExcluded).Select(i => (i, (LeftOut?)LeftOut.Unmapped)),
            _ => items.Where(i => i.IsExcluded).Select(i => (i, (LeftOut?)LeftOut.Excluded)),
        };
        return [.. selected.OrderBy(x => x.Item2 is not null).ThenByDescending(x => x.i.CompletedAt ?? DateTimeOffset.MinValue).ThenByDescending(x => x.i.AgeDays(now) ?? 0)
            .Select(x => new FlowItemView(x.i.Issue.WorkItemId, x.i.Issue.Title, x.i.Issue.Url, x.i.Issue.Repository, x.i.CurrentStatus, x.i.Category, x.i.WorkType,
                x.i.CompletedAt, x.i.CycleDays, x.i.LeadDays, x.i.AgeDays(now), x.i.InProgress && x.i.WipStart is null, x.i.IsBlocked, x.i.BlockedDays,
                x.i.Quality, x.i.CompletedInBulk, x.i.UnmappedStatuses, x.Item2))];
    }

    internal sealed record Loaded(IReadOnlyList<FlowIssue> Issues, List<StatusMapping> Mappings, FlowRules Rules, FlowOptions Options, DateOnly From, DateOnly To)
    {
        private HashSet<(long, DateTimeOffset)>? bulk;

        /// <summary>The items as they would be with these mappings, so that a change can be previewed before it is saved.</summary>
        public List<ItemFlow> Evaluate(IEnumerable<StatusMapping> mappings)
        {
            var set = new MappingSet(mappings);
            bulk ??= FlowMetrics.BulkChanges(Issues, Options.BulkSize);
            return [.. Issues.Select(i => FlowMetrics.Evaluate(i, (card, status) => set.Resolve(card.ProjectId, card.OrganisationId, status)?.Mapping, Rules, Options, bulk))];
        }
    }

    private static readonly DateOnly Earliest = new(2000, 1, 1);
    private const int MaxDays = 5 * 366;

    /// <summary>Issues on visible boards, with their periods. Pull requests and drafts are left out, as decided on 2026-12-21.</summary>
    internal async Task<Loaded> LoadAsync(AccessScope scope, FlowFilter filter, CancellationToken ct)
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
        var options = new FlowOptions(now, zone, FlowMetrics.StartOf(from, zone), end < now ? end : now, Setting(SettingCatalogue.ExcludeNotPlanned) == "true", int.Parse(Setting(SettingCatalogue.BulkSize)));

        var projects = db.Projects.AsNoTracking().VisibleTo(scope).Where(p => p.MissingSince == null
            && (filter.Organisation == null || p.OrganisationId == filter.Organisation) && (filter.Project == null || p.Id == filter.Project));
        if (filter.Project is not null && !await projects.AnyAsync(ct)) throw new RuleException("Project not found.", RuleError.NotFound);
        var cards = await (from i in db.BoardItems(scope).AsNoTracking()
                           join p in projects on i.ProjectId equals p.Id
                           join w in db.WorkItems on i.WorkItemId equals (long?)w.Id
                           where w.Kind == WorkItemKind.Issue && w.MissingSince == null
                           // An archived card no longer counts as being on the board, like a card on a closed board.
                           select new { CardId = i.Id, i.ProjectId, p.OrganisationId, IsOpen = !p.IsClosed && !i.IsArchived, Work = w }).ToListAsync(ct);
        var periods = (await (from x in db.StatusPeriods.AsNoTracking()
                              join i in db.BoardItems(scope) on x.ProjectItemId equals i.Id
                              join p in projects on i.ProjectId equals p.Id
                              select x).ToListAsync(ct)).ToLookup(x => x.ProjectItemId);
        var issues = cards.GroupBy(c => c.Work.Id).Select(g =>
        {
            var w = g.First().Work;
            return new FlowIssue(w.Id, w.Title, w.Url, w.RepositoryName, w.CreatedAt, w.CreatedAtUnreliable, w.State, w.ClosedAt, w.CloseReason, w.IssueType, w.Labels,
                [.. g.Select(c => new FlowCard(c.CardId, c.ProjectId, c.OrganisationId, c.IsOpen,
                    [.. periods[c.CardId].Select(x => new FlowPeriod(x.Status, x.StartedAt, x.EndedAt, x.StartIsKnown, x.Quality))]))]);
        }).ToList();
        var mappings = await db.StatusMappings.AsNoTracking().ToListAsync(ct);
        var rules = new FlowRules(await db.ClassificationRules.AsNoTracking().ToListAsync(ct));
        return new(issues, mappings, rules, options, from, to);
    }
}
