namespace Portfolio.Domain;

/// <summary>Where a card is in the way from idea to release, for the sprint report.</summary>
public enum SprintStage { Backlog, Development, Delivered, Done }

/// <summary>A period to report on. An iteration of the board, or a fixed period when the board has none. To is not included.</summary>
/// <param name="IterationId">Empty for a fixed period.</param>
public sealed record SprintPeriod(long? IterationId, string Title, DateOnly FirstDay, DateOnly LastDay, DateTimeOffset From, DateTimeOffset To);

/// <summary>What happened to one item, from its status moves. Dates are empty when nothing shows the moment.</summary>
/// <param name="StartedAt">The first move into development.</param>
/// <param name="DeliveredAt">The last delivery. An item that went to Done without being delivered counts as delivered on that day.</param>
/// <param name="ReturnedAt">Moves back from delivered or done to development or the backlog.</param>
/// <param name="DevelopmentDays">Started until delivered. Empty when a step was skipped or a moment is not known.</param>
/// <param name="ReleaseDays">Delivered until done. Empty in the same cases.</param>
/// <param name="WaitingSince">For an item that is delivered now, the moment of that delivery, or when it was first seen there.</param>
public sealed record SprintItem(FlowIssue Issue, string WorkType, string? Status, SprintStage Stage, DateTimeOffset? StartedAt, bool StartIsMinimum, DateTimeOffset? DeliveredAt, DateTimeOffset? DoneAt,
    IReadOnlyList<DateTimeOffset> ReturnedAt, bool SkippedDevelopment, bool SkippedDelivery, bool DeliveredInBulk, double? DevelopmentDays, double? ReleaseDays, DateTimeOffset? WaitingSince,
    IReadOnlyList<(DateTimeOffset Start, SprintStage Stage)> Stages)
{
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

/// <summary>Every figure is a list of items, so that a click on it can show them.</summary>
/// <param name="InProgress">At the end of the sprint, or now while it runs.</param>
/// <param name="CarriedOver">The part of InProgress that started before this sprint.</param>
/// <param name="Planned">In this iteration on the board at some moment after it began. Empty for a fixed period.</param>
/// <param name="Unplanned">Delivered in this sprint without being planned in it.</param>
/// <param name="WithinTarget">Share of the measured deliveries that took no longer than the suggested development SLE.</param>
public sealed record SprintFigures(SprintPeriod Period, bool IsRunning, IReadOnlyList<long> Started, IReadOnlyList<long> InProgress, IReadOnlyList<long> CarriedOver,
    IReadOnlyList<long> Delivered, IReadOnlyList<long> Done, IReadOnlyList<long> Returned, IReadOnlyList<long> Planned, IReadOnlyList<long> PlannedDelivered, IReadOnlyList<long> Unplanned,
    Statistics Development, Statistics Release, double? WithinTarget,
    IReadOnlyList<long> SkippedDevelopment, IReadOnlyList<long> SkippedDelivery, IReadOnlyList<long> InBulk);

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
        var skippedDevelopment = deliveredIndex is not null && startIndex < 0;
        var skippedDelivery = deliveredIndex is { } d && steps[d].Stage == SprintStage.Done;
        var returns = Enumerable.Range(1, last).Where(i => steps[i - 1].Stage >= SprintStage.Delivered && steps[i].Stage < SprintStage.Delivered).Select(i => Known(i)).OfType<DateTimeOffset>().ToList();
        var seen = startIndex >= 0 && started is null ? steps[startIndex].Period.StartedAt : null;
        return new(issue, rules.WorkType(issue), steps[last].Period.Status, steps[last].Stage, started ?? seen, seen is not null, deliveredAt, doneAt, returns, skippedDevelopment, skippedDelivery,
            deliveredAt is { } at && bulk is not null && bulk.Contains((card.ProjectId, at)),
            started is { } s && deliveredAt is { } e && !skippedDelivery ? Math.Max(0, (e - s).TotalDays) : null,
            deliveredAt is { } from && doneAt is { } to && !skippedDelivery ? Math.Max(0, (to - from).TotalDays) : null,
            steps[last].Stage == SprintStage.Delivered ? deliveredAt ?? steps[deliveredIndex!.Value].Period.StartedAt : null,
            [.. steps.Select(x => (x.Period.StartedAt ?? issue.CreatedAt, x.Stage))]);
    }

    /// <param name="planned">Items per iteration.</param>
    public static SprintReport Report(IReadOnlyList<SprintItem> items, IReadOnlyList<SprintPeriod> periods, ILookup<long, long> planned, DateTimeOffset now, TimeZoneInfo zone)
    {
        var development = Target(items, i => i.DevelopmentDays, i => i.DeliveredAt, now);
        var release = Target(items, i => i.ReleaseDays, i => i.DoneAt, now);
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
            var days = delivered.Select(i => i.DevelopmentDays).OfType<double>().ToList();
            return new SprintFigures(p, p.To > now, Ids(started), Ids(progress), Ids(progress.Where(i => i.StartIsMinimum || i.StartedAt < p.From)), Ids(delivered), Ids(done),
                Ids(items.Where(i => i.ReturnedAt.Any(r => In(r)))), Ids(items.Where(i => inSprint.Contains(i.Issue.WorkItemId))),
                Ids(items.Where(i => inSprint.Contains(i.Issue.WorkItemId) && i.DeliveredAt < p.To)), p.IterationId is null ? [] : Ids(delivered.Where(i => !inSprint.Contains(i.Issue.WorkItemId))),
                Statistics.Of(days), Statistics.Of(done.Select(i => i.ReleaseDays).OfType<double>()),
                development.Days is { } target && days.Count > 0 ? (double)days.Count(d => d <= target) / days.Count : null,
                Ids(delivered.Where(i => i.SkippedDevelopment)), Ids(delivered.Where(i => i.SkippedDelivery)), Ids(delivered.Where(i => i.DeliveredInBulk)));
        }).ToList();

        var length = periods.Count == 0 ? 14 : periods[^1].LastDay.DayNumber - periods[^1].FirstDay.DayNumber + 1;
        return new(sprints, development, release, Predict(items, length, now, zone), Flow(items, now, zone));
    }

    private static IReadOnlyList<long> Ids(IEnumerable<SprintItem> items) => [.. items.Select(i => i.Issue.WorkItemId)];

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
        var doneBefore = items.Where(i => i.StageAt(begin) == SprintStage.Done).Select(i => i.Issue.WorkItemId).ToHashSet();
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
