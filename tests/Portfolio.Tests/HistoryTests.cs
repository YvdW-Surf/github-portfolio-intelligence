using Portfolio.Domain;
using static Portfolio.Domain.StatusHistory;

namespace Portfolio.Tests;

public sealed class HistoryTests
{
    private static readonly DateTimeOffset T = new(2026, 11, 1, 12, 0, 0, TimeSpan.Zero);
    private static Change GitHub(int day, string? from, string? to) => new(EventSource.GitHub, T.AddDays(day), from, to);
    private static Change Seen(int day, string? from, string? to) => new(EventSource.Observed, T.AddDays(day), from, to);

    [Fact]
    public void Changes_become_periods_and_the_time_before_the_first_is_not_known()
    {
        var periods = Periods([GitHub(5, "Done", "To do"), GitHub(2, "To do", "Done")], null, T);
        Assert.Equal([
            new("To do", T, T.AddDays(2), false, DataQuality.Estimated),
            new("Done", T.AddDays(2), T.AddDays(5), true, DataQuality.GitHubHistory),
            new("To do", T.AddDays(5), null, true, DataQuality.GitHubHistory),
        ], periods);
    }

    [Fact]
    public void A_card_without_changes_has_one_open_period()
    {
        Assert.Equal([new("In progress", T, null, false, DataQuality.Estimated)], Periods([], "In progress", T));
        Assert.Empty(Periods([], null, T));
        Assert.Equal("In progress", Last([], "In progress"));
    }

    [Fact]
    public void An_observed_change_starts_a_period_of_lower_quality()
    {
        var periods = Periods([GitHub(1, null, "To do"), Seen(4, "To do", "Done")], null, T);
        Assert.Equal([new("To do", T.AddDays(1), T.AddDays(4), true, DataQuality.GitHubHistory), new("Done", T.AddDays(4), null, false, DataQuality.Observed)], periods);
        Assert.Equal("Done", Last([GitHub(1, null, "To do"), Seen(4, "To do", "Done")], null));
    }

    [Fact]
    public void A_change_GitHub_reports_after_it_was_observed_is_not_counted_twice()
    {
        // GitHub's event comes before the moment the change was observed, so the observed one repeats it.
        var periods = Periods([GitHub(1, null, "To do"), Seen(4, "To do", "Done"), GitHub(3, "To do", "Done")], null, T);
        Assert.Equal([new("To do", T.AddDays(1), T.AddDays(3), true, DataQuality.GitHubHistory), new("Done", T.AddDays(3), null, true, DataQuality.GitHubHistory)], periods);
    }

    [Fact]
    public void A_cleared_status_ends_the_period_without_starting_another()
    {
        Assert.Equal([new("To do", T.AddDays(1), T.AddDays(2), true, DataQuality.GitHubHistory)], Periods([GitHub(1, null, "To do"), GitHub(2, "To do", null)], null, T));
    }

    [Fact]
    public void A_card_added_after_its_first_change_has_no_known_start()
    {
        Assert.Null(Periods([GitHub(1, "To do", "Done")], null, T.AddDays(3))[0].StartedAt);
    }

    private static readonly TimeZoneInfo Amsterdam = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");

    [Theory]
    [InlineData("2026-12-21T05:30:00Z", "2026-12-21T05:00:00Z")] // 06:00 in winter is 05:00 UTC
    [InlineData("2026-12-21T04:59:00Z", "2026-12-20T05:00:00Z")] // before today's time: yesterday's
    [InlineData("2026-07-01T04:30:00Z", "2026-07-01T04:00:00Z")] // summer time
    public void The_daily_time_follows_the_reporting_time_zone(string now, string expected) =>
        Assert.Equal(DateTimeOffset.Parse(expected), SyncPlan.LastDailyTime(DateTimeOffset.Parse(now), new(6, 0), Amsterdam));

    [Fact]
    public void A_daily_time_inside_the_daylight_saving_gap_moves_to_after_it() =>
        Assert.Equal(DateTimeOffset.Parse("2026-03-29T01:00:00Z"), SyncPlan.LastDailyTime(DateTimeOffset.Parse("2026-03-29T06:00:00Z"), new(2, 30), Amsterdam));

    [Fact]
    public void Runs_start_at_startup_daily_and_late_when_the_daily_time_was_missed()
    {
        var daily = DateTimeOffset.Parse("2026-12-21T05:00:00Z");
        var now = daily.AddHours(3);
        Assert.Equal(SyncKind.Startup, SyncPlan.Due(true, now, null, daily));
        Assert.Equal(SyncKind.Startup, SyncPlan.Due(true, now, now.AddHours(-1), daily));
        Assert.Null(SyncPlan.Due(true, now, now.AddMinutes(-5), daily)); // restarted quickly after a run
        Assert.Equal(SyncKind.Daily, SyncPlan.Due(true, daily.AddMinutes(5), daily.AddMinutes(-1), daily)); // restarted quickly, but the daily run is still missing
        Assert.Equal(SyncKind.Daily, SyncPlan.Due(false, now, daily.AddDays(-1), daily));
        Assert.Null(SyncPlan.Due(false, now, daily.AddMinutes(1), daily));
    }

    [Fact]
    public void A_full_run_is_needed_weekly_and_for_new_organisations()
    {
        var now = DateTimeOffset.Parse("2026-12-21T05:00:00Z");
        Assert.False(SyncPlan.NeedsFullRun([now.AddDays(-6)], now));
        Assert.True(SyncPlan.NeedsFullRun([now.AddDays(-6), null], now));
        Assert.True(SyncPlan.NeedsFullRun([now.AddDays(-7)], now));
    }
}
