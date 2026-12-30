namespace Portfolio.Domain;

/// <summary>Where a card is in the way from idea to release, for the sprint report.</summary>
public enum SprintStage { Backlog, Development, Delivered, Done }

/// <summary>Why an item is on the list for today.</summary>
public enum AttentionReason
{
    Blocked,
    /// <summary>In development for longer than the suggested SLE.</summary>
    PastTarget,
    /// <summary>In development without a status move for a number of days, a setting.</summary>
    Stalled,
}

/// <summary>One stay in a column. The start is empty when the card was already there when first seen, or when nothing shows the moment.</summary>
/// <param name="EndIsKnown">False when the end is only the moment at which the next column was noticed.</param>
/// <param name="NoticedAt">Instead of the start, when a move without a date was noticed.</param>
public sealed record ColumnVisit(string Key, DateTimeOffset? Start, DateTimeOffset? End, bool EndIsKnown, DateTimeOffset? NoticedAt);

/// <param name="Now">Items in the column at this moment. A delivered item is often closed on GitHub and still waits for its release, so there closed items count too.</param>
/// <param name="Recent">Days in the column, of items that left it in the last six months.</param>
/// <param name="Sprints">The same per sprint, in the order of the sprints of the report.</param>
public sealed record ColumnTime(string Name, SprintStage Stage, int Now, Statistics Recent, IReadOnlyList<Statistics> Sprints);

/// <summary>A period to report on. An iteration of the board, or a fixed period when the board has none. To is not included.</summary>
/// <param name="IterationId">Empty for a fixed period.</param>
public sealed record SprintPeriod(long? IterationId, string Title, DateOnly FirstDay, DateOnly LastDay, DateTimeOffset From, DateTimeOffset To);

/// <summary>What happened to one item, from its status moves. Dates are empty when nothing shows the moment.</summary>
/// <param name="StartedAt">The first move into development.</param>
/// <param name="DeliveredAt">The last delivery. An item that went to Done without being delivered counts as delivered on that day.</param>
/// <param name="ReturnedAt">Moves back from delivered or done to development or the backlog.</param>
/// <param name="DevelopmentDays">Started until delivered. Empty when a step was skipped or a moment is not known.</param>
/// <param name="ReleaseDays">Delivered until done. Empty in the same cases.</param>
/// <param name="MovedAt">The last status move, or the first moment it was seen in its column when that is not known.</param>
/// <param name="WaitingSince">For an item that is delivered now, the moment of that delivery, or when it was first seen there.</param>
public sealed record SprintItem(FlowIssue Issue, string WorkType, string? Status, SprintStage Stage, DateTimeOffset? StartedAt, bool StartIsMinimum, DateTimeOffset? DeliveredAt, DateTimeOffset? DoneAt,
    IReadOnlyList<DateTimeOffset> ReturnedAt, bool SkippedDevelopment, bool SkippedDelivery, bool DeliveredInBulk, double? DevelopmentDays, double? ReleaseDays, DateTimeOffset? WaitingSince,
    IReadOnlyList<(DateTimeOffset Start, SprintStage Stage)> Stages, DateTimeOffset? MovedAt, bool MoveIsMinimum, bool IsBlocked, IReadOnlyList<ColumnVisit> Visits)
{
    /// <summary>Delivered at this moment or before it: the delivery, or when the application noticed one without a date.</summary>
    public DateTimeOffset? DeliveredBy { get; init; }
    /// <summary>The same for done.</summary>
    public DateTimeOffset? DoneBy { get; init; }

    /// <summary>It was found in another stage in this period, while nothing shows when it moved there.</summary>
    public bool HasUndatedMove(DateTimeOffset from, DateTimeOffset to) =>
        Enumerable.Range(1, Stages.Count - 1).Any(i => Visits[i].NoticedAt is { } at && at >= from && at < to && Stages[i].Stage != Stages[i - 1].Stage);

    /// <summary>All days in a column, over every visit. Empty when it was never there, or when the start or end of a visit is not known.</summary>
    public double? DaysIn(string key, DateTimeOffset now)
    {
        var visits = Visits.Where(v => v.Key == key).ToList();
        return visits.Count == 0 || visits.Any(v => v.Start is null || !v.EndIsKnown) ? null : visits.Sum(v => Math.Max(0, ((v.End ?? now) - v.Start!.Value).TotalDays));
    }

    /// <summary>When the item left a column for the last time. Empty while it is there, and when it never was.</summary>
    public DateTimeOffset? Left(string key) => Visits.Any(v => v.Key == key && v.End is null) ? null : Visits.Where(v => v.Key == key).Max(v => v.End);

    /// <summary>The card is on the board, not archived.</summary>
    public bool IsOnBoard => Issue.Cards.Any(c => c.IsOpen);
    /// <summary>On the board and not closed on GitHub.</summary>
    public bool IsOpen => Issue.State == WorkItemState.Open && IsOnBoard;

    /// <summary>The stage at a moment. Empty before the card was on the board.</summary>
    public SprintStage? StageAt(DateTimeOffset moment)
    {
        SprintStage? stage = null;
        foreach (var s in Stages) { if (s.Start > moment) break; stage = s.Stage; }
        return stage;
    }

    /// <summary>Started and not delivered at that moment. A closed issue is no longer worked on, whatever its column says.</summary>
    public bool InProgressAt(DateTimeOffset moment) => StageAt(moment) == SprintStage.Development && !(Issue.ClosedAt is { } closed && closed <= moment);
}

public enum ScopeState
{
    /// <summary>The sprint began before the application recorded iterations, or no synchronisation ran in the two days after its first day.</summary>
    NotRecorded,
    /// <summary>The first day is not over, or no synchronisation has run since.</summary>
    Pending,
    Recorded,
}

/// <summary>One stay of an item in an iteration, as the synchronisations saw it.</summary>
public sealed record PlannedStay(long WorkItemId, DateTimeOffset From, DateTimeOffset? Until);

/// <summary>What was in a sprint. At the start plus added minus removed is what is in it at the end, or now.</summary>
/// <param name="Added">Came in after the start, also when it left again.</param>
/// <param name="Removed">Was in the sprint at some moment, and not at the end.</param>
public sealed record SprintScope(ScopeState State, IReadOnlyList<long> AtStart, IReadOnlyList<long> Added, IReadOnlyList<long> Removed);

/// <summary>Every figure is a list of items, so that a click on it can show them.</summary>
/// <param name="InProgress">At the end of the sprint, or now while it runs.</param>
/// <param name="CarriedOver">The part of InProgress that started before this sprint.</param>
/// <param name="Planned">In this iteration on the board at some moment after it began. Empty for a fixed period.</param>
/// <param name="Unplanned">Delivered in this sprint without being planned in it.</param>
/// <param name="Scope">Empty for a fixed period.</param>
/// <param name="Undated">Found in another stage in this sprint, while nothing shows when they moved. They may have moved long before, so that move counts nowhere.</param>
/// <param name="WithinTarget">Share of the measured deliveries that took no longer than the suggested development SLE.</param>
public sealed record SprintFigures(SprintPeriod Period, bool IsRunning, IReadOnlyList<long> Started, IReadOnlyList<long> InProgress, IReadOnlyList<long> CarriedOver,
    IReadOnlyList<long> Delivered, IReadOnlyList<long> Done, IReadOnlyList<long> Returned, IReadOnlyList<long> Planned, IReadOnlyList<long> PlannedDelivered, IReadOnlyList<long> Unplanned,
    Statistics Development, Statistics Release, double? WithinTarget,
    IReadOnlyList<long> SkippedDevelopment, IReadOnlyList<long> SkippedDelivery, IReadOnlyList<long> InBulk,
    ScopeState? Scope, IReadOnlyList<long> ScopeAtStart, IReadOnlyList<long> ScopeAdded, IReadOnlyList<long> ScopeRemoved, IReadOnlyList<long> Undated);

/// <summary>"85% of the items take at most this many days", from past items.</summary>
/// <param name="Days">Whole days, rounded up. Empty with fewer than 20 items.</param>
/// <param name="Months">How far back the items go: six months, or twelve when six hold too few.</param>
public sealed record ServiceLevel(int? Days, double? Median, int Items, int Months);

/// <summary>The number of deliveries in the next sprint that past deliveries reach with this chance.</summary>
public sealed record Forecast(int Days, int AtLeast85, int AtLeast50, int BasedOnDays);

/// <summary>Items per stage at the end of a week. Done counts from the start of the chart.</summary>
public sealed record StageCount(DateOnly Week, int Development, int Delivered, int Done);

public sealed record SprintReport(IReadOnlyList<SprintFigures> Sprints, ServiceLevel DevelopmentTarget, ServiceLevel ReleaseTarget, Forecast? Forecast, IReadOnlyList<StageCount> Flow);

/// <summary>Decides which statuses come after development. A mapping can say so; otherwise the name and the order of the columns decide.</summary>
/// <param name="columns">The keys of the board's columns, in order.</param>
public sealed class DeliveredStatuses(IReadOnlyList<string> columns)
{
    private static readonly string[] Names = ["delivered", "ready for release", "ready to release", "external testing", "to be deployed", "to be released"];
    private readonly int delivered = columns.ToList().IndexOf("delivered");

    public bool Contains(string key, Mapping mapping) => mapping.Category == StatusCategory.Wip
        && (mapping.AfterDevelopment ?? (Names.Contains(key) || (delivered >= 0 && columns.ToList().IndexOf(key) > delivered)));
}

/// <summary>
/// Sprint figures for one board, as decided on 2026-12-28. Everything counts from status moves within the dates of the sprint, for every
/// issue on the board. The iteration field gives only the dates and what was planned.
/// </summary>
public static class SprintMetrics
{
    public const int TargetItems = 20;
    private const int Simulations = 10_000;

    /// <returns>Null when the item does not count: excluded, or with a status without a mapping.</returns>
    public static SprintItem? Evaluate(FlowIssue issue, Func<string, Mapping?> resolve, DeliveredStatuses delivered, FlowRules rules, bool excludeNotPlanned, ISet<(long Project, DateTimeOffset Moment)>? bulk = null)
    {
        if (excludeNotPlanned && FlowMetrics.IsClosedAsExcluded(issue)) return null;
        var card = issue.Cards.OrderByDescending(c => c.IsOpen).First();
        var steps = new List<(FlowPeriod Period, SprintStage Stage)>();
        var excluded = false;
        foreach (var p in card.Periods.OrderBy(p => p.StartedAt ?? DateTimeOffset.MinValue).ThenBy(p => p.EndedAt ?? DateTimeOffset.MaxValue))
        {
            if (StatusKeys.Name(p.Status) is not { } name) continue;
            if (resolve(name) is not { } mapping) return null;
            // A done card that is moved to a column such as "To archive" stays done. Any other excluded card is out.
            excluded = mapping.Category == StatusCategory.Excluded && (steps.Count == 0 || steps[^1].Stage != SprintStage.Done);
            if (mapping.Category == StatusCategory.Excluded) continue;
            steps.Add((p, mapping.Category switch
            {
                StatusCategory.Done => SprintStage.Done, StatusCategory.ToDo => SprintStage.Backlog, _ => delivered.Contains(StatusKeys.Of(name), mapping) ? SprintStage.Delivered : SprintStage.Development,
            }));
        }
        if (excluded || steps.Count == 0) return null;

        var last = steps.Count - 1;
        // The last stretch of delivered and done columns that lasts until now. The item was delivered where it began.
        int? deliveredIndex = null, doneIndex = null;
        for (var i = last; i >= 0 && steps[i].Stage >= SprintStage.Delivered; i--) deliveredIndex = i;
        for (var i = last; i >= 0 && steps[i].Stage == SprintStage.Done; i--) doneIndex = i;
        var startIndex = steps.FindIndex(s => s.Stage == SprintStage.Development);
        if (deliveredIndex is { } limit && startIndex > limit) startIndex = -1;

        DateTimeOffset? Known(int? i) => i is { } index and >= 0 ? FlowMetrics.KnownStart(steps[index].Period) : null;
        DateTimeOffset? started = Known(startIndex), deliveredAt = Known(deliveredIndex), doneAt = Known(doneIndex);
        DateTimeOffset? By(int? i) => Known(i) ?? (i is { } index && steps[index].Period is { StartIsUndated: true } noticed ? noticed.StartedAt : null);
        var skippedDevelopment = deliveredIndex is not null && startIndex < 0;
        var skippedDelivery = deliveredIndex is { } d && steps[d].Stage == SprintStage.Done;
        var returns = Enumerable.Range(1, last).Where(i => steps[i - 1].Stage >= SprintStage.Delivered && steps[i].Stage < SprintStage.Delivered).Select(i => Known(i)).OfType<DateTimeOffset>().ToList();
        var seen = startIndex >= 0 && started is null ? steps[startIndex].Period.StartedAt : null;
        return new(issue, rules.WorkType(issue), steps[last].Period.Status, steps[last].Stage, started ?? seen, seen is not null, deliveredAt, doneAt, returns, skippedDevelopment, skippedDelivery,
            deliveredAt is { } at && bulk is not null && bulk.Contains((card.ProjectId, at)),
            started is { } s && deliveredAt is { } e && !skippedDelivery ? Math.Max(0, (e - s).TotalDays) : null,
            deliveredAt is { } from && doneAt is { } to && !skippedDelivery ? Math.Max(0, (to - from).TotalDays) : null,
            steps[last].Stage == SprintStage.Delivered ? deliveredAt ?? steps[deliveredIndex!.Value].Period.StartedAt : null,
            [.. steps.Select(x => (x.Period.StartedAt ?? issue.CreatedAt, x.Stage))],
            steps[last].Period.StartedAt, Known(last) is null,
            rules.IsBlocked(issue) || resolve(StatusKeys.Name(steps[last].Period.Status)!)?.Activity == FlowActivity.Blocked,
            [.. steps.Select(x => new ColumnVisit(StatusKeys.Of(x.Period.Status!), FlowMetrics.KnownStart(x.Period), x.Period.EndedAt, !x.Period.EndIsUndated, x.Period.StartIsUndated ? x.Period.StartedAt : null))])
        { DeliveredBy = By(deliveredIndex), DoneBy = By(doneIndex) };
    }

    /// <param name="planned">Items per iteration.</param>
    /// <param name="scopes">Per iteration, from <see cref="Scope"/>.</param>
    public static SprintReport Report(IReadOnlyList<SprintItem> items, IReadOnlyList<SprintPeriod> periods, ILookup<long, long> planned, DateTimeOffset now, TimeZoneInfo zone, IReadOnlyDictionary<long, SprintScope>? scopes = null)
    {
        var development = DevelopmentTarget(items, now);
        var release = Target(items, i => i.ReleaseDays, i => i.DoneAt, now);
        // Items that do not count, such as excluded ones, are left out here too.
        var counted = items.Select(i => i.Issue.WorkItemId).ToHashSet();
        IReadOnlyList<long> Known(IReadOnlyList<long>? ids) => [.. (ids ?? []).Where(counted.Contains)];
        var sprints = periods.Where(p => p.From <= now).Select(p =>
        {
            // A sprint that still runs is counted until now.
            var end = p.To < now ? p.To : now;
            bool In(DateTimeOffset? at) => at >= p.From && at < p.To;
            var started = items.Where(i => !i.StartIsMinimum && In(i.StartedAt)).ToList();
            var progress = items.Where(i => i.InProgressAt(end)).ToList();
            var delivered = items.Where(i => In(i.DeliveredAt)).ToList();
            var done = items.Where(i => In(i.DoneAt)).ToList();
            var inSprint = p.IterationId is { } id ? planned[id].ToHashSet() : [];
            var scope = p.IterationId is { } iteration ? scopes?.GetValueOrDefault(iteration) : null;
            var days = delivered.Select(i => i.DevelopmentDays).OfType<double>().ToList();
            return new SprintFigures(p, p.To > now, Ids(started), Ids(progress), Ids(progress.Where(i => i.StartIsMinimum || i.StartedAt < p.From)), Ids(delivered), Ids(done),
                Ids(items.Where(i => i.ReturnedAt.Any(r => In(r)))), Ids(items.Where(i => inSprint.Contains(i.Issue.WorkItemId))),
                Ids(items.Where(i => inSprint.Contains(i.Issue.WorkItemId) && i.DeliveredBy < p.To)), p.IterationId is null ? [] : Ids(delivered.Where(i => !inSprint.Contains(i.Issue.WorkItemId))),
                Statistics.Of(days), Statistics.Of(done.Select(i => i.ReleaseDays).OfType<double>()),
                development.Days is { } target && days.Count > 0 ? (double)days.Count(d => d <= target) / days.Count : null,
                Ids(delivered.Where(i => i.SkippedDevelopment)), Ids(delivered.Where(i => i.SkippedDelivery)), Ids(delivered.Where(i => i.DeliveredInBulk)),
                scope?.State, Known(scope?.AtStart), Known(scope?.Added), Known(scope?.Removed), Ids(items.Where(i => i.HasUndatedMove(p.From, p.To))));
        }).ToList();

        var length = periods.Count == 0 ? 14 : periods[^1].LastDay.DayNumber - periods[^1].FirstDay.DayNumber + 1;
        return new(sprints, development, release, Predict(items, length, now, zone), Flow(items, now, zone));
    }

    /// <summary>
    /// How the content of a sprint changed. The start is the first synchronisation after the first day, so that planning on that day is no
    /// change. A later one than two days says too little about the start.
    /// </summary>
    public static SprintScope Scope(SprintPeriod period, IEnumerable<PlannedStay> stays, DateTimeOffset? fixedAt, DateTimeOffset now, TimeZoneInfo zone)
    {
        var firstDayEnds = FlowMetrics.StartOf(period.FirstDay.AddDays(1), zone);
        var latest = firstDayEnds.AddDays(2);
        if (fixedAt is not { } start || start < firstDayEnds) return new(now < latest ? ScopeState.Pending : ScopeState.NotRecorded, [], [], []);
        if (start >= latest) return new(ScopeState.NotRecorded, [], [], []);
        var end = period.To < now ? period.To : now;
        // Moves seen after the end, such as unfinished work that goes to the next sprint, are no change of this one.
        var all = stays.Where(s => s.From < end && !(s.Until <= start)).ToList();
        var atStart = all.Where(s => s.From <= start).Select(s => s.WorkItemId).ToHashSet();
        var atEnd = all.Where(s => !(s.Until < end)).Select(s => s.WorkItemId).ToHashSet();
        var ever = all.Select(s => s.WorkItemId).ToHashSet();
        return new(ScopeState.Recorded, [.. atStart], [.. ever.Except(atStart)], [.. ever.Except(atEnd)]);
    }

    /// <summary>
    /// Why an item needs attention now. Only open work: started and not delivered. A delivered item is listed when it is blocked; otherwise
    /// waiting for a release is not something the team can act on per item, and the release queue shows it.
    /// </summary>
    /// <param name="targetDays">The suggested SLE for development.</param>
    public static IReadOnlyList<AttentionReason> Attention(SprintItem item, int? targetDays, int stalledDays, DateTimeOffset now)
    {
        if (!item.IsOpen || item.Stage is not (SprintStage.Development or SprintStage.Delivered)) return [];
        var reasons = new List<AttentionReason>();
        if (item.IsBlocked) reasons.Add(AttentionReason.Blocked);
        if (item.Stage != SprintStage.Development) return reasons;
        if (targetDays is { } days && (now - item.StartedAt)?.TotalDays > days) reasons.Add(AttentionReason.PastTarget);
        if ((now - item.MovedAt)?.TotalDays >= stalledDays) reasons.Add(AttentionReason.Stalled);
        return reasons;
    }

    /// <summary>How long items stay in each column of the board. An item counts when it leaves the column, with all its visits together.</summary>
    /// <param name="columns">The columns to report, in order. Done is left out by the caller: items stay there.</param>
    public static IReadOnlyList<ColumnTime> Columns(IReadOnlyList<SprintItem> items, IReadOnlyList<(string Name, SprintStage Stage)> columns, IReadOnlyList<SprintPeriod> periods, DateTimeOffset now) =>
        [.. columns.Select(c =>
        {
            var key = StatusKeys.Of(c.Name);
            var left = items.Select(i => (At: i.Left(key), Days: i.DaysIn(key, now))).Where(x => x.At is not null && x.Days is not null).ToList();
            Statistics Between(DateTimeOffset from, DateTimeOffset to) => Statistics.Of(left.Where(x => x.At >= from && x.At < to).Select(x => x.Days!.Value));
            return new ColumnTime(c.Name, c.Stage, items.Count(i => (c.Stage == SprintStage.Delivered ? i.IsOnBoard : i.IsOpen) && i.Status is { } s && StatusKeys.Of(s) == key), Between(now.AddMonths(-6), now), [.. periods.Select(p => Between(p.From, p.To))]);
        })];

    private static IReadOnlyList<long> Ids(IEnumerable<SprintItem> items) => [.. items.Select(i => i.Issue.WorkItemId)];

    /// <summary>The suggested SLE for development.</summary>
    public static ServiceLevel DevelopmentTarget(IReadOnlyList<SprintItem> items, DateTimeOffset now) => Target(items, i => i.DevelopmentDays, i => i.DeliveredAt, now);

    /// <summary>The 85th percentile of six months, or of a year when six months hold fewer than 20 items.</summary>
    private static ServiceLevel Target(IReadOnlyList<SprintItem> items, Func<SprintItem, double?> days, Func<SprintItem, DateTimeOffset?> at, DateTimeOffset now)
    {
        List<double> Since(int months) => [.. items.Where(i => at(i) >= now.AddMonths(-months)).Select(days).OfType<double>()];
        var months = 6;
        var values = Since(months);
        if (values.Count < TargetItems) values = Since(months = 12);
        var statistics = Statistics.Of(values);
        // An SLE of zero days says nothing, so one day is the least.
        return new(statistics.P85 is { } p ? Math.Max(1, (int)Math.Ceiling(p)) : null, statistics.Median, values.Count, months);
    }

    /// <summary>
    /// Draws random past days until the next sprint is full, ten thousand times. Needs no estimates. The seed is fixed, so the same data
    /// gives the same answer. Bulk changes are left out: they clean up a board and say nothing about pace.
    /// </summary>
    private static Forecast? Predict(IReadOnlyList<SprintItem> items, int length, DateTimeOffset now, TimeZoneInfo zone)
    {
        DateOnly Day(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);
        var today = Day(now);
        var first = Day(now.AddMonths(-6));
        var perDay = items.Where(i => i.DeliveredAt is not null && !i.DeliveredInBulk).Select(i => Day(i.DeliveredAt!.Value)).Where(d => d >= first && d < today).CountBy(d => d).ToDictionary();
        if (perDay.Values.Sum() < TargetItems) return null;
        var history = Enumerable.Range(0, today.DayNumber - first.DayNumber).Select(n => perDay.GetValueOrDefault(first.AddDays(n))).ToArray();
        var random = new Random(20261228);
        var totals = new int[Simulations];
        for (var run = 0; run < Simulations; run++)
            for (var day = 0; day < length; day++) totals[run] += history[random.Next(history.Length)];
        Array.Sort(totals);
        return new(length, totals[(int)(Simulations * 0.15)], totals[Simulations / 2], history.Length);
    }

    private static List<StageCount> Flow(IReadOnlyList<SprintItem> items, DateTimeOffset now, TimeZoneInfo zone)
    {
        var first = FlowMetrics.WeekOf(now, zone).AddDays(-7 * 25);
        var begin = FlowMetrics.StartOf(first, zone);
        // Done at an unknown moment is no work of these weeks either.
        var doneBefore = items.Where(i => i.StageAt(begin) == SprintStage.Done || (i.DoneAt is null && i.DoneBy is not null)).Select(i => i.Issue.WorkItemId).ToHashSet();
        return [.. Enumerable.Range(0, 26).Select(n =>
        {
            var week = first.AddDays(7 * n);
            var end = FlowMetrics.StartOf(week.AddDays(7), zone);
            var moment = end < now ? end : now;
            var stages = items.Select(i => (i, Stage: i.StageAt(moment))).ToList();
            return new StageCount(week, items.Count(i => i.InProgressAt(moment)), stages.Count(x => x.Stage == SprintStage.Delivered), stages.Count(x => x.Stage == SprintStage.Done && !doneBefore.Contains(x.i.Issue.WorkItemId)));
        })];
    }

    /// <summary>Periods of two weeks from a Monday, for a board without iterations. They do not shift from one day to the next.</summary>
    public static IReadOnlyList<SprintPeriod> FixedPeriods(DateTimeOffset now, TimeZoneInfo zone, int count)
    {
        var monday = FlowMetrics.WeekOf(now, zone);
        // 1 January 2024 was a Monday.
        var current = monday.AddDays(-((monday.DayNumber - new DateOnly(2024, 1, 1).DayNumber) % 14));
        return [.. Enumerable.Range(0, count).Select(n => current.AddDays(-14 * (count - 1 - n))).Select(d => Period(null, "", d, 14, zone))];
    }

    public static SprintPeriod Period(long? iterationId, string title, DateOnly first, int days, TimeZoneInfo zone) =>
        new(iterationId, title, first, first.AddDays(days - 1), FlowMetrics.StartOf(first, zone), FlowMetrics.StartOf(first.AddDays(days), zone));
}
