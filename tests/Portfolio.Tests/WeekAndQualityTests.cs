using System.Net;
using Portfolio.Api;
using Portfolio.Application;
using Portfolio.Domain;
using static Portfolio.Tests.FakePortfolio;

namespace Portfolio.Tests;

public sealed class WeekAndQualityTests(PostgresServer postgres) : DiscoveryTest(postgres)
{
    private static readonly StatusChange[] Usual = [new("To do", StatusCategory.ToDo, null), new("In progress", StatusCategory.Wip, FlowActivity.Active),
        new("Delivered", StatusCategory.Wip, FlowActivity.Waiting), new("Done", StatusCategory.Done, null)];
    private static readonly string Week = Day.ToString("yyyy-MM-dd");

    [Fact]
    public async Task A_week_shows_what_moved_and_follows_access()
    {
        var (_, board) = await ConnectAsync();
        board.Statuses = ["To do", "In progress", "Delivered", "Done"];
        board.Cards[0] = board.Cards[0] with { Status = "Delivered" };
        // Day is Tuesday 1 December 2026.
        GitHub.History["I_1"] = [new("E1", board.Id, null, "To do", Day.AddDays(-20)), new("E2", board.Id, "To do", "In progress", Day.AddDays(-6)), new("E3", board.Id, "In progress", "Delivered", Day)];
        await SyncAsync();
        (await Put(admin, "/api/statuses", new SaveStatuses(null, null, Usual))).EnsureSuccessStatusCode();

        var view = await Get<ChangesView>(admin, $"/api/changes?week={Week}");
        Assert.Equal((new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 6), false), (view.Monday, view.Sunday, view.IsRunning));
        var roadmap = Assert.Single(view.Boards);
        Assert.Equal(("Roadmap", "acme"), (roadmap.Title, roadmap.Organisation));
        Assert.Equal(["Hidden board"], view.Quiet);
        var card = Assert.Single(roadmap.Cards);
        Assert.Equal(("In progress", "Delivered", new CardChange(ChangeKind.Delivered, Day, false)), (card.StatusBefore, card.StatusAfter, Assert.Single(card.Changes)));
        ChangeCount Total(ChangesView v, ChangeKind kind) => v.Totals.Single(t => t.Kind == kind);
        Assert.Equal((1, 0, 0), (Total(view, ChangeKind.Delivered).Cards, Total(view, ChangeKind.Delivered).InBulk, Total(view, ChangeKind.Delivered).Before));
        Assert.Equal((0, 1), (Total(view, ChangeKind.Started).Cards, Total(view, ChangeKind.Started).Before));
        // The fake board has all cards added thirty days before Day.
        var added = await Get<ChangesView>(admin, $"/api/changes?week={Day.AddDays(-30):yyyy-MM-dd}");
        Assert.Equal((4, 2), (Total(added, ChangeKind.Added).Cards, added.Boards.Count));

        // Without a week: the last full one. The running week can be asked for, a later one not.
        var last = await Get<ChangesView>(admin, "/api/changes");
        Assert.False(last.IsRunning);
        Assert.True((await Get<ChangesView>(admin, $"/api/changes?week={last.Monday.AddDays(7):yyyy-MM-dd}")).IsRunning);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"/api/changes?week={last.Monday.AddDays(14):yyyy-MM-dd}", Ct)).StatusCode);

        // The private board and the card from the private repository stay hidden.
        var (_, viewer) = await app.UserAsync(admin, "viewer-one", Role.Viewer);
        Assert.Empty((await Get<ChangesView>(viewer, $"/api/changes?week={Week}")).Quiet);
        await GrantAsync("viewer-one", new AccessGrant(acme, false));
        var seen = await Get<ChangesView>(viewer, $"/api/changes?week={Day.AddDays(-30):yyyy-MM-dd}");
        Assert.Equal((2, 0), (Assert.Single(seen.Boards).Cards.Count, seen.Quiet.Count));
        var hidden = (await Get<List<ProjectView>>(admin, "/api/projects")).Single(p => p.Title == "Hidden board").Id;
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync($"/api/changes?project={hidden}", Ct)).StatusCode);
    }

    [Fact]
    public async Task A_move_that_GitHub_gives_no_date_is_named_but_not_counted()
    {
        var (_, board) = await ConnectAsync();
        board.Statuses = ["To do", "In progress", "Delivered", "Done"];
        // GitHub knows the card only in To do, and the board has it in Done.
        board.Cards[0] = board.Cards[0] with { Status = "Done" };
        GitHub.History["I_1"] = [new("E1", board.Id, null, "To do", Day.AddDays(-20))];
        await SyncAsync();
        (await Put(admin, "/api/statuses", new SaveStatuses(null, null, Usual))).EnsureSuccessStatusCode();
        var week = await Get<ChangesView>(admin, $"/api/changes?week={DateTime.UtcNow:yyyy-MM-dd}");
        Assert.Equal((1, 0), (week.Undated, week.Boards.Count));
        // The same card in the other reports: done, but not in this week or sprint.
        var report = (await Get<FlowView>(admin, $"/api/flow?project={(await Get<List<ProjectView>>(admin, "/api/projects")).Single(p => p.Title == "Roadmap").Id}")).Report;
        // Two other cards were already done when first seen.
        Assert.Equal((0, 3), (report.Completed, report.CompletionUnknown));
        var sprint = (await Get<SprintReportView>(admin, $"/api/sprints?project={(await Get<List<ProjectView>>(admin, "/api/projects")).Single(p => p.Title == "Roadmap").Id}")).Report.Sprints[^1];
        Assert.Equal((0, 0, 1), (sprint.Delivered.Count, sprint.Done.Count, sprint.Undated.Count));
        var card = (await Get<QualityView>(admin, "/api/data-quality")).Cards.Single(c => c.Repository == "acme/api");
        Assert.Equal(([QualityProblem.OpenInDone], true), (card.Problems.ToArray(), card.DaysAreMinimum), EqualityComparer<(QualityProblem[], bool)>.Create((a, b) => a.Item1.SequenceEqual(b.Item1) && a.Item2 == b.Item2));
    }

    [Fact]
    public async Task Problems_are_listed_per_card_and_per_board_and_follow_access()
    {
        var (_, board) = await ConnectAsync();
        board.Statuses = ["To do", "In progress", "Delivered", "Done"];
        board.Cards[0] = board.Cards[0] with { Status = "In progress", Iteration = "it1" };
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        board.Iterations = [("it1", "Sprint 1", today.AddDays(-30), 14)];
        GitHub.History["I_1"] = [new("E1", board.Id, null, "To do", DateTimeOffset.UtcNow.AddDays(-20)), new("E2", board.Id, "To do", "In progress", DateTimeOffset.UtcNow.AddDays(-10))];
        await SyncAsync();

        // Nothing has a meaning yet. The archived card and the one that could not be read are not checked.
        var before = await Get<QualityView>(admin, "/api/data-quality");
        Assert.Equal((90, 3), (before.LongDays, before.Cards.Count));
        Assert.All(before.Cards, c => Assert.Equal([QualityProblem.UnknownStatus], c.Problems));
        (await Put(admin, "/api/statuses", new SaveStatuses(null, null, Usual))).EnsureSuccessStatusCode();

        // One problem of the board, not one per card.
        var view = await Get<QualityView>(admin, "/api/data-quality");
        var roadmap = view.Boards.Single(b => b.Title == "Roadmap");
        Assert.Equal((2, today.AddDays(-17)), (roadmap.Cards, roadmap.SprintsEndedOn!.Value));
        Assert.Null(view.Boards.Single(b => b.Title == "Hidden board").SprintsEndedOn);
        // The private card is done on the board and open on GitHub.
        Assert.Equal(("Hidden title", "acme/secret", false), view.Cards.Select(c => (c.Title, c.Repository, c.IsClosed)).Single());
        Assert.Equal([QualityProblem.OpenInDone], view.Cards[0].Problems);

        // With a next sprint, the card should have moved along. The number of days is a setting.
        board.Iterations = [("it2", "Sprint 2", today.AddDays(-5), 14), ("it1", "Sprint 1", today.AddDays(-30), 14)];
        board.Updated = Day.AddHours(1);
        await SyncAsync();
        (await Put(admin, $"/api/settings/{SettingCatalogue.LongDays}", new SetSetting("9"))).EnsureSuccessStatusCode();
        view = await Get<QualityView>(admin, "/api/data-quality");
        Assert.Null(view.Boards.Single(b => b.Title == "Roadmap").SprintsEndedOn);
        var card = view.Cards.Single(c => c.Repository == "acme/api");
        Assert.Equal((9, "In progress", 10, false), (view.LongDays, card.Status, (int)card.Days!.Value, card.DaysAreMinimum));
        Assert.Equal([QualityProblem.LongInDevelopment, QualityProblem.EndedSprint], card.Problems);

        var (_, viewer) = await app.UserAsync(admin, "viewer-one", Role.Viewer);
        Assert.Empty((await Get<QualityView>(viewer, "/api/data-quality")).Boards);
        await GrantAsync("viewer-one", new AccessGrant(acme, false));
        var seen = await Get<QualityView>(viewer, "/api/data-quality");
        Assert.Equal(["Roadmap"], seen.Boards.Select(b => b.Title));
        Assert.Equal(["acme/api"], seen.Cards.Select(c => c.Repository));
    }
}
