using Portfolio.Domain;

namespace Portfolio.Tests;

/// <summary>The test cases of docs/METRICS.md section 7, with fixed examples and known answers. Case 10 (health) belongs to phase 7.</summary>
public class FlowMetricsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = T0.AddDays(40);
    private static readonly TimeZoneInfo Amsterdam = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");
    private static readonly FlowOptions Options = new(Now, Amsterdam, T0.AddDays(-7), Now);

    private static readonly Dictionary<string, Mapping> Map = new()
    {
        ["to do"] = new(StatusCategory.ToDo, null), ["in progress"] = new(StatusCategory.Wip, FlowActivity.Active),
        ["in review"] = new(StatusCategory.Wip, FlowActivity.Active), ["delivered"] = new(StatusCategory.Wip, FlowActivity.Waiting),
        ["blocked"] = new(StatusCategory.Wip, FlowActivity.Blocked), ["done"] = new(StatusCategory.Done, null), ["won't do"] = new(StatusCategory.Excluded, null),
    };

    private static Mapping? Resolve(FlowCard _, string status) => Map.GetValueOrDefault(StatusKeys.Of(status));

    /// <summary>Periods from (status, day) steps: each lasts until the next. The first may be estimated: a card first seen in that status.</summary>
    private static FlowCard Card(params (string? Status, double Day)[] steps) => Card(1, true, false, steps);

    private static FlowCard Card(long project, bool open, bool firstEstimated, params (string? Status, double Day)[] steps)
    {
        var periods = new List<FlowPeriod>();
        for (var i = 0; i < steps.Length; i++)
        {
            if (steps[i].Status is null) continue;
            DateTimeOffset? end = i + 1 < steps.Length ? T0.AddDays(steps[i + 1].Day) : null;
            var estimated = firstEstimated && i == 0;
            periods.Add(new FlowPeriod(steps[i].Status, T0.AddDays(steps[i].Day), end, !estimated, estimated ? DataQuality.Estimated : DataQuality.GitHubHistory));
        }
        return new(project, project, 1, open, periods);
    }

    private static FlowIssue Issue(params FlowCard[] cards) => new(1, "Work", null, "acme/api", T0.AddDays(-2), false, WorkItemState.Open, null, null, null, [], cards);

    private static ItemFlow Evaluate(FlowIssue issue, FlowRules? rules = null) => FlowMetrics.Evaluate(issue, Resolve, rules ?? FlowRules.None, Options);

    [Fact]
    public void A_card_without_a_status_counts_and_is_not_an_unmapped_status()
    {
        // GitHub reports "no status" as an empty name: a card added without a status, and one whose status was cleared on the way.
        var item = Evaluate(Issue(Card(("", 0), ("In progress", 2), (" ", 4), ("In progress", 5), ("Done", 9))));
        Assert.Empty(item.UnmappedStatuses);
        Assert.True(item.IsUsable);
        Assert.Equal((true, 7.0), (item.IsDone, item.CycleDays));
        Assert.Null(StatusKeys.Name(""));
        Assert.Equal("Done", StatusKeys.Name("Done"));
    }

    [Fact]
    public void Ageing_work_is_older_than_85_percent_of_completed_items_and_the_trend_has_no_median_below_five()
    {
        // 20 items completed in one week after 1 to 20 days in progress, and one later after 3 days: the 85th percentile of the 21 is 17 days.
        var done = Enumerable.Range(1, 20).Select(d => Evaluate(Issue(Card(("In progress", 10 - d), ("Done", 10))))).ToList();
        var young = Evaluate(Issue(Card(("In progress", 30))));
        var old = Evaluate(Issue(Card(("In progress", 1))));
        var later = Evaluate(Issue(Card(("In progress", 15), ("Done", 18))));
        var report = FlowMetrics.Report([.. done, young, old, later], Options);
        Assert.Equal((1, 17.0), (report.Ageing, Math.Round(report.AgeingLimit!.Value, 2)));
        Assert.True(FlowMetrics.IsAgeing(old, Now, report.AgeingLimit.Value));
        var week = FlowMetrics.WeekOf(T0.AddDays(10), Amsterdam);
        Assert.Equal(new WeekValue(week, 10.5, 20), report.CycleTrend.Single(w => w.Week == week));
        // One item that week: counted, but no median.
        Assert.Equal(new WeekValue(FlowMetrics.WeekOf(T0.AddDays(18), Amsterdam), null, 1), report.CycleTrend.Single(w => w.Count == 1));
        // Fewer than 20 completed items: no limit, so nothing is called ageing.
        Assert.Equal((0, null), (FlowMetrics.Report([.. done.Take(19), old], Options) is var few ? (few.Ageing, few.AgeingLimit) : default));
    }

    [Fact]
    public void Status_names_share_a_key_and_have_suggestions()
    {
        Assert.Equal(["done", "done", "in progress", "🟢", "🔴 🔴"], new[] { "✅ Done", "  DONE ", "🚧  In   Progress", "🟢", " 🔴  🔴 " }.Select(StatusKeys.Of));
        Assert.Equal(new Mapping(StatusCategory.Wip, FlowActivity.Waiting), StatusKeys.Suggest("delivered"));
        Assert.Equal(new Mapping(StatusCategory.Done, null), StatusKeys.Suggest("done"));
        Assert.Equal(new Mapping(StatusCategory.ToDo, null), StatusKeys.Suggest("backlog"));
        Assert.Equal(new Mapping(StatusCategory.Wip, FlowActivity.Blocked), StatusKeys.Suggest("blocked by others"));
        Assert.Null(StatusKeys.Suggest("parking lot"));
    }

    [Fact]
    public void Case_1_mapping_is_inherited_from_organisation_and_portfolio_and_can_be_reset()
    {
        StatusMapping M(long? organisation, long? project, StatusCategory category) => new() { OrganisationId = organisation, ProjectId = project, StatusKey = "ready", Category = category };
        var all = new List<StatusMapping> { M(null, null, StatusCategory.ToDo), M(7, null, StatusCategory.Wip) };
        Assert.Equal((StatusCategory.Wip, MappingLevel.Organisation), Level(new MappingSet(all).Resolve(3, 7, "Ready")));
        Assert.Equal((StatusCategory.ToDo, MappingLevel.Portfolio), Level(new MappingSet(all).Resolve(3, 8, "Ready")));
        all.Add(M(null, 3, StatusCategory.Done));
        Assert.Equal((StatusCategory.Done, MappingLevel.Project), Level(new MappingSet(all).Resolve(3, 7, "✅ Ready")));
        Assert.Equal((StatusCategory.Wip, MappingLevel.Organisation), Level(new MappingSet(all).Inherited(null, 3, 7, "ready")));
        // Reset: the project mapping is removed, so the organisation's applies again.
        all.RemoveAt(2);
        Assert.Equal((StatusCategory.Wip, MappingLevel.Organisation), Level(new MappingSet(all).Resolve(3, 7, "ready")));
        Assert.Null(new MappingSet(all).Resolve(3, 7, "unknown"));

        static (StatusCategory, MappingLevel)? Level((Mapping Mapping, MappingLevel Level)? found) => found is { } f ? (f.Mapping.Category, f.Level) : null;
    }

    [Fact]
    public void Case_2_work_is_completed_when_it_enters_done_also_when_it_was_closed_earlier_or_is_still_open()
    {
        var normal = Evaluate(Issue(Card(("To do", 0), ("In progress", 2), ("Done", 7))));
        Assert.Equal((T0.AddDays(7), 5.0, 9.0), (normal.CompletedAt, normal.CycleDays, normal.LeadDays));

        // Closed on day 4, moved on the board on day 9: completed on day 9, as decided.
        var closedFirst = Evaluate(Issue(Card(("In progress", 2), ("Done", 9))) with { State = WorkItemState.Closed, ClosedAt = T0.AddDays(4) });
        Assert.Equal((T0.AddDays(9), 7.0), (closedFirst.CompletedAt, closedFirst.CycleDays));

        var closedNotMoved = Evaluate(Issue(Card(("In progress", 2))) with { State = WorkItemState.Closed, ClosedAt = T0.AddDays(4) });
        Assert.Equal(((DateTimeOffset?)null, false), (closedNotMoved.CompletedAt, closedNotMoved.InProgress));

        Assert.Equal(T0.AddDays(3), Evaluate(Issue(Card(("In progress", 1), ("Done", 3)))).CompletedAt);
    }

    [Fact]
    public void Case_3_work_that_leaves_done_is_no_longer_completed_and_only_the_last_completion_counts()
    {
        var reopened = Evaluate(Issue(Card(("In progress", 1), ("Done", 3), ("In progress", 6))));
        Assert.Equal(((DateTimeOffset?)null, true, StatusCategory.Wip), (reopened.CompletedAt, reopened.InProgress, reopened.Category));
        // The clock keeps running from the first entry into WIP.
        Assert.Equal(39.0, reopened.AgeDays(Now));

        var again = Evaluate(Issue(Card(("In progress", 1), ("Done", 3), ("In progress", 6), ("Done", 10))));
        Assert.Equal((T0.AddDays(10), 9.0), (again.CompletedAt, again.CycleDays));
    }

    [Fact]
    public void Case_4_missing_starts_are_left_out_and_named()
    {
        Assert.Equal(LeftOut.NeverInWip, Evaluate(Issue(Card(("To do", 0), ("Done", 5)))).CycleLeftOut);
        // Already in WIP when first seen: the start is not known.
        var firstSeen = Evaluate(Issue(Card(1, true, true, ("In progress", 0), ("Done", 5))));
        Assert.Equal((LeftOut.UnknownStart, (DateTimeOffset?)T0.AddDays(5)), (firstSeen.CycleLeftOut, firstSeen.CompletedAt));
        var seenDone = Evaluate(Issue(Card(1, true, true, ("Done", 0))));
        Assert.Equal((LeftOut.UnknownCompletion, true, (DateTimeOffset?)null), (seenDone.CycleLeftOut, seenDone.IsDone, seenDone.CompletedAt));
        // Age with an unknown start is at least the time since first seen.
        Assert.Equal(40.0, Evaluate(Issue(Card(1, true, true, ("In progress", 0)))).AgeDays(Now));
    }

    [Fact]
    public void Case_5_unmapped_and_removed_status_names_leave_the_item_out_and_are_counted()
    {
        var item = Evaluate(Issue(Card(("Old column", 0), ("In progress", 2), ("Done", 4))));
        Assert.Equal(["Old column"], item.UnmappedStatuses);
        Assert.Equal((LeftOut.Unmapped, false), (item.CycleLeftOut!.Value, item.IsUsable));
        var report = FlowMetrics.Report([item], Options);
        Assert.Equal((0, 1, 1), (report.Completed, report.Unmapped, report.UnmappedStatuses["Old column"]));
        // A removed name with a mapping is used as usual.
        Assert.Equal(2.0, Evaluate(Issue(Card(("🔥 In Review", 2), ("Done", 4)))).CycleDays);
    }

    [Fact]
    public void Case_6_an_issue_on_two_boards_counts_once_and_is_completed_when_done_on_every_open_board()
    {
        var a = Card(1, true, false, ("In progress", 3), ("Done", 6));
        var b = Card(2, true, false, ("To do", 0), ("In progress", 1));
        var oneDone = Evaluate(Issue(a, b));
        Assert.Equal(((DateTimeOffset?)null, true), (oneDone.CompletedAt, oneDone.InProgress));

        var bothDone = Evaluate(Issue(a, Card(2, true, false, ("In progress", 1), ("Done", 9))));
        // From the first entry into WIP on any board until the last board reached DONE.
        Assert.Equal((T0.AddDays(9), 8.0, LeftOut.SeveralBoards), (bothDone.CompletedAt, bothDone.CycleDays, bothDone.EfficiencyLeftOut!.Value));

        // A closed board does not hold back completion.
        Assert.Equal(T0.AddDays(6), Evaluate(Issue(a, Card(2, false, false, ("In progress", 1)))).CompletedAt);

        // At project level each board is used on its own.
        Assert.Equal(T0.AddDays(6), Evaluate(Issue(a)).CompletedAt);
    }

    [Fact]
    public void Case_7_an_imported_creation_date_leaves_lead_time_out_but_not_cycle_time()
    {
        var item = Evaluate(Issue(Card(("In progress", 1), ("Done", 3))) with { CreatedAtUnreliable = true });
        Assert.Equal((LeftOut.UnreliableCreation, 2.0), (item.LeadLeftOut!.Value, item.CycleDays!.Value));
    }

    [Fact]
    public void Case_8_issues_closed_as_not_planned_or_duplicate_are_excluded_unless_switched_off()
    {
        var notPlanned = Issue(Card(("In progress", 1), ("Done", 3))) with { State = WorkItemState.Closed, CloseReason = "NOT_PLANNED", ClosedAt = T0.AddDays(3) };
        Assert.Equal((true, LeftOut.Excluded), (Evaluate(notPlanned).IsExcluded, Evaluate(notPlanned).CycleLeftOut!.Value));
        Assert.False(FlowMetrics.Evaluate(notPlanned, Resolve, FlowRules.None, Options with { ExcludeClosedAsNotPlanned = false }).IsExcluded);
        Assert.True(Evaluate(Issue(Card(("Won't do", 1)))).IsExcluded);
        Assert.Equal(1, FlowMetrics.Report([Evaluate(notPlanned)], Options).Excluded);
    }

    [Fact]
    public void Case_9_weeks_start_on_monday_in_the_reporting_time_zone_also_across_daylight_saving()
    {
        // Sunday 1 November 2026, 23:30 in Amsterdam is 22:30 UTC; Monday starts at 23:00 UTC.
        Assert.Equal(new DateOnly(2026, 10, 26), FlowMetrics.WeekOf(new DateTimeOffset(2026, 11, 1, 22, 30, 0, TimeSpan.Zero), Amsterdam));
        Assert.Equal(new DateOnly(2026, 11, 2), FlowMetrics.WeekOf(new DateTimeOffset(2026, 11, 1, 23, 0, 0, TimeSpan.Zero), Amsterdam));
        // Clocks move forward on Sunday 29 March 2026; the week starting the next day begins at 22:00 UTC.
        Assert.Equal(new DateTimeOffset(2026, 3, 29, 22, 0, 0, TimeSpan.Zero), FlowMetrics.StartOf(new DateOnly(2026, 3, 30), Amsterdam));
        Assert.Equal(new DateOnly(2026, 3, 23), FlowMetrics.WeekOf(new DateTimeOffset(2026, 3, 29, 21, 59, 0, TimeSpan.Zero), Amsterdam));

        var item = Evaluate(Issue(Card(("In progress", -1), ("Done", 0))));
        var report = FlowMetrics.Report([item], Options);
        Assert.Equal(1, report.Throughput.Single(w => w.Week == new DateOnly(2026, 11, 2)).Count);
    }

    [Fact]
    public void An_item_already_done_when_first_seen_lowers_coverage_only_in_the_period_it_was_first_seen()
    {
        var seenDone = Evaluate(Issue(Card(1, true, true, ("Done", 20))));
        var used = Evaluate(Issue(Card(("In progress", 1), ("Done", 21))));
        Assert.Equal((1, 2), (FlowMetrics.Report([used, seenDone], Options).CycleCoverage.Used, FlowMetrics.Report([used, seenDone], Options).CycleCoverage.Total));
        // A later period does not count it again.
        var later = Options with { From = T0.AddDays(30), To = Now };
        Assert.Equal(0, FlowMetrics.Report([seenDone], later).CycleCoverage.Total);
    }

    [Fact]
    public void Quality_comes_from_the_periods_a_figure_uses()
    {
        // First seen in To do (an estimate), then moved by GitHub-recorded changes.
        var item = Evaluate(Issue(Card(1, true, true, ("To do", 0), ("In progress", 3), ("Done", 6))));
        Assert.Equal((DataQuality.GitHubHistory, 3.0), (item.Quality, item.CycleDays!.Value));
        Assert.Equal(DataQuality.Estimated, Evaluate(Issue(Card(1, true, true, ("In progress", 0), ("Done", 6)))).Quality);
    }

    [Fact]
    public void A_known_start_counts_when_it_lies_before_another_board_first_saw_the_item_in_wip()
    {
        var a = Card(1, true, false, ("In progress", 2), ("Done", 9));
        var later = Card(2, true, true, ("In progress", 5), ("Done", 8));
        Assert.Equal(7.0, Evaluate(Issue(a, later)).CycleDays);
        // Seen in WIP before the known start: that board may have started earlier, so the start is unknown.
        var earlier = Card(2, true, true, ("In progress", 1), ("Done", 8));
        Assert.Equal(LeftOut.UnknownStart, Evaluate(Issue(a, earlier)).CycleLeftOut);
    }

    [Fact]
    public void Flow_efficiency_is_active_time_over_cycle_time_and_needs_an_activity_for_all_of_it()
    {
        var item = Evaluate(Issue(Card(("In progress", 0), ("Delivered", 3), ("In progress", 5), ("Done", 6))));
        Assert.Equal((4.0, 6.0), (item.ActiveDays!.Value, item.CycleDays!.Value));
        Assert.Equal(LeftOut.NoActivity, Evaluate(Issue(Card(("In progress", 0), ("To do", 2), ("In progress", 3), ("Done", 4)))).EfficiencyLeftOut);
    }

    [Fact]
    public void Blocked_work_comes_from_a_blocked_status_or_a_label_rule_and_only_while_open()
    {
        var blocked = Evaluate(Issue(Card(("In progress", 0), ("Blocked", 30))));
        Assert.Equal((true, 10.0), (blocked.IsBlocked, blocked.BlockedDays));
        var rules = new FlowRules([new ClassificationRule { Purpose = RulePurpose.Blocked, MatchOn = RuleMatch.Label, MatchValue = "blocked" }]);
        var labelled = Issue(Card(("In progress", 0))) with { Labels = ["Blocked"] };
        Assert.True(Evaluate(labelled, rules).IsBlocked);
        Assert.False(Evaluate(labelled with { State = WorkItemState.Closed }, rules).IsBlocked);
        Assert.False(Evaluate(Issue(Card(("In progress", 0))), rules).IsBlocked);
    }

    [Fact]
    public void Work_type_comes_from_the_issue_type_then_rules_by_priority()
    {
        var rules = new FlowRules([
            new ClassificationRule { Purpose = RulePurpose.WorkType, MatchOn = RuleMatch.Label, MatchValue = "bug", Result = "Defect", Priority = 2 },
            new ClassificationRule { Purpose = RulePurpose.WorkType, MatchOn = RuleMatch.Label, MatchValue = "security", Result = "Risk", Priority = 1 },
        ]);
        var issue = Issue(Card(("To do", 0)));
        Assert.Equal("Feature", rules.WorkType(issue with { IssueType = "Feature", Labels = ["bug"] }));
        Assert.Equal("Risk", rules.WorkType(issue with { Labels = ["bug", "Security"] }));
        Assert.Equal(FlowRules.Unclassified, rules.WorkType(issue));
    }

    [Fact]
    public void Statistics_show_percentiles_from_twenty_items_and_nothing_below_five()
    {
        Assert.Equal(new Statistics(4, null, null, null, null), Statistics.Of([1, 2, 3, 4]));
        var five = Statistics.Of([1, 2, 3, 4, 100]);
        Assert.Equal((3.0, 22.0, (double?)null), (five.Median!.Value, five.Average!.Value, five.P85));
        var twenty = Statistics.Of(Enumerable.Range(1, 20).Select(i => (double)i));
        Assert.Equal((10.5, 17.15, 19.05), (twenty.Median!.Value, Math.Round(twenty.P85!.Value, 2), Math.Round(twenty.P95!.Value, 2)));
    }

    [Fact]
    public void Ten_moves_to_one_status_within_ten_minutes_are_a_bulk_change()
    {
        FlowIssue At(int i, double minutes) => Issue(Card(("In progress", 0), ("Done", 5 + minutes / 1440))) with { WorkItemId = i };
        var issues = Enumerable.Range(0, 10).Select(i => At(i, i)).Append(At(10, 60)).ToList();
        var bulk = FlowMetrics.BulkChanges(issues, 10);
        var items = issues.Select(i => FlowMetrics.Evaluate(i, Resolve, FlowRules.None, Options, bulk)).ToList();
        Assert.Equal(10, items.Count(i => i.CompletedInBulk));
        Assert.Empty(FlowMetrics.BulkChanges(issues.Take(9), 10));
        var week = FlowMetrics.Report(items, Options).Throughput.Single(w => w.Count > 0);
        Assert.Equal((11, 10), (week.Count, week.InBulk));
    }

    [Fact]
    public void The_report_counts_coverage_and_marks_incomplete_figures()
    {
        var used = Enumerable.Range(0, 6).Select(i => Evaluate(Issue(Card(("In progress", i), ("Done", 10))) with { }));
        var neverInWip = Enumerable.Range(0, 4).Select(_ => Evaluate(Issue(Card(("To do", 0), ("Done", 10)))));
        var wip = Evaluate(Issue(Card(("In progress", 20))));
        var report = FlowMetrics.Report([.. used, .. neverInWip, wip], Options);
        Assert.Equal((10, 6, 10, 4), (report.Completed, report.CycleCoverage.Used, report.CycleCoverage.Total, report.CycleCoverage.Reasons[LeftOut.NeverInWip]));
        Assert.Equal((MetricQuality.Incomplete, 7.5), (report.CycleQuality, report.CycleTime.Median!.Value));
        Assert.Equal((1, MetricQuality.GitHubHistory), (report.InProgress, report.LeadQuality));
        Assert.Equal(1, report.WipPerWeek[^1].Count);
        Assert.Equal(0, report.WipPerWeek[0].Count);
    }

    [Fact]
    public void A_move_without_a_date_gives_no_completion_or_start_and_is_named()
    {
        FlowIssue Work() => Issue(Card(("To do", 0), ("In progress", 1), ("Done", 9)));
        // Found done on day 9: done, but in no week, and without a cycle or lead time.
        var done = Evaluate(WeeklyChangesTests.Undated(Work(), 2));
        Assert.Equal((true, (DateTimeOffset?)null, LeftOut.UnknownCompletion, LeftOut.UnknownCompletion), (done.IsDone, done.CompletedAt, done.CycleLeftOut!.Value, done.LeadLeftOut!.Value));
        var report = FlowMetrics.Report([done], Options);
        Assert.Equal((0, 1, 0), (report.Completed, report.CompletionUnknown, report.Throughput.Sum(w => w.Count)));
        // Named in the period in which it was found, not in the one in which the card came on the board.
        Assert.Equal(0, FlowMetrics.Report([done], Options with { To = T0.AddDays(9) }).CompletionUnknown);
        Assert.Equal(1, FlowMetrics.Report([done], Options with { From = T0.AddDays(9) }).CompletionUnknown);

        // Found in progress on day 1: completed on a known day, after an unknown time.
        var started = Evaluate(WeeklyChangesTests.Undated(Work(), 1));
        Assert.Equal((T0.AddDays(9), LeftOut.UnknownStart), (started.CompletedAt!.Value, started.CycleLeftOut!.Value));
        // Still in progress: its age is counted from the day it was found there, not from the day it came on the board.
        var open = Evaluate(WeeklyChangesTests.Undated(Issue(Card(("To do", 0), ("In progress", 10))), 1));
        Assert.Equal((30.0, null), (open.AgeDays(Now), open.WipStart));
        // A move without a date in between leaves the cycle time, but not how it was spent.
        var between = Evaluate(WeeklyChangesTests.Undated(Issue(Card(("In progress", 1), ("Delivered", 5), ("Done", 9))), 1));
        Assert.Equal((8.0, LeftOut.UnknownStart), (between.CycleDays, between.EfficiencyLeftOut!.Value));
    }
}
