using Portfolio.Domain;

namespace Portfolio.Tests;

/// <summary>The rules of docs/METRICS.md sections 9 and 10, with fixed examples and known answers.</summary>
public class WeeklyChangesTests
{
    /// <summary>Monday 2 November 2026, the start of the week in most examples. Days count from here.</summary>
    private static readonly DateTimeOffset Monday = new(2026, 11, 2, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = Monday.AddDays(20);
    private static readonly DeliveredStatuses Columns = new(["backlog", "in progress", "in review", "delivered", "done"]);
    private static readonly Dictionary<string, Mapping> Map = new()
    {
        ["backlog"] = new(StatusCategory.ToDo, null), ["in progress"] = new(StatusCategory.Wip, FlowActivity.Active), ["in review"] = new(StatusCategory.Wip, FlowActivity.Active, false),
        ["delivered"] = new(StatusCategory.Wip, FlowActivity.Waiting), ["done"] = new(StatusCategory.Done, null), ["to archive"] = new(StatusCategory.Excluded, null),
    };
    private static Mapping? Resolve(string status) => Map.GetValueOrDefault(StatusKeys.Of(status));

    /// <param name="seen">The first status was there when the card was first seen: its start is an estimate.</param>
    private static FlowIssue Issue(bool seen, double? closed, params (string? Status, double Day)[] steps)
    {
        var periods = steps.Select((s, i) => new FlowPeriod(s.Status, Monday.AddDays(s.Day), i + 1 < steps.Length ? Monday.AddDays(steps[i + 1].Day) : null, !(seen && i == 0),
            seen && i == 0 ? DataQuality.Estimated : DataQuality.GitHubHistory)).ToList();
        return new(1, "Work", null, "acme/api", Monday.AddDays(-400), false, closed is null ? WorkItemState.Open : WorkItemState.Closed, closed is { } d ? Monday.AddDays(d) : null, null, null, [], [new FlowCard(1, 1, 1, true, periods)]);
    }
    /// <summary>The move into this step was only noticed at that moment.</summary>
    internal static FlowIssue Undated(FlowIssue issue, int step) => issue with { Cards = [.. issue.Cards.Select(c => c with { Periods = [.. c.Periods.Select((p, i) =>
        i == step ? p with { StartIsKnown = false, Quality = DataQuality.Observed, StartIsUndated = true } : i == step - 1 ? p with { EndIsUndated = true } : p)] })] };
    private static SprintItem? Item(FlowIssue issue) => SprintMetrics.Evaluate(issue, Resolve, Columns, FlowRules.None, true);

    private static string Week(FlowIssue issue, int? target = null, double until = 7, params double[] bulk) =>
        string.Join(' ', WeeklyChanges.Of(Item(issue)!, Monday, Monday.AddDays(7), target, Monday.AddDays(until), bulk.Select(b => (1L, Monday.AddDays(b))).ToHashSet())
            .Select(c => $"{c.Kind}@{(c.At - Monday).TotalDays}{(c.InBulk ? "*" : "")}"));

    [Fact]
    public void A_card_is_judged_by_where_it_was_at_the_start_and_at_the_end_of_the_week()
    {
        // Every stage it passed counts, once.
        Assert.Equal("Started@1 Delivered@2 Done@3", Week(Issue(false, null, ("Backlog", -5), ("In progress", 1), ("Delivered", 2), ("Done", 3))));
        Assert.Equal("Delivered@2", Week(Issue(false, null, ("In progress", -5), ("Delivered", 2))));
        // Done without being delivered counts as both, as in the sprint report. Never in development: not started.
        Assert.Equal("Delivered@2 Done@2", Week(Issue(false, null, ("Backlog", -5), ("Done", 2))));
        // Delivered, returned and delivered again: once, on the day that held.
        Assert.Equal("Delivered@4", Week(Issue(false, null, ("In progress", -5), ("Delivered", 2), ("In progress", 3), ("Delivered", 4))));
        Assert.Equal("MovedBack@3", Week(Issue(false, null, ("Delivered", -5), ("In progress", 3))));
        Assert.Equal("BackAndForth@3", Week(Issue(false, null, ("In progress", -5), ("Delivered", 2), ("In progress", 3))));
        // From one development column to another is no change of stage. Nor is a week without moves.
        Assert.Equal("", Week(Issue(false, null, ("In progress", -5), ("In review", 3))));
        Assert.Equal("", Week(Issue(false, null, ("In progress", -5), ("Delivered", 7))));
        Assert.Equal("Started@0", Week(Issue(false, null, ("Backlog", -5), ("In progress", 0))));
    }

    [Fact]
    public void A_status_that_was_there_when_first_seen_is_no_move()
    {
        Assert.Equal("", Week(Issue(true, null, ("In progress", 1))));
        Assert.Equal("Delivered@3", Week(Issue(true, null, ("In progress", 1), ("Delivered", 3))));
        Assert.Equal("Started@1", Week(Issue(false, null, ("In progress", 1))));
    }

    [Fact]
    public void A_move_without_a_date_counts_only_when_it_was_made_in_the_week()
    {
        bool Dated(double? after, double updated) => FlowMetrics.IsDated(Monday.AddDays(2), after is { } a ? Monday.AddDays(a) : null, Monday.AddDays(updated), TimeZoneInfo.Utc);
        Assert.True(Dated(0, 1));
        Assert.False(Dated(-1, 1));
        Assert.False(Dated(null, 1));
        // The card itself was last changed before the week, so it cannot have moved in it.
        Assert.False(Dated(0, -300));
        var issue = Undated(Issue(false, null, ("Backlog", -5), ("In progress", 1), ("Delivered", 2)), 2);
        Assert.Equal("Started@1", Week(issue));
        Assert.True(Item(issue)!.HasUndatedMove(Monday, Monday.AddDays(7)));
        Assert.False(Item(issue)!.HasUndatedMove(Monday.AddDays(7), Monday.AddDays(14)));
    }

    [Fact]
    public void A_running_week_counts_until_now_and_bulk_changes_are_marked()
    {
        var issue = Issue(false, null, ("In progress", -5), ("Delivered", 1), ("Done", 5));
        Assert.Equal("Delivered@1", Week(issue, until: 3));
        Assert.Equal("Delivered@1 Done@5*", Week(issue, bulk: 5));
    }

    [Fact]
    public void An_item_passes_the_target_once_while_it_is_in_development()
    {
        Assert.Equal("PastTarget@4", Week(Issue(false, null, ("In progress", -5)), 9));
        Assert.Equal("Delivered@5 PastTarget@4", Week(Issue(false, null, ("In progress", -5), ("Delivered", 5)), 9));
        Assert.Equal("Delivered@3", Week(Issue(false, null, ("In progress", -5), ("Delivered", 3)), 9));
        Assert.Equal("", Week(Issue(false, null, ("In progress", -15)), 9));
        // Closed before that day, not that far yet, or since an unknown day.
        Assert.Equal("", Week(Issue(false, 2, ("In progress", -5)), 9));
        Assert.Equal("", Week(Issue(false, null, ("In progress", -5)), 9, until: 3));
        Assert.Equal("", Week(Issue(true, null, ("In progress", -5)), 9));
    }

    private static string Check(FlowIssue issue, bool ended = false) => string.Join(' ', BoardQuality.Check(issue, Item(issue), Resolve, 30, true, ended, Now));

    [Fact]
    public void Problems_follow_from_the_stage_and_the_state_on_GitHub()
    {
        // Delivered work is often closed before its release: only waiting too long is a problem.
        Assert.Equal("", Check(Issue(false, 5, ("In progress", 0), ("Delivered", 5))));
        Assert.Equal("LongDelivered", Check(Issue(false, -11, ("In progress", -20), ("Delivered", -11))));
        Assert.Equal("", Check(Issue(false, null, ("Delivered", -10))));
        Assert.Equal("LongInDevelopment", Check(Issue(false, null, ("In progress", -11))));
        Assert.Equal("ClosedNotDone", Check(Issue(false, 5, ("In progress", -11))));
        Assert.Equal("ClosedNotDone", Check(Issue(false, 5, ("Backlog", -11))));
        Assert.Equal("OpenInDone", Check(Issue(false, null, ("Done", 0))));
        Assert.Equal("", Check(Issue(false, 1, ("Done", 0))));
        Assert.Equal("EndedSprint", Check(Issue(false, null, ("In progress", 10)), ended: true));
        Assert.Equal("LongInDevelopment EndedSprint", Check(Issue(false, null, ("In progress", -11)), ended: true));
        Assert.Equal("", Check(Issue(false, null, ("Backlog", 10)), ended: true));
    }

    [Fact]
    public void Cards_without_a_status_or_with_an_unknown_one_are_named_and_excluded_ones_are_not()
    {
        Assert.Equal("NoStatus", Check(Issue(false, null)));
        Assert.Equal("NoStatus", Check(Issue(false, null, ("In progress", 0), (null, 1))));
        Assert.Equal("UnknownStatus", Check(Issue(false, null, ("Parked", 0), ("In progress", 1))));
        Assert.Equal(["Parked"], BoardQuality.UnknownStatuses(Issue(false, null, ("Parked", 0), ("In progress", 1), ("Parked", 2)), Resolve));
        Assert.Equal("", Check(Issue(false, null, ("Parked", 0), ("To archive", 1))));
        Assert.Equal("", Check(Issue(false, 5, ("Backlog", -11)) with { CloseReason = "NOT_PLANNED" }));
    }

    [Fact]
    public void A_board_is_without_a_sprint_when_cards_move_after_the_last_one()
    {
        SprintPeriod Sprint(int start) => SprintMetrics.Period(1, "Sprint", new DateOnly(2026, 11, 2).AddDays(start), 7, TimeZoneInfo.Utc);
        var (moved, quiet) = (Issue(false, null, ("Backlog", 0), ("In progress", 8)), Issue(false, null, ("Backlog", 0), ("In progress", 6)));
        Assert.Equal(new DateOnly(2026, 11, 8), BoardQuality.SprintsEnded([Sprint(-7), Sprint(0)], [quiet, moved], Now));
        Assert.Null(BoardQuality.SprintsEnded([Sprint(0)], [quiet], Now));
        Assert.Null(BoardQuality.SprintsEnded([Sprint(0), Sprint(14)], [moved], Now));
        Assert.Null(BoardQuality.SprintsEnded([], [moved], Now));
    }
}
