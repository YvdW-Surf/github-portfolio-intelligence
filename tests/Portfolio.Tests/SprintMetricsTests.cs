using Portfolio.Domain;

namespace Portfolio.Tests;

/// <summary>The rules of docs/METRICS.md section 8, with fixed examples and known answers.</summary>
public class SprintMetricsTests
{
    private static readonly TimeZoneInfo Amsterdam = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");
    /// <summary>Monday 2 November 2026, 10:00 in Amsterdam. Sprint 1 begins that day, sprint 2 two weeks later.</summary>
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly SprintPeriod One = SprintMetrics.Period(1, "Sprint 1", new(2026, 11, 2), 14, Amsterdam), Two = SprintMetrics.Period(2, "Sprint 2", new(2026, 11, 16), 14, Amsterdam);
    private static readonly DateTimeOffset Now = T0.AddDays(20);
    private static readonly DeliveredStatuses Columns = new(["new", "backlog", "in progress", "to be deployed", "delivered", "in review", "done"]);

    private static readonly Dictionary<string, Mapping> Map = new()
    {
        ["backlog"] = new(StatusCategory.ToDo, null), ["in progress"] = new(StatusCategory.Wip, FlowActivity.Active), ["in review"] = new(StatusCategory.Wip, FlowActivity.Active),
        ["delivered"] = new(StatusCategory.Wip, FlowActivity.Waiting), ["to be deployed"] = new(StatusCategory.Wip, FlowActivity.Waiting), ["ready for release"] = new(StatusCategory.Wip, FlowActivity.Waiting),
        ["done"] = new(StatusCategory.Done, null), ["to archive"] = new(StatusCategory.Excluded, null),
    };

    private static SprintItem? Item(long id, params (string Status, double Day)[] steps) => Item(id, null, false, steps);
    private static SprintItem? Item(long id, double? closedDay, bool firstEstimated, params (string Status, double Day)[] steps)
    {
        var periods = steps.Select((s, i) => new FlowPeriod(s.Status, T0.AddDays(s.Day), i + 1 < steps.Length ? T0.AddDays(steps[i + 1].Day) : null, !(firstEstimated && i == 0),
            firstEstimated && i == 0 ? DataQuality.Estimated : DataQuality.GitHubHistory)).ToList();
        var closed = closedDay is { } d ? T0.AddDays(d) : (DateTimeOffset?)null;
        var issue = new FlowIssue(id, "Work", null, "acme/api", T0.AddDays(-100), false, closed is null ? WorkItemState.Open : WorkItemState.Closed, closed, null, null, [], [new FlowCard(id, 1, 1, true, periods)]);
        return SprintMetrics.Evaluate(issue, s => Map.GetValueOrDefault(StatusKeys.Of(s)), Columns, FlowRules.None, true);
    }

    private static SprintReport Report(IEnumerable<SprintItem?> items, params (long Iteration, long Item)[] planned) =>
        SprintMetrics.Report([.. items.OfType<SprintItem>()], [One, Two], planned.ToLookup(p => p.Iteration, p => p.Item), Now, Amsterdam);

    [Fact]
    public void Items_count_in_the_sprint_in_which_they_moved()
    {
        var report = Report([
            Item(1, ("Backlog", -5), ("In progress", 1), ("Delivered", 4), ("Done", 16)),   // Started and delivered in sprint 1, done in 2.
            Item(2, ("In progress", -3), ("Delivered", 15)),                                // Carried into sprint 1, delivered in 2.
            Item(3, ("In progress", 10)),                                                   // Still in progress.
            Item(4, 12, false, ("In progress", 2)),                                         // Closed on GitHub in sprint 1: nobody works on it.
        ]);
        var (one, two) = (report.Sprints[0], report.Sprints[1]);
        Assert.Equal((false, true), (one.IsRunning, two.IsRunning));
        Assert.Equal([1, 3, 4], one.Started);
        Assert.Equal([2, 3], one.InProgress);
        Assert.Equal([2], one.CarriedOver);
        Assert.Equal([1], one.Delivered);
        Assert.Empty(one.Done);
        Assert.Equal(([], [3L], [3L]), (two.Started.ToArray(), two.InProgress.ToArray(), two.CarriedOver.ToArray()), Same);
        Assert.Equal([2], two.Delivered);
        Assert.Equal([1], two.Done);
    }

    private static readonly IEqualityComparer<(long[], long[], long[])> Same = EqualityComparer<(long[], long[], long[])>.Create((a, b) => a.Item1.SequenceEqual(b.Item1) && a.Item2.SequenceEqual(b.Item2) && a.Item3.SequenceEqual(b.Item3));

    [Fact]
    public void A_sprint_runs_from_the_first_to_the_last_day_in_local_time()
    {
        Assert.Equal(new DateOnly(2026, 11, 15), One.LastDay);
        Assert.Equal(One.To, Two.From);
        // 23:30 on the last day and 00:30 on the first day of the next, in Amsterdam.
        var report = Report([Item(1, ("In progress", 13 + 13.5 / 24)), Item(2, ("In progress", 13 + 14.5 / 24))]);
        Assert.Equal(([1L], [2L]), (report.Sprints[0].Started.ToArray(), report.Sprints[1].Started.ToArray()), EqualityComparer<(long[], long[])>.Create((a, b) => a.Item1.SequenceEqual(b.Item1) && a.Item2.SequenceEqual(b.Item2)));
    }

    [Fact]
    public void Lead_times_need_both_moments_and_skipped_steps_are_named()
    {
        var whole = Item(1, ("In progress", 0), ("Delivered", 3), ("Ready for release", 5), ("Done", 10))!;
        Assert.Equal((3.0, 7.0), (whole.DevelopmentDays, whole.ReleaseDays));
        // Never in development: delivered, but no development time. The release time is known.
        var straight = Item(2, ("Backlog", 0), ("Delivered", 3), ("Done", 10))!;
        Assert.Equal((null, 7.0, true, false), (straight.DevelopmentDays, straight.ReleaseDays, straight.SkippedDevelopment, straight.SkippedDelivery));
        // Never delivered: counts as both on that day, and in neither time.
        var skipped = Item(3, ("In progress", 0), ("Done", 10))!;
        Assert.Equal((T0.AddDays(10), T0.AddDays(10), null, null, true), (skipped.DeliveredAt, skipped.DoneAt, skipped.DevelopmentDays, skipped.ReleaseDays, skipped.SkippedDelivery));
        // First seen in development: the start is not known, so there is no time and no "started" in a sprint.
        var seen = Item(4, null, true, ("In progress", 1), ("Delivered", 3))!;
        Assert.Equal((null, true), (seen.DevelopmentDays, seen.StartIsMinimum));
        Assert.Empty(Report([seen]).Sprints[0].Started);
    }

    [Fact]
    public void The_last_delivery_counts_and_a_return_is_rework()
    {
        var item = Item(1, ("In progress", 0), ("Delivered", 3), ("In progress", 5), ("Delivered", 16))!;
        Assert.Equal((16.0, T0.AddDays(16)), (item.DevelopmentDays, item.DeliveredAt));
        var report = Report([item]);
        Assert.Empty(report.Sprints[0].Delivered);
        Assert.Equal([1], report.Sprints[0].Returned);
        Assert.Equal([1], report.Sprints[0].InProgress);
        Assert.Equal([1], report.Sprints[1].Delivered);
    }

    [Fact]
    public void Columns_right_of_delivered_and_known_names_come_after_development_unless_a_mapping_says_otherwise()
    {
        var active = new Mapping(StatusCategory.Wip, FlowActivity.Active);
        Assert.True(Columns.Contains("in review", active));
        Assert.False(new DeliveredStatuses(["in review", "delivered"]).Contains("in review", active));
        Assert.False(new DeliveredStatuses(["in progress", "done"]).Contains("in progress", active));
        Assert.True(Columns.Contains("to be deployed", active));
        Assert.False(Columns.Contains("to be deployed", active with { AfterDevelopment = false }));
        Assert.True(Columns.Contains("in progress", active with { AfterDevelopment = true }));
        Assert.False(Columns.Contains("done", new(StatusCategory.Done, null)));
        // So a review after delivery is no rework.
        Assert.Empty(Item(1, ("In progress", 0), ("Delivered", 3), ("In review", 5), ("Done", 9))!.ReturnedAt);
    }

    [Fact]
    public void Archiving_keeps_a_done_item_and_other_excluded_or_unmapped_items_do_not_count()
    {
        Assert.Equal((SprintStage.Done, T0.AddDays(3)), (Item(1, ("In progress", 0), ("Done", 3), ("To archive", 5))!.Stage, Item(1, ("In progress", 0), ("Done", 3), ("To archive", 5))!.DoneAt!.Value));
        Assert.Null(Item(2, ("In progress", 0), ("To archive", 5)));
        Assert.Null(Item(3, ("In progress", 0), ("Somewhere", 5)));
    }

    [Fact]
    public void Planned_work_is_compared_with_what_was_delivered()
    {
        var sprint = Report([Item(1, ("In progress", 1), ("Delivered", 4)), Item(2, ("In progress", 1)), Item(3, ("In progress", 1), ("Delivered", 5))], (1, 1), (1, 2)).Sprints[0];
        Assert.Equal([1, 2], sprint.Planned);
        Assert.Equal([1], sprint.PlannedDelivered);
        Assert.Equal([3], sprint.Unplanned);
    }

    [Fact]
    public void The_target_and_forecast_need_twenty_items_and_repeat_exactly()
    {
        SprintItem?[] Deliveries(int count) => [.. Enumerable.Range(1, count).Select(n => Item(n, ("In progress", 10 - n), ("Delivered", 10)))];
        var few = Report(Deliveries(19));
        Assert.Equal((null, null, 19, 12), (few.DevelopmentTarget.Days, few.Forecast, few.DevelopmentTarget.Items, few.DevelopmentTarget.Months));
        var enough = Report(Deliveries(20));
        // 1 to 20 days: the 85th percentile is 17.15, so 18 whole days.
        Assert.Equal((18, 6), (enough.DevelopmentTarget.Days!.Value, enough.DevelopmentTarget.Months));
        Assert.Equal(18 / 20.0, enough.Sprints[0].WithinTarget);
        Assert.Equal(enough.Forecast, Report(Deliveries(20)).Forecast);
        // All of them on one day: most fortnights hold none, and the forecast says so.
        Assert.Equal(0, enough.Forecast!.AtLeast85);
        var steady = Report(Enumerable.Range(1, 200).Select(n => Item(n, ("In progress", 19 - n - 1), ("Delivered", 19 - n))));
        Assert.InRange(steady.Forecast!.AtLeast50, 13, 14);
    }

    [Fact]
    public void Fixed_periods_follow_each_other_and_hold_today()
    {
        var periods = SprintMetrics.FixedPeriods(Now, Amsterdam, 5);
        Assert.All(periods.Zip(periods.Skip(1)), p => Assert.Equal(p.First.To, p.Second.From));
        Assert.True(periods[^1].From <= Now && Now < periods[^1].To);
        Assert.All(periods, p => Assert.Equal(DayOfWeek.Monday, p.FirstDay.DayOfWeek));
        Assert.Equal(periods[^1].FirstDay, SprintMetrics.FixedPeriods(periods[^1].To.AddMinutes(-1), Amsterdam, 1)[0].FirstDay);
    }

    [Fact]
    public void The_flow_diagram_counts_every_item_in_one_stage()
    {
        var flow = Report([Item(1, ("In progress", 0), ("Delivered", 3), ("Done", 16)), Item(2, ("In progress", 1)), Item(3, ("Done", -400))]).Flow;
        Assert.Equal(26, flow.Count);
        Assert.Equal((1, 1, 0), (flow[^3].Development, flow[^3].Delivered, flow[^3].Done));
        Assert.Equal((1, 0, 1), (flow[^1].Development, flow[^1].Delivered, flow[^1].Done));
    }

    private static SprintItem Blocked(SprintItem item) => item with { IsBlocked = true };

    [Fact]
    public void Open_work_needs_attention_when_it_is_blocked_past_the_target_or_does_not_move()
    {
        // Now is day 20.
        IReadOnlyList<AttentionReason> Why(SprintItem item) => SprintMetrics.Attention(item, 9, 7, Now);
        Assert.Empty(Why(Item(1, ("In progress", 14))!));
        Assert.Equal([AttentionReason.Stalled], Why(Item(1, ("In progress", 13))!));
        Assert.Equal([AttentionReason.PastTarget], Why(Item(1, ("In progress", 2), ("Backlog", 3), ("In progress", 15))!));
        Assert.Equal([AttentionReason.Blocked, AttentionReason.PastTarget, AttentionReason.Stalled], Why(Blocked(Item(1, ("In progress", 2))!)));
        // Without an SLE, only the other reasons remain. A start that is not known counts from the first sighting.
        Assert.Equal([AttentionReason.Stalled], SprintMetrics.Attention(Item(1, null, true, ("In progress", 2))!, null, 7, Now));
        // Waiting for a release is not listed, unless it is blocked. Closed, done and not started items are never listed.
        Assert.Empty(Why(Item(1, ("In progress", 0), ("Delivered", 1))!));
        Assert.Equal([AttentionReason.Blocked], Why(Blocked(Item(1, ("In progress", 0), ("Delivered", 1))!)));
        Assert.Empty(Why(Blocked(Item(1, 12, false, ("In progress", 2))!)));
        Assert.Empty(Why(Blocked(Item(1, ("In progress", 0), ("Done", 1))!)));
        Assert.Empty(Why(Blocked(Item(1, ("Backlog", 0))!)));
        var archived = Item(1, ("In progress", 2))!;
        Assert.Empty(Why(archived with { Issue = archived.Issue with { Cards = [archived.Issue.Cards[0] with { IsOpen = false }] } }));
    }

    [Fact]
    public void Time_per_column_adds_all_visits_and_counts_when_the_item_leaves()
    {
        SprintItem[] items =
        [
            .. Enumerable.Range(1, 5).Select(n => Item(n, ("In progress", 0), ("Delivered", n), ("Done", 18))!),    // 1 to 5 days, left in sprint 1.
            Item(6, ("In progress", 0), ("Backlog", 2), ("In progress", 4), ("Delivered", 16))!,                    // 2 + 12 days, left in sprint 2.
            Item(7, ("In progress", 1))!,                                                                           // Still there.
            Item(8, null, true, ("In progress", 1), ("Delivered", 3))!,                                             // The start is not known.
        ];
        var times = SprintMetrics.Columns(items, [("In Progress", SprintStage.Development), ("Delivered", SprintStage.Delivered)], [One, Two], Now);
        Assert.Equal((1, 6, 3.5), (times[0].Now, times[0].Recent.Count, times[0].Recent.Median!.Value));
        Assert.Equal((5, 3.0), (times[0].Sprints[0].Count, times[0].Sprints[0].Median!.Value));
        Assert.Equal((1, null), (times[0].Sprints[1].Count, times[0].Sprints[1].Median));
        Assert.Equal((2, 0, 5), (times[1].Now, times[1].Sprints[0].Count, times[1].Sprints[1].Count));
        // Delivered and closed on GitHub still waits for its release; closed while in progress does not count as work.
        Assert.Equal(1, SprintMetrics.Columns([Item(1, 5, false, ("In progress", 1), ("Delivered", 4))!], [("Delivered", SprintStage.Delivered)], [], Now)[0].Now);
        Assert.Equal(0, SprintMetrics.Columns([Item(1, 5, false, ("In progress", 1))!], [("In progress", SprintStage.Development)], [], Now)[0].Now);
        Assert.Equal(14.0, items[5].DaysIn("in progress", Now));
        Assert.Null(items[5].DaysIn("in review", Now));
        Assert.Null(items[7].DaysIn("in progress", Now));
    }

    [Fact]
    public void Scope_compares_the_first_synchronisation_after_day_one_with_the_end()
    {
        // Sprint 1 is day 0 to 14. The start is fixed on day 1 at 09:00.
        static PlannedStay Stay(long item, double from, double? until = null) => new(item, T0.AddDays(from), until is { } u ? T0.AddDays(u) : null);
        SprintScope Of(DateTimeOffset now, params PlannedStay[] stays) => SprintMetrics.Scope(One, stays, T0.AddDays(1), now, Amsterdam);
        var scope = Of(Now,
            Stay(1, -3),                    // There all along.
            Stay(2, 1),                     // Seen at the moment the start is fixed: planning on day one is no change.
            Stay(3, -3, 1),                 // Taken out on day one.
            Stay(4, -3, 5),                 // Removed.
            Stay(5, 6),                     // Added.
            Stay(6, 6, 8),                  // Added and removed.
            Stay(7, -3, 5), Stay(7, 7),     // Out and back in.
            Stay(8, -3, 15),                // Moved on after the end.
            Stay(9, 15));                   // Put in after the end.
        Assert.Equal(ScopeState.Recorded, scope.State);
        Assert.Equal([1, 2, 4, 7, 8], scope.AtStart.Order());
        Assert.Equal([5, 6], scope.Added.Order());
        Assert.Equal([4, 6], scope.Removed.Order());
        // While the sprint runs, the present is the end.
        Assert.Empty(Of(T0.AddDays(4), Stay(4, -3)).Removed);
    }

    [Fact]
    public void Scope_is_not_recorded_when_the_start_was_seen_too_late()
    {
        ScopeState At(double? fixedDay, double nowDay) => SprintMetrics.Scope(One, [], fixedDay is { } d ? T0.AddDays(d) : null, T0.AddDays(nowDay), Amsterdam).State;
        Assert.Equal(ScopeState.Pending, At(null, 0.2));
        Assert.Equal(ScopeState.Pending, At(null, 2));
        Assert.Equal(ScopeState.NotRecorded, At(null, 3));
        Assert.Equal(ScopeState.Recorded, At(2, 3));
        Assert.Equal(ScopeState.NotRecorded, At(3, 4));
        // The sprint was moved to a later date after its start was fixed.
        Assert.Equal(ScopeState.Pending, At(-1, 1));
    }

    [Fact]
    public void A_move_without_a_date_is_in_no_sprint_and_gives_no_lead_time()
    {
        SprintItem Found(long id, int step, params (string Status, double Day)[] steps) =>
            SprintMetrics.Evaluate(WeeklyChangesTests.Undated(Item(id, steps)!.Issue, step), s => Map.GetValueOrDefault(StatusKeys.Of(s)), Columns, FlowRules.None, true)!;
        var (done, delivered, started) = (Found(1, 2, ("In progress", 1), ("Delivered", 3), ("Done", 5)), Found(2, 1, ("In progress", 1), ("Delivered", 3)), Found(3, 1, ("Backlog", 1), ("In progress", 3)));
        var report = Report([done, delivered, started], (1, 2));
        var one = report.Sprints[0];
        Assert.Equal([1, 2], one.Started);
        Assert.Equal([1], one.Delivered);
        Assert.Empty(one.Done);
        Assert.Equal([1, 2, 3], one.Undated);
        Assert.Empty(report.Sprints[1].Undated);
        // It was delivered before the sprint ended, whatever the day.
        Assert.Equal([2], one.PlannedDelivered);
        Assert.Equal((2.0, null, null, T0.AddDays(5)), (done.DevelopmentDays, done.ReleaseDays, done.DoneAt, done.DoneBy));
        Assert.Equal((null, null, T0.AddDays(3), T0.AddDays(3)), (delivered.DevelopmentDays, delivered.DeliveredAt, delivered.WaitingSince, delivered.DeliveredBy));
        Assert.Equal((true, T0.AddDays(3)), (started.StartIsMinimum, started.StartedAt));
        // The stay that ended with it has no known length. The one before does.
        Assert.Equal((2.0, null), (done.DaysIn("in progress", Now), done.DaysIn("delivered", Now)));
        Assert.Equal(0, report.Flow[^1].Done);
    }
}
