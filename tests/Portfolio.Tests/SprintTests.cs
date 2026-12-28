using System.Net;
using Microsoft.EntityFrameworkCore;
using Portfolio.Api;
using Portfolio.Application;
using Portfolio.Domain;
using static Portfolio.Tests.FakePortfolio;

namespace Portfolio.Tests;

public sealed class SprintTests(PostgresServer postgres) : DiscoveryTest(postgres)
{
    private static readonly StatusChange[] Usual = [new("To do", StatusCategory.ToDo, null), new("In progress", StatusCategory.Wip, FlowActivity.Active),
        new("Delivered", StatusCategory.Wip, FlowActivity.Waiting), new("Done", StatusCategory.Done, null)];

    [Fact]
    public async Task A_board_with_iterations_gets_a_sprint_report_that_follows_access()
    {
        var (api, board) = await ConnectAsync();
        // Day is 1 December 2026. The iteration of that week, and the one before.
        board.Statuses = ["To do", "In progress", "Delivered", "Done"];
        board.Iterations = [("it2", "Sprint 2", new(2026, 11, 30), 14), ("it1", "Sprint 1", new(2026, 11, 16), 14)];
        board.Cards[0] = board.Cards[0] with { Status = "Delivered", Iteration = "it1" };
        // The other board has the iterations GitHub makes by itself, without any card in them.
        GitHub.Boards[1].Iterations = [("t2", "Iteration 2", new(2024, 9, 4), 14), ("t1", "Iteration 1", new(2024, 8, 21), 14)];
        GitHub.History["I_1"] = [new("E1", board.Id, null, "To do", Day.AddDays(-20)), new("E2", board.Id, "To do", "In progress", Day.AddDays(-10)), new("E3", board.Id, "In progress", "Delivered", Day.AddDays(-4))];
        await SyncAsync();
        (await Put(admin, "/api/statuses", new SaveStatuses(null, null, Usual))).EnsureSuccessStatusCode();
        var projects = await Get<List<ProjectView>>(admin, "/api/projects");
        var (roadmap, hidden) = (projects.Single(p => p.Title == "Roadmap"), projects.Single(p => p.Title == "Hidden board"));
        Assert.Equal((true, false), (roadmap.HasIterations, hidden.HasIterations));

        var report = await Get<SprintReportView>(admin, $"/api/sprints?project={roadmap.Id}");
        Assert.True(report.HasIterations);
        Assert.Equal([SprintStage.Backlog, SprintStage.Development, SprintStage.Delivered, SprintStage.Done], report.Statuses.Select(s => s.Stage));
        Assert.Equal(["Sprint 1", "Sprint 2"], report.Report.Sprints.Select(s => s.Period.Title));
        var first = report.Report.Sprints[0];
        var item = report.Items.Single(i => i.DevelopmentDays is not null);
        Assert.Equal((6.0, SprintStage.Delivered), (item.DevelopmentDays!.Value, item.Stage));
        Assert.Equal((new[] { item.WorkItemId }, 1, 1), (first.Delivered.ToArray(), first.Started.Count, first.PlannedDelivered.Count), EqualityComparer<(long[], int, int)>.Create((a, b) => a.Item1.SequenceEqual(b.Item1) && a.Item2 == b.Item2 && a.Item3 == b.Item3));

        Assert.Equal(["To do", "In progress", "Delivered"], report.Columns.Select(c => c.Name));
        Assert.All(report.Columns, c => Assert.Equal(2, c.Sprints.Count));
        Assert.Equal(6.0, item.ColumnDays[1]);
        Assert.NotNull(item.LastActivityAt);
        Assert.Empty(item.Attention);

        // A label that means blocked puts the item on the list for today, and the number of days follows the setting.
        Assert.Equal(7, report.StalledDays);
        (await Put(admin, $"/api/settings/{SettingCatalogue.StalledDays}", new SetSetting("3"))).EnsureSuccessStatusCode();
        await Db(async d => { d.ClassificationRules.Add(new ClassificationRule { Purpose = RulePurpose.Blocked, MatchOn = RuleMatch.Label, MatchValue = "Imported", Result = "", ProjectId = roadmap.Id }); return await d.SaveChangesAsync(Ct); });
        report = await Get<SprintReportView>(admin, $"/api/sprints?project={roadmap.Id}");
        Assert.Equal(3, report.StalledDays);
        Assert.Equal([AttentionReason.Blocked], report.Items.Single(i => i.WorkItemId == item.WorkItemId).Attention);

        // A board without used iterations gets fixed periods, and a board a user may not see gets nothing.
        var fixedPeriods = await Get<SprintReportView>(admin, $"/api/sprints?project={hidden.Id}");
        Assert.False(fixedPeriods.HasIterations);
        Assert.Equal(26, fixedPeriods.Report.Sprints.Count);
        var (_, viewer) = await app.UserAsync(admin, "viewer-one", Role.Viewer);
        await GrantAsync("viewer-one", new AccessGrant(acme, false));
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync($"/api/sprints?project={hidden.Id}", Ct)).StatusCode);
        Assert.DoesNotContain((await Get<SprintReportView>(viewer, $"/api/sprints?project={roadmap.Id}")).Items, i => i.Title == "Hidden title");

        // A project can say that development is not finished in a status.
        (await Put(admin, "/api/statuses", new SaveStatuses(null, roadmap.Id, [new("delivered", StatusCategory.Wip, FlowActivity.Waiting, false)]))).EnsureSuccessStatusCode();
        report = await Get<SprintReportView>(admin, $"/api/sprints?project={roadmap.Id}");
        Assert.Equal(SprintStage.Development, report.Statuses.Single(s => s.Name == "Delivered").Stage);
        Assert.Empty(report.Report.Sprints[0].Delivered);
    }

    [Fact]
    public async Task A_card_that_moves_to_the_next_iteration_stays_planned_in_the_one_it_was_in()
    {
        var (_, board) = await ConnectAsync();
        var start = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-3);
        board.Iterations = [("it2", "Next", start.AddDays(14), 14), ("it1", "Now", start, 14)];
        board.Cards[0] = board.Cards[0] with { Iteration = "it1" };
        await SyncAsync();
        board.Cards[0] = board.Cards[0] with { Iteration = "it2" };
        board.Updated = Day.AddHours(1);
        await SyncAsync();
        var rows = await Db(d => (from p in d.PlannedItems join i in d.ProjectIterations on p.IterationId equals i.Id orderby i.StartDate select new { i.Title, Removed = p.RemovedAt != null }).ToListAsync(Ct));
        Assert.Equal([("Now", true), ("Next", false)], rows.Select(r => (r.Title, r.Removed)));

        (await Put(admin, "/api/statuses", new SaveStatuses(null, null, Usual))).EnsureSuccessStatusCode();
        var id = (await Get<List<ProjectView>>(admin, "/api/projects")).Single(p => p.Title == "Roadmap").Id;
        // The next sprint has not begun, so it is not in the report yet.
        Assert.Single((await Get<SprintReportView>(admin, $"/api/sprints?project={id}")).Report.Sprints.Single().Planned);

        // An iteration that is deleted on GitHub leaves the report.
        board.Iterations.RemoveAt(1);
        board.Updated = Day.AddHours(2);
        await SyncAsync();
        Assert.Empty((await Get<SprintReportView>(admin, $"/api/sprints?project={id}")).Report.Sprints);
    }

    [Fact]
    public async Task Cards_that_enter_leave_and_come_back_change_the_scope_of_a_running_sprint()
    {
        var (_, board) = await ConnectAsync();
        // The first day was yesterday, so the first synchronisation fixes the start.
        var start = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-1);
        board.Iterations = [("it2", "Next", start.AddDays(14), 14), ("it1", "Now", start, 14)];
        async Task<SprintFigures> NextAsync(string? first, string? second)
        {
            (board.Cards[0], board.Cards[1]) = (board.Cards[0] with { Iteration = first }, board.Cards[1] with { Iteration = second });
            board.Updated = board.Updated.AddHours(1);
            await SyncAsync();
            var id = (await Get<List<ProjectView>>(admin, "/api/projects")).Single(p => p.Title == "Roadmap").Id;
            return (await Get<SprintReportView>(admin, $"/api/sprints?project={id}")).Report.Sprints.Single();
        }
        await SyncAsync();
        (await Put(admin, "/api/statuses", new SaveStatuses(null, null, Usual))).EnsureSuccessStatusCode();
        await Db(d => d.ProjectIterations.ExecuteUpdateAsync(x => x.SetProperty(i => i.ScopeFixedAt, (DateTimeOffset?)null), Ct));

        var sprint = await NextAsync("it1", null);
        Assert.Equal((ScopeState.Recorded, 1, 0, 0), (sprint.Scope, sprint.ScopeAtStart.Count, sprint.ScopeAdded.Count, sprint.ScopeRemoved.Count));
        sprint = await NextAsync("it2", "it1");
        Assert.Equal((1, 1, 1), (sprint.ScopeAtStart.Count, sprint.ScopeAdded.Count, sprint.ScopeRemoved.Count));
        Assert.Equal(sprint.ScopeAtStart, sprint.ScopeRemoved);
        sprint = await NextAsync("it1", "it1");
        Assert.Equal((1, 1, 0), (sprint.ScopeAtStart.Count, sprint.ScopeAdded.Count, sprint.ScopeRemoved.Count));
        Assert.Equal(2, sprint.Planned.Count);
        // Three stays in this sprint, of which one ended; the next sprint had one.
        Assert.Equal((4, 2), (await Db(d => d.PlannedItems.CountAsync(Ct)), await Db(d => d.PlannedItems.CountAsync(p => p.RemovedAt != null, Ct))));

        // An unchanged board is not read again, but it does fix the start: nothing changed. The next sprint has not begun.
        await Db(d => d.ProjectIterations.ExecuteUpdateAsync(x => x.SetProperty(i => i.ScopeFixedAt, (DateTimeOffset?)null), Ct));
        await SyncAsync();
        Assert.Equal([("Next", false), ("Now", true)], (await Db(d => d.ProjectIterations.OrderBy(i => i.Title).ToListAsync(Ct))).Select(i => (i.Title, i.ScopeFixedAt != null)));
    }
}
