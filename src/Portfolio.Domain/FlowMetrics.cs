namespace Portfolio.Domain;

/// <summary>One stretch of time a card spent in one status. See <see cref="StatusPeriod"/>.</summary>
/// <param name="StartIsUndated">StartedAt is only when the application noticed the status. The move was made before it, perhaps long before. See <see cref="FlowMetrics.IsDated"/>.</param>
/// <param name="EndIsUndated">The same for EndedAt.</param>
public sealed record FlowPeriod(string? Status, DateTimeOffset? StartedAt, DateTimeOffset? EndedAt, bool StartIsKnown, DataQuality Quality, bool StartIsUndated = false, bool EndIsUndated = false);

/// <param name="IsOpen">The board is open and the card is on it, not archived. A closed board or an archived card does not hold back completion at portfolio level.</param>
/// <param name="AddedAt">When it was put on the board. Empty when GitHub does not say.</param>
public sealed record FlowCard(long CardId, long ProjectId, long OrganisationId, bool IsOpen, IReadOnlyList<FlowPeriod> Periods, DateTimeOffset? AddedAt = null);

public sealed record FlowIssue(long WorkItemId, string Title, string? Url, string? Repository, DateTimeOffset CreatedAt, bool CreatedAtUnreliable,
    WorkItemState State, DateTimeOffset? ClosedAt, string? CloseReason, string? IssueType, IReadOnlyList<string> Labels, IReadOnlyList<FlowCard> Cards, DateTimeOffset? UpdatedAt = null);

public enum LeftOut
{
    /// <summary>A status of the item has no mapping.</summary>
    Unmapped,
    Excluded,
    NeverInWip,
    /// <summary>The card was already in WIP, or already done, when it was first seen, or the moment is not known.</summary>
    UnknownStart,
    UnknownCompletion,
    UnreliableCreation,
    /// <summary>Part of the cycle time was in a status without an activity, such as TO DO.</summary>
    NoActivity,
    /// <summary>On several boards: active time cannot be combined.</summary>
    SeveralBoards,
}

public sealed record FlowOptions(DateTimeOffset Now, TimeZoneInfo Zone, DateTimeOffset From, DateTimeOffset To, bool ExcludeClosedAsNotPlanned = true, int BulkSize = 10, int StalledDays = 7)
{
    public static readonly TimeSpan BulkWindow = TimeSpan.FromMinutes(10);
}

/// <summary>What the metrics need to know about one item, worked out once.</summary>
/// <param name="WipSeen">In WIP since this moment at least, when its start is not known.</param>
/// <param name="CompletionNoticedAt">When the application noticed a completion that has no date.</param>
public sealed record ItemFlow(FlowIssue Issue, string WorkType, string? CurrentStatus, StatusCategory? Category, FlowActivity? Activity, bool IsBlocked,
    IReadOnlyList<string> UnmappedStatuses, bool IsExcluded, bool IsDone, DateTimeOffset? CompletedAt, DateTimeOffset? WipStart,
    DateTimeOffset? EarliestSeen, double? CycleDays, LeftOut? CycleLeftOut, double? LeadDays, LeftOut? LeadLeftOut, double? ActiveDays, LeftOut? EfficiencyLeftOut,
    double BlockedDays, DataQuality Quality, bool CompletedInBulk, IReadOnlyList<(DateTimeOffset Start, DateTimeOffset? End)> WipSpans,
    DateTimeOffset? WipSeen, DateTimeOffset? CompletionNoticedAt)
{
    public bool IsUsable => UnmappedStatuses.Count == 0 && !IsExcluded;
    public bool InProgress => IsUsable && Category == StatusCategory.Wip && Issue.State == WorkItemState.Open;

    /// <summary>
    /// Already done when first seen, or moved without a date, so the completion time is unknown; it lies before that moment. Such an item
    /// counts against coverage only in the period in which that was noticed, not in every period after it.
    /// </summary>
    public bool UnknownCompletionIn(DateTimeOffset from, DateTimeOffset to) => IsUsable && IsDone && CompletedAt is null && (CompletionNoticedAt ?? EarliestSeen) is { } seen && seen >= from && seen < to;
    /// <summary>Days in WIP until now. With an unknown start, at least this many.</summary>
    public double? AgeDays(DateTimeOffset now) => !InProgress ? null : (WipStart ?? WipSeen ?? EarliestSeen) is { } start ? (now - start).TotalDays : null;
}

public sealed record Statistics(int Count, double? Median, double? Average, double? P85, double? P95)
{
    /// <summary>Percentiles from 20 items; below 5 items only the items themselves are shown.</summary>
    public static Statistics Of(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length < 5) return new(sorted.Length, null, null, null, null);
        return new(sorted.Length, Percentile(sorted, 0.5), sorted.Average(), sorted.Length >= 20 ? Percentile(sorted, 0.85) : null, sorted.Length >= 20 ? Percentile(sorted, 0.95) : null);
    }

    /// <summary>Linear between the nearest ranks, as spreadsheets do.</summary>
    public static double Percentile(double[] sorted, double p)
    {
        var rank = p * (sorted.Length - 1);
        var low = (int)Math.Floor(rank);
        var high = (int)Math.Ceiling(rank);
        return sorted[low] + (sorted[high] - sorted[low]) * (rank - low);
    }
}

public enum MetricQuality { GitHubHistory, Observed, Estimated, Incomplete, Unavailable }

/// <param name="Used">Items the figure is based on.</param>
/// <param name="Total">Items that should count. Coverage is Used ÷ Total.</param>
public sealed record Coverage(int Used, int Total, IReadOnlyDictionary<LeftOut, int> Reasons)
{
    public double? Share => Total == 0 ? null : (double)Used / Total;
}

public sealed record WeekCount(DateOnly Week, int Count, int InBulk);

/// <summary>Median cycle time of the items completed in a week, and how many items it is based on.</summary>
public sealed record WeekValue(DateOnly Week, double? Median, int Count);

/// <param name="CompletionUnknown">Items found done in the period, while nothing shows when they were completed. Not part of Completed.</param>
public sealed record FlowReport(
    IReadOnlyList<WeekCount> Throughput, int Completed, int CompletionUnknown,
    Statistics CycleTime, Coverage CycleCoverage, MetricQuality CycleQuality,
    Statistics LeadTime, Coverage LeadCoverage, MetricQuality LeadQuality,
    int InProgress, IReadOnlyList<WeekCount> WipPerWeek, Statistics Age,
    int Blocked, double BlockedDays,
    IReadOnlyDictionary<string, int> WorkTypes,
    double? FlowEfficiency, Coverage EfficiencyCoverage,
    int Unmapped, IReadOnlyDictionary<string, int> UnmappedStatuses, int Excluded,
    IReadOnlyList<WeekValue> CycleTrend, int Ageing, double? AgeingLimit);

/// <summary>
/// The flow metrics of <see href="../../docs/METRICS.md">METRICS.md</see>. Work is completed when it enters a DONE status and stays there
/// (decided on 2026-12-21); at portfolio level when it is DONE on every open board it is on.
/// </summary>
public static class FlowMetrics
{
    private static readonly string[] ClosedAsExcluded = ["NOT_PLANNED", "DUPLICATE"];
    public static bool IsClosedAsExcluded(FlowIssue issue) => issue.State == WorkItemState.Closed && issue.CloseReason is { } reason && ClosedAsExcluded.Contains(reason);

    /// <param name="resolve">The mapping of a status on a card's board, or null when it has none.</param>
    /// <param name="bulk">Moments at which a card entered a status as part of a bulk change, per project.</param>
    public static ItemFlow Evaluate(FlowIssue issue, Func<FlowCard, string, Mapping?> resolve, FlowRules rules, FlowOptions options, ISet<(long Project, DateTimeOffset Moment)>? bulk = null)
    {
        var cards = issue.Cards.Select(c => EvaluateCard(c, resolve, options.Now)).ToList();
        var unmapped = cards.SelectMany(c => c.Unmapped).Distinct().Order().ToList();
        var open = cards.Where(c => c.Card.IsOpen).ToList();
        var counted = open.Count > 0 ? open : cards;

        // DONE on every board that counts; completed when the last of them got there.
        var done = counted.Count > 0 && counted.All(c => c.Category == StatusCategory.Done);
        var completionKnown = done && counted.All(c => c.CompletedAt is not null);
        DateTimeOffset? completedAt = completionKnown ? counted.Max(c => c.CompletedAt) : null;
        var current = counted.Count == 0 ? null : done ? counted.MaxBy(c => c.CompletedAt ?? DateTimeOffset.MinValue)
            : counted.FirstOrDefault(c => c.Category == StatusCategory.Wip) ?? counted.FirstOrDefault(c => c.Category is not null) ?? counted[0];

        var excluded = (options.ExcludeClosedAsNotPlanned && IsClosedAsExcluded(issue))
            || (counted.Count > 0 && counted.All(c => c.Category == StatusCategory.Excluded));

        // The clock starts at the first entry into WIP on any board, before completion.
        var starts = cards.Where(c => c.WipIndex is not null && (completedAt is null || c.WipStart is null || c.WipStart <= completedAt)).ToList();
        // A card first seen already in WIP may have entered it earlier. A known start still counts when it lies before that card was first seen.
        var known = starts.Select(c => c.WipStart).OfType<DateTimeOffset>().ToList();
        var firstSeenInWip = starts.Where(c => c.WipStart is null).Select(c => c.Periods[c.WipIndex!.Value].Period.StartedAt).ToList();
        var startKnown = known.Count > 0 && firstSeenInWip.All(seen => seen is not null && known.Min() <= seen);
        DateTimeOffset? wipStart = startKnown ? known.Min() : null;
        var earliest = cards.SelectMany(c => c.Card.Periods).Select(p => p.StartedAt).Where(s => s is not null).Min();

        LeftOut? cycleLeftOut = !issue.IsUsable(unmapped, excluded) ? Reason(unmapped, excluded)
            : !completionKnown ? LeftOut.UnknownCompletion
            : starts.Count == 0 ? LeftOut.NeverInWip
            : !startKnown ? LeftOut.UnknownStart : null;
        double? cycle = cycleLeftOut is null ? (completedAt!.Value - wipStart!.Value).TotalDays : null;

        LeftOut? leadLeftOut = !issue.IsUsable(unmapped, excluded) ? Reason(unmapped, excluded)
            : !completionKnown ? LeftOut.UnknownCompletion
            : issue.CreatedAtUnreliable ? LeftOut.UnreliableCreation : null;
        double? lead = leadLeftOut is null ? Math.Max(0, (completedAt!.Value - issue.CreatedAt).TotalDays) : null;

        double? active = null;
        var efficiencyLeftOut = cycleLeftOut;
        if (efficiencyLeftOut is null)
        {
            if (cards.Count > 1) efficiencyLeftOut = LeftOut.SeveralBoards;
            else
            {
                var card = cards[0];
                var during = card.Periods.Skip(card.WipIndex!.Value).Take(card.DoneIndex!.Value - card.WipIndex.Value).ToList();
                if (during.Any(p => p.Mapping?.Activity is null)) efficiencyLeftOut = LeftOut.NoActivity;
                // Without the moment of a move in between, the time cannot be split over the two statuses.
                else if (during.Any(p => p.Period.StartIsUndated || p.Period.EndIsUndated)) efficiencyLeftOut = LeftOut.UnknownStart;
                else active = during.Where(p => p.Mapping!.Activity == FlowActivity.Active).Sum(p => Days(p.Period, options.Now));
            }
        }

        var blockedByRule = rules.IsBlocked(issue);
        var blockedNow = issue.State == WorkItemState.Open && !done && (blockedByRule || cards.Any(c => c.Activity == FlowActivity.Blocked));
        var blockedDays = cards.Max(c => (double?)c.Periods.Where(p => p.Mapping?.Activity == FlowActivity.Blocked).Sum(p => Days(p.Period, options.Now))) ?? 0;
        // Only the periods the figures use: from the first entry into WIP, or completion, onwards. Earlier estimates do not matter.
        var quality = cards.SelectMany(UsedPeriods).Select(p => p.Quality).DefaultIfEmpty(DataQuality.Estimated).Max();
        var inBulk = completedAt is { } at && bulk is not null && counted.Any(c => c.CompletedAt == at && bulk.Contains((c.Card.ProjectId, at)));

        var spans = cards.SelectMany(c => c.Periods.Where(p => p.Mapping?.Category == StatusCategory.Wip && p.Period.StartedAt is not null).Select(p => (p.Period.StartedAt!.Value, p.Period.EndedAt))).ToList();
        return new(issue, rules.WorkType(issue), current?.Status, current?.Category, current?.Activity, blockedNow, unmapped, excluded,
            done, completedAt, wipStart, earliest, cycle, cycleLeftOut, lead, leadLeftOut, active, efficiencyLeftOut, blockedDays, quality, inBulk, spans,
            startKnown ? null : known.Cast<DateTimeOffset?>().Concat(firstSeenInWip).Min(),
            done && !completionKnown ? counted.Where(c => c.CompletedAt is null).Select(c => c.Periods[c.DoneIndex!.Value].Period).Where(p => p.StartIsUndated).Max(p => p.StartedAt) : null);
    }

    private static IEnumerable<FlowPeriod> UsedPeriods(CardFlow c)
    {
        var from = c.WipIndex ?? c.DoneIndex ?? Math.Max(0, c.Periods.Count - 1);
        var to = c.DoneIndex ?? c.Periods.Count - 1;
        return c.Periods.Skip(from).Take(to - from + 1).Select(p => p.Period);
    }

    private static bool IsUsable(this FlowIssue _, IReadOnlyList<string> unmapped, bool excluded) => unmapped.Count == 0 && !excluded;
    private static LeftOut Reason(IReadOnlyList<string> unmapped, bool excluded) => excluded ? LeftOut.Excluded : LeftOut.Unmapped;

    private static double Days(FlowPeriod p, DateTimeOffset now) => p.StartedAt is { } start ? Math.Max(0, ((p.EndedAt ?? now) - start).TotalDays) : 0;

    /// <summary>
    /// GitHub times and observed ones count. An estimate does not, such as the status a card had when first seen, and neither does the moment
    /// at which an undated move was noticed.
    /// </summary>
    internal static DateTimeOffset? KnownStart(FlowPeriod p) => !p.StartIsUndated && (p.StartIsKnown || p.Quality != DataQuality.Estimated) ? p.StartedAt : null;

    /// <summary>
    /// Whether the moment at which a move was noticed can stand for the moment it was made. GitHub gave it no date, and it lies between two
    /// synchronisations. It counts when it was certainly made in the week in which it was noticed: the synchronisation before was in that week
    /// too, and GitHub's own date of the last change of the card is not older than that week.
    /// </summary>
    public static bool IsDated(DateTimeOffset noticedAt, DateTimeOffset? observedAfter, DateTimeOffset cardUpdatedAt, TimeZoneInfo zone) =>
        StartOf(WeekOf(noticedAt, zone), zone) is var week && observedAfter >= week && cardUpdatedAt >= week;

    private sealed record MappedPeriod(FlowPeriod Period, Mapping? Mapping);

    private sealed record CardFlow(FlowCard Card, IReadOnlyList<MappedPeriod> Periods, IReadOnlyList<string> Unmapped, string? Status, StatusCategory? Category, FlowActivity? Activity,
        int? WipIndex, DateTimeOffset? WipStart, int? DoneIndex, DateTimeOffset? CompletedAt);

    private static CardFlow EvaluateCard(FlowCard card, Func<FlowCard, string, Mapping?> resolve, DateTimeOffset now)
    {
        var periods = card.Periods.OrderBy(p => p.StartedAt ?? DateTimeOffset.MinValue).ThenBy(p => p.EndedAt ?? DateTimeOffset.MaxValue)
            .Select(p => new MappedPeriod(p, StatusKeys.Name(p.Status) is { } status ? resolve(card, status) : null)).ToList();
        var unmapped = periods.Where(p => StatusKeys.Name(p.Period.Status) is not null && p.Mapping is null).Select(p => p.Period.Status!).Distinct().ToList();
        var last = periods.Count > 0 && periods[^1].Period.EndedAt is null ? periods[^1] : null;

        // The last stretch of DONE periods that lasts until now; completion is where it began.
        int? doneIndex = null;
        if (last?.Mapping?.Category == StatusCategory.Done)
        {
            doneIndex = periods.Count - 1;
            while (doneIndex > 0 && periods[doneIndex.Value - 1].Mapping?.Category == StatusCategory.Done && periods[doneIndex.Value - 1].Period.EndedAt == periods[doneIndex.Value].Period.StartedAt) doneIndex--;
        }
        var completedAt = doneIndex is { } d ? KnownStart(periods[d].Period) : null;

        // First entry into WIP before completion. A card first seen already in WIP has an unknown start.
        int? wipIndex = null;
        for (var i = 0; i < (doneIndex ?? periods.Count); i++)
            if (periods[i].Mapping?.Category == StatusCategory.Wip) { wipIndex = i; break; }
        var wipStart = wipIndex is { } w ? KnownStart(periods[w].Period) : null;

        return new(card, periods, unmapped, last?.Period.Status, last?.Mapping?.Category, last?.Mapping?.Activity, wipIndex, wipStart, doneIndex, completedAt);
    }

    /// <summary>
    /// Ten or more cards that entered the same status on one project within ten minutes. Dates stay as they are; charts show a marker.
    /// </summary>
    public static HashSet<(long Project, DateTimeOffset Moment)> BulkChanges(IEnumerable<FlowIssue> issues, int size)
    {
        var result = new HashSet<(long, DateTimeOffset)>();
        var entries = issues.SelectMany(i => i.Cards).SelectMany(c => c.Periods.Where(p => p.StartIsKnown && p.StartedAt is not null && StatusKeys.Name(p.Status) is not null)
            .Select(p => (c.ProjectId, Key: StatusKeys.Of(p.Status!), Moment: p.StartedAt!.Value)));
        foreach (var group in entries.GroupBy(e => (e.ProjectId, e.Key)))
            foreach (var moment in Bulk(group.Select(e => e.Moment), size)) result.Add((group.Key.ProjectId, moment));
        return result;
    }

    /// <summary>The moments that lie close together with enough others.</summary>
    public static IEnumerable<DateTimeOffset> Bulk(IEnumerable<DateTimeOffset> all, int size)
    {
        var moments = all.Order().ToArray();
        for (int start = 0, end = 0; start < moments.Length; start++)
        {
            while (end < moments.Length && moments[end] - moments[start] <= FlowOptions.BulkWindow) end++;
            if (end - start >= size)
                for (var i = start; i < end; i++) yield return moments[i];
        }
    }

    /// <summary>Monday of the week the moment falls in, in the reporting time zone.</summary>
    public static DateOnly WeekOf(DateTimeOffset moment, TimeZoneInfo zone)
    {
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, zone).DateTime);
        return day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
    }

    /// <summary>The first moment of a local day, also on a daylight saving change.</summary>
    public static DateTimeOffset StartOf(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(TimeOnly.MinValue);
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    public static FlowReport Report(IReadOnlyList<ItemFlow> items, FlowOptions options)
    {
        var weeks = new List<DateOnly>();
        for (var w = WeekOf(options.From, options.Zone); StartOf(w, options.Zone) < options.To; w = w.AddDays(7)) weeks.Add(w);

        var usable = items.Where(i => i.IsUsable).ToList();
        var completed = usable.Where(i => i.CompletedAt is { } at && at >= options.From && at < options.To).ToList();
        // Completed items whose completion time is unknown cannot be placed in a period, but cycle time coverage names them.
        var unknownCompletion = usable.Count(i => i.UnknownCompletionIn(options.From, options.To));

        var throughput = weeks.Select(w => new WeekCount(w, completed.Count(i => WeekOf(i.CompletedAt!.Value, options.Zone) == w),
            completed.Count(i => i.CompletedInBulk && WeekOf(i.CompletedAt!.Value, options.Zone) == w))).ToList();

        var cycleUsed = completed.Where(i => i.CycleDays is not null).ToList();
        var cycleCoverage = CoverageOf(completed, i => i.CycleLeftOut, unknownCompletion);
        var leadUsed = completed.Where(i => i.LeadDays is not null).ToList();
        var leadCoverage = CoverageOf(completed, i => i.LeadLeftOut, unknownCompletion);
        var efficiencyUsed = completed.Where(i => i.ActiveDays is not null && i.CycleDays > 0).ToList();
        var efficiencyCoverage = CoverageOf(completed, i => i.EfficiencyLeftOut, unknownCompletion);

        var wip = usable.Where(i => i.InProgress).ToList();
        var wipPerWeek = weeks.Select(w =>
        {
            var moment = Min(StartOf(w.AddDays(7), options.Zone), options.Now);
            return new WeekCount(w, usable.Count(i => InWipAt(i, moment)), 0);
        }).ToList();

        var unmapped = items.Where(i => i.UnmappedStatuses.Count > 0 && !i.IsExcluded).ToList();
        var cycle = Statistics.Of(cycleUsed.Select(i => i.CycleDays!.Value));
        var trend = weeks.Select(w =>
        {
            var days = cycleUsed.Where(i => WeekOf(i.CompletedAt!.Value, options.Zone) == w).Select(i => i.CycleDays!.Value).ToList();
            // Like every median here: none below five items, so a quiet week shows its count only.
            return new WeekValue(w, Statistics.Of(days).Median, days.Count);
        }).ToList();
        // Ageing: in progress for longer than 85% of the completed items took. Needs the 85th percentile, so 20 completed items.
        var limit = cycle.P85;
        return new(throughput, completed.Count, unknownCompletion,
            cycle, cycleCoverage, QualityOf(cycleUsed, cycleCoverage),
            Statistics.Of(leadUsed.Select(i => i.LeadDays!.Value)), leadCoverage, QualityOf(leadUsed, leadCoverage),
            wip.Count, wipPerWeek, Statistics.Of(wip.Select(i => i.AgeDays(options.Now)).OfType<double>()),
            usable.Count(i => i.IsBlocked), usable.Where(i => i.IsBlocked).Sum(i => i.BlockedDays),
            completed.GroupBy(i => i.WorkType).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count()),
            efficiencyUsed.Count == 0 ? null : efficiencyUsed.Sum(i => i.ActiveDays!.Value) / efficiencyUsed.Sum(i => i.CycleDays!.Value), efficiencyCoverage,
            unmapped.Count, unmapped.SelectMany(i => i.UnmappedStatuses).GroupBy(s => s).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count()),
            items.Count(i => i.IsExcluded),
            trend, limit is null ? 0 : wip.Count(i => IsAgeing(i, options.Now, limit.Value)), limit);
    }

    public static bool IsAgeing(ItemFlow item, DateTimeOffset now, double limit) => item.InProgress && item.AgeDays(now) > limit;

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    /// <summary>In WIP at that moment on at least one board, and not completed then.</summary>
    private static bool InWipAt(ItemFlow item, DateTimeOffset moment) =>
        item.WipSpans.Any(s => s.Start <= moment && (s.End is null || s.End > moment))
        && !(item.CompletedAt is { } done && done <= moment) && !(item.Issue.ClosedAt is { } closed && closed <= moment);

    private static Coverage CoverageOf(IReadOnlyList<ItemFlow> completed, Func<ItemFlow, LeftOut?> reason, int unknownCompletion)
    {
        var reasons = completed.Select(reason).OfType<LeftOut>().GroupBy(r => r).ToDictionary(g => g.Key, g => g.Count());
        if (unknownCompletion > 0) reasons[LeftOut.UnknownCompletion] = reasons.GetValueOrDefault(LeftOut.UnknownCompletion) + unknownCompletion;
        var used = completed.Count(i => reason(i) is null);
        return new(used, completed.Count + unknownCompletion, reasons);
    }

    /// <summary>The weakest source of the times used, then Incomplete below 70% coverage and Unavailable without items.</summary>
    private static MetricQuality QualityOf(IReadOnlyList<ItemFlow> used, Coverage coverage) =>
        used.Count == 0 ? MetricQuality.Unavailable
        : coverage.Share < 0.7 ? MetricQuality.Incomplete
        : used.Max(i => i.Quality) switch { DataQuality.GitHubHistory => MetricQuality.GitHubHistory, DataQuality.Observed => MetricQuality.Observed, _ => MetricQuality.Estimated };
}

/// <summary>Work type and blocked rules that apply to an item, by priority.</summary>
public sealed class FlowRules(IEnumerable<ClassificationRule> rules)
{
    public const string Unclassified = "Unclassified";
    private readonly List<ClassificationRule> ordered = [.. rules.OrderBy(r => r.Priority).ThenBy(r => r.ProjectId is null ? r.OrganisationId is null ? 2 : 1 : 0).ThenBy(r => r.Id)];
    public static readonly FlowRules None = new([]);

    private bool Applies(ClassificationRule rule, FlowIssue issue) =>
        (rule.ProjectId is null || issue.Cards.Any(c => c.ProjectId == rule.ProjectId)) && (rule.OrganisationId is null || issue.Cards.Any(c => c.OrganisationId == rule.OrganisationId));

    private static bool Matches(ClassificationRule rule, FlowIssue issue) => rule.MatchOn switch
    {
        RuleMatch.IssueType => string.Equals(issue.IssueType, rule.MatchValue, StringComparison.OrdinalIgnoreCase),
        _ => issue.Labels.Any(l => string.Equals(l, rule.MatchValue, StringComparison.OrdinalIgnoreCase)),
    };

    /// <summary>The GitHub issue type first, then rules, otherwise Unclassified.</summary>
    public string WorkType(FlowIssue issue) =>
        issue.IssueType ?? ordered.FirstOrDefault(r => r.Purpose == RulePurpose.WorkType && Applies(r, issue) && Matches(r, issue))?.Result ?? Unclassified;

    public bool IsBlocked(FlowIssue issue) => ordered.Any(r => r.Purpose == RulePurpose.Blocked && Applies(r, issue) && Matches(r, issue));
}
