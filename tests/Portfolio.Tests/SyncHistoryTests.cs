using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Portfolio.Application;
using Portfolio.Domain;
using static Portfolio.Tests.FakePortfolio;

namespace Portfolio.Tests;

public abstract class HistoryTest(PostgresServer postgres) : DiscoveryTest(postgres)
{
    protected sealed record PeriodRow(string? Status, DateTimeOffset? StartedAt, DateTimeOffset? EndedAt, DataQuality Quality);

    protected Task<List<PeriodRow>> PeriodsAsync(string card) => Db(d => (from p in d.StatusPeriods
                                                                           join i in d.ProjectItems on p.ProjectItemId equals i.Id
                                                                           where i.GitHubId == card
                                                                           orderby p.EndedAt == null, p.EndedAt
                                                                           select new PeriodRow(p.Status, p.StartedAt, p.EndedAt, p.Quality)).ToListAsync(Ct));

    /// <summary>The card moved on GitHub: the card and its board get a new update time.</summary>
    protected static DateTimeOffset Move(Board board, int card, string status)
    {
        // Whole seconds, because the database keeps microseconds and JSON keeps more.
        var now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        board.Cards[card] = board.Cards[card] with { Status = status, Updated = now };
        board.Updated = now;
        return now;
    }
}

public sealed class StatusHistoryTests(PostgresServer postgres) : HistoryTest(postgres)
{
    [Fact]
    public async Task History_is_read_and_compared_with_the_current_status()
    {
        await ConnectAsync();
        GitHub.History["I_1"] = [new("E1", "P_acme_1", null, "Done", Day.AddDays(-10)), new("E2", "P_acme_1", "Done", "To do", Day.AddDays(-5))];
        // The card is in Done now, but GitHub's last recorded change put it in To do.
        GitHub.History["I_2"] = [new("E3", "P_acme_1", null, "To do", Day.AddDays(-9))];
        var run = await SyncAsync();
        Assert.Equal((true, SyncState.Succeeded), (run.IsFull, run.State));

        Assert.Equal([new("Done", Day.AddDays(-10), Day.AddDays(-5), DataQuality.GitHubHistory), new("To do", Day.AddDays(-5), null, DataQuality.GitHubHistory)], await PeriodsAsync("C_1"));
        var differing = await PeriodsAsync("C_2");
        Assert.Equal((DataQuality.GitHubHistory, "Done", DataQuality.Observed, (DateTimeOffset?)null), (differing[0].Quality, differing[1].Status, differing[1].Quality, differing[1].EndedAt));
        var row = await ReportAsync(admin);
        Assert.Equal((2, 1), (row.CardsWithHistory, row.CardsDifferingFromHistory));

        var events = await Db(d => d.EventRecords.CountAsync(Ct));
        await SyncAsync(full: true);
        Assert.Equal(events, await Db(d => d.EventRecords.CountAsync(Ct)));
        Assert.Equal(differing, await PeriodsAsync("C_2"));
    }

    [Fact]
    public async Task A_moved_card_is_found_although_its_issue_did_not_change()
    {
        var (_, board) = await ConnectAsync();
        GitHub.History["I_1"] = [new("E1", "P_acme_1", null, "To do", Day.AddDays(-10))];
        await SyncAsync();
        GitHub.Asked.Clear();

        var moved = Move(board, 0, "Done");
        GitHub.History["I_1"].Add(new("E2", "P_acme_1", "To do", "Done", moved.AddMinutes(-1)));
        var run = await SyncAsync();

        Assert.False(run.IsFull);
        Assert.Contains("P_acme_1 items", GitHub.Asked);
        Assert.DoesNotContain("P_acme_2 items", GitHub.Asked);
        Assert.Contains("history I_1", GitHub.Asked);
        Assert.DoesNotContain("history I_2", GitHub.Asked);
        Assert.Equal(new PeriodRow("Done", moved.AddMinutes(-1), null, DataQuality.GitHubHistory), (await PeriodsAsync("C_1"))[^1]);
    }

    [Fact]
    public async Task A_move_is_found_also_when_GitHub_keeps_the_update_times()
    {
        var (_, board) = await ConnectAsync();
        await SyncAsync();
        GitHub.Asked.Clear();
        // The board's update time changes, the card's does not.
        board.Cards[0] = board.Cards[0] with { Status = "Done" };
        board.Updated = DateTimeOffset.UtcNow;
        await SyncAsync();
        Assert.Contains("history I_1", GitHub.Asked);
        Assert.DoesNotContain("history I_2", GitHub.Asked);
        Assert.Equal(("Done", DataQuality.Observed), ((await PeriodsAsync("C_1"))[^1].Status, (await PeriodsAsync("C_1"))[^1].Quality));
    }

    [Fact]
    public async Task One_unreadable_item_does_not_hold_back_the_others()
    {
        await ConnectAsync();
        GitHub.History["I_1"] = [new("E1", "P_acme_1", null, "To do", Day.AddDays(-10))];
        GitHub.Failing.Add("history I_2");
        Assert.Equal(SyncState.CompletedWithErrors, (await SyncAsync()).State);
        Assert.Equal(DataQuality.GitHubHistory, (await PeriodsAsync("C_1"))[0].Quality);
        Assert.Empty(await PeriodsAsync("C_2"));

        GitHub.Failing.Clear();
        GitHub.Asked.Clear();
        await SyncAsync();
        Assert.Contains("history I_2", GitHub.Asked);
        Assert.DoesNotContain("history I_1", GitHub.Asked);
        Assert.NotEmpty(await PeriodsAsync("C_2"));
    }

    [Fact]
    public async Task Changes_without_history_are_observed_once()
    {
        var (_, board) = await ConnectAsync();
        board.Cards.Add(new("C_6", "To do", null, null, Draft: "Idea"));
        await SyncAsync();
        Assert.Equal([new("To do", Day.AddDays(-30), null, DataQuality.Estimated)], await PeriodsAsync("C_6"));

        Move(board, 4, "Done");
        await SyncAsync();
        var periods = await PeriodsAsync("C_6");
        Assert.Equal(("To do", "Done", DataQuality.Observed), (periods[0].Status, periods[1].Status, periods[1].Quality));
        var observed = await Db(d => d.EventRecords.SingleAsync(e => e.Source == EventSource.Observed, Ct));
        Assert.Equal(("To do", "Done", (DateTimeOffset?)null), (observed.PreviousStatus, observed.Status, observed.OccurredAt));
        Assert.NotNull(observed.ObservedAfter);

        await SyncAsync();
        await SyncAsync(full: true);
        Assert.Equal(1, await Db(d => d.EventRecords.CountAsync(e => e.Source == EventSource.Observed, Ct)));
        Assert.Equal(periods, await PeriodsAsync("C_6"));
    }
}

public sealed class IncrementalTests(PostgresServer postgres) : HistoryTest(postgres)
{
    private Task<string> TitleAsync(string id) => Db(d => d.WorkItems.Where(w => w.GitHubId == id).Select(w => w.Title).SingleAsync(Ct));

    [Fact]
    public async Task Only_changed_work_is_read_and_a_failed_read_is_repeated()
    {
        var (api, board) = await ConnectAsync();
        await SyncAsync();
        api.Issues[0] = api.Issues[0] with { Title = "Renamed quietly" };
        api.Issues[1] = api.Issues[1] with { Title = "Renamed", Updated = DateTimeOffset.UtcNow };
        api.PullRequests[0] = api.PullRequests[0] with { State = "MERGED" };

        GitHub.Failing.Add("acme/api issues");
        Assert.Equal(SyncState.CompletedWithErrors, (await SyncAsync()).State);
        GitHub.Failing.Clear();
        // The checkpoint did not move, so the change that the failed run missed is read now.
        Assert.Equal(SyncState.Succeeded, (await SyncAsync()).State);
        Assert.Equal(("Title", "Renamed"), (await TitleAsync("I_1"), await TitleAsync("I_2")));
        Assert.Equal(WorkItemState.Open, await Db(d => d.WorkItems.Where(w => w.GitHubId == "PR_1").Select(w => w.State).SingleAsync(Ct)));

        api.PullRequests[0] = api.PullRequests[0] with { Updated = DateTimeOffset.UtcNow };
        await SyncAsync();
        Assert.Equal(WorkItemState.Merged, await Db(d => d.WorkItems.Where(w => w.GitHubId == "PR_1").Select(w => w.State).SingleAsync(Ct)));

        // Removed work is only noticed by a run that reads everything.
        api.Issues.RemoveAt(1);
        board.Cards.RemoveAt(1);
        await SyncAsync();
        Assert.Equal(0, (await ReportAsync(admin)).Missing);
        var full = await SyncAsync(full: true);
        Assert.Equal((SyncState.Succeeded, true), (full.State, full.IsFull));
        Assert.Equal(("Renamed quietly", 1), (await TitleAsync("I_1"), (await ReportAsync(admin)).Missing));
    }

    [Fact]
    public async Task Everything_is_read_again_every_week()
    {
        await ConnectAsync();
        Assert.True((await SyncAsync()).IsFull);
        Assert.False((await SyncAsync()).IsFull);
        Assert.NotNull((await ReportAsync(admin)).LastFullSync);
        await Db(d => d.Organisations.ExecuteUpdateAsync(s => s.SetProperty(o => o.LastFullSync, DateTimeOffset.UtcNow.AddDays(-8)), Ct));
        Assert.True((await SyncAsync()).IsFull);
        Assert.False((await SyncAsync()).IsFull);
        Assert.True((await SyncAsync(full: true)).IsFull);
    }

    [Fact]
    public async Task A_part_that_always_fails_does_not_make_every_run_a_full_one()
    {
        await ConnectAsync();
        GitHub.Failing.Add("acme/api runs");
        var first = await SyncAsync();
        Assert.Equal((true, SyncState.CompletedWithErrors), (first.IsFull, first.State));
        Assert.False((await SyncAsync()).IsFull);
        var sync = await Get<SyncView>(admin, "/api/sync");
        Assert.Equal(((DateTimeOffset?)null, 1), (sync.DataFrom, sync.NeverComplete));
        Assert.Null((await ReportAsync(admin)).LastSuccessfulSync);
        Assert.NotNull((await ReportAsync(admin)).LastFullSync);
    }

    [Fact]
    public async Task One_snapshot_per_day_also_after_a_repeated_sync()
    {
        var (api, _) = await ConnectAsync();
        await SyncAsync();
        Assert.Equal(3, await Db(d => d.RepositorySnapshots.CountAsync(Ct)));
        var roadmap = await Db(d => d.Projects.Where(p => p.Title == "Roadmap").Select(p => p.Id).SingleAsync(Ct));
        var statuses = await Db(d => d.ProjectSnapshots.Where(s => s.ProjectId == roadmap).OrderBy(s => s.Status).Select(s => new { s.Status, s.Items, s.ArchivedItems }).ToListAsync(Ct));
        Assert.Equal([new { Status = "", Items = 1, ArchivedItems = 0 }, new { Status = "Done", Items = 2, ArchivedItems = 1 }, new { Status = "To do", Items = 1, ArchivedItems = 0 }], statuses);

        api.Issues.Add(new("I_3", 4, Updated: DateTimeOffset.UtcNow));
        await SyncAsync();
        var snapshots = await Db(d => d.RepositorySnapshots.ToListAsync(Ct));
        Assert.Equal(3, snapshots.Count);
        var apiId = await Db(d => d.Repositories.Where(r => r.Name == "api").Select(r => r.Id).SingleAsync(Ct));
        var latest = snapshots.Single(s => s.RepositoryId == apiId);
        Assert.Equal((2, CiState.Passing), (latest.OpenIssues, latest.CiState));
        Assert.NotNull((await Get<SyncView>(admin, "/api/sync")).DataFrom);
    }
}

public sealed class AutomaticRunTests(PostgresServer postgres) : HistoryTest(postgres)
{
    protected override bool AutomaticSync => true;

    [Fact]
    public async Task A_run_starts_by_itself_once_an_organisation_is_connected()
    {
        await ConnectAsync();
        app.Services.GetRequiredService<ISyncSignal>().Wake();
        var run = await FinishedAsync();
        Assert.Equal((true, SyncState.Succeeded), (run.Kind != SyncKind.Manual, run.State));
        Assert.True(run.IsFull);

        // Nothing is due until the next daily time.
        app.Services.GetRequiredService<ISyncSignal>().Wake();
        await Task.Delay(500, Ct);
        Assert.Equal(run.Id, (await Get<SyncView>(admin, "/api/sync")).Latest!.Id);
    }

    [Fact]
    public async Task A_broken_schedule_does_not_stop_runs_started_by_hand()
    {
        await Db(d =>
        {
            d.Settings.Add(new Setting { Key = SettingCatalogue.DailySyncTime, Value = "not a time" });
            d.Settings.Add(new Setting { Key = SettingCatalogue.TimeZone, Value = "Nowhere/Unknown" });
            return d.SaveChangesAsync(Ct);
        });
        await ConnectAsync();
        var run = await SyncAsync();
        Assert.Equal((SyncKind.Manual, SyncState.Succeeded), (run.Kind, run.State));
    }
}
