using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Portfolio.Application;
using Portfolio.Domain;
using static Portfolio.Tests.FakePortfolio;

namespace Portfolio.Tests;

public sealed class FlowTests(PostgresServer postgres) : DiscoveryTest(postgres)
{
    private const string Period = "from=2026-11-02&to=2026-12-06";
    private long roadmap;
    private long hidden;

    /// <summary>I_1 went through WIP and is DONE on the roadmap, but still TO DO on the hidden board. I_2 is DONE on the roadmap.</summary>
    private async Task PrepareAsync()
    {
        var (_, board) = await ConnectAsync();
        board.Cards[0] = board.Cards[0] with { Status = "Done" };
        GitHub.History["I_1"] = [new("E1", "P_acme_1", null, "To do", Day.AddDays(-20)), new("E2", "P_acme_1", "To do", "In progress", Day.AddDays(-10)), new("E3", "P_acme_1", "In progress", "Done", Day.AddDays(-2))];
        GitHub.History["I_2"] = [new("E4", "P_acme_1", null, "In progress", Day.AddDays(-6)), new("E5", "P_acme_1", "In progress", "Done", Day.AddDays(-1))];
        await SyncAsync();
        roadmap = await Db(d => d.Projects.Where(p => p.Title == "Roadmap").Select(p => p.Id).SingleAsync(Ct));
        hidden = await Db(d => d.Projects.Where(p => p.Title == "Hidden board").Select(p => p.Id).SingleAsync(Ct));
    }

    private static readonly StatusChange[] Usual =
        [new("To do", StatusCategory.ToDo, null), new("In progress", StatusCategory.Wip, FlowActivity.Active), new("✅ Done", StatusCategory.Done, FlowActivity.Active)];

    private Task<FlowView> FlowAsync(HttpClient client, string filter = "") => Get<FlowView>(client, $"/api/flow?{Period}{filter}");

    [Fact]
    public async Task Figures_follow_the_status_mapping_on_each_level()
    {
        await PrepareAsync();
        var (_, editor) = await app.UserAsync(admin, "editor-one", Role.Editor);
        await GrantAsync("editor-one", new AccessGrant(acme, true));

        // Nothing is mapped yet: everything is left out and named.
        var unmapped = await FlowAsync(admin);
        Assert.Equal((0, 3), (unmapped.Report.Completed, unmapped.Report.Unmapped));
        var statuses = await Get<StatusLevelView>(editor, $"/api/statuses?organisationId={acme}");
        Assert.Equal((MappingLevel.Organisation, true, 3), (statuses.Level, statuses.CanEdit, statuses.NeedsDecision));
        var done = statuses.Statuses.Single(s => s.Key == "done");
        Assert.Equal((true, 3, new Mapping(StatusCategory.Done, null)), (done.IsOnBoard, done.Items, done.Suggestion!));
        Assert.False(statuses.Statuses.Single(s => s.Key == "in progress").IsOnBoard);

        // The effect is shown before saving, and previewing saves nothing.
        var preview = await Post(editor, "/api/statuses/preview", new SaveStatuses(acme, null, Usual));
        preview.EnsureSuccessStatusCode();
        var effect = (await preview.Content.ReadFromJsonAsync<StatusPreview>(App.Json, Ct))!;
        Assert.Equal((new FlowSummary(0, null, null, 3), 1, 0), (effect.Before, effect.After.Completed, effect.After.Unmapped));
        Assert.Equal(0, await Db(d => d.StatusMappings.CountAsync(Ct)));

        (await Put(editor, "/api/statuses", new SaveStatuses(acme, null, Usual))).EnsureSuccessStatusCode();
        Assert.Equal(1, await Db(d => d.AuditEntries.CountAsync(a => a.Action == "status.map", Ct)));
        // Organisation level: I_1 is still TO DO on the hidden board, so only I_2 is completed.
        var organisation = await FlowAsync(admin, $"&organisation={acme}");
        Assert.Equal((false, 1, 0), (organisation.IsProjectLevel, organisation.Report.Completed, organisation.Report.Unmapped));
        // Project level: each board on its own. Every time used comes from GitHub history.
        var project = await FlowAsync(admin, $"&project={roadmap}");
        Assert.Equal((true, 2, 2, 2), (project.IsProjectLevel, project.Report.Completed, project.Report.CycleCoverage.Used, project.Report.CycleCoverage.Total));
        Assert.Equal(MetricQuality.GitHubHistory, project.Report.CycleQuality);
        Assert.Equal(1, project.Report.Throughput.Single(w => w.Week == new DateOnly(2026, 11, 23)).Count);
        // The secret issue was DONE when first seen on 1 November, so its completion time is unknown. It counts against coverage only in a period with that day.
        var withFirstSeen = await Get<FlowView>(admin, $"/api/flow?from=2026-10-26&to=2026-12-06&project={roadmap}");
        Assert.Equal((2, 3, MetricQuality.Incomplete), (withFirstSeen.Report.CycleCoverage.Used, withFirstSeen.Report.CycleCoverage.Total, withFirstSeen.Report.CycleQuality));
        Assert.Equal(1, withFirstSeen.Report.CycleCoverage.Reasons[LeftOut.UnknownCompletion]);

        var items = await Get<List<FlowItemView>>(admin, $"/api/flow/items?metric=CycleTime&project={roadmap}&from=2026-10-26&to=2026-12-06");
        Assert.Equal([8.0, 5.0], items.Where(i => i.LeftOut is null).Select(i => i.CycleDays!.Value).Order().Reverse());
        Assert.Equal(("Hidden title", LeftOut.UnknownCompletion), (items[^1].Title, items[^1].LeftOut!.Value));
        Assert.Equal(2, (await Get<List<FlowItemView>>(admin, $"/api/flow/items?metric=CycleTime&project={roadmap}&{Period}")).Count);

        // A project can map a status differently, and return to what it inherits.
        (await Put(editor, "/api/statuses", new SaveStatuses(null, roadmap, [new("done", StatusCategory.Wip, FlowActivity.Waiting)]))).EnsureSuccessStatusCode();
        Assert.Equal(0, (await FlowAsync(admin, $"&project={roadmap}")).Report.Completed);
        var own = (await Get<StatusLevelView>(editor, $"/api/statuses?projectId={roadmap}")).Statuses.Single(s => s.Key == "done");
        Assert.Equal((new Mapping(StatusCategory.Wip, FlowActivity.Waiting), new Mapping(StatusCategory.Done, null), MappingLevel.Organisation), (own.Own!, own.Inherited!, own.InheritedFrom!.Value));
        (await Put(editor, "/api/statuses", new SaveStatuses(null, roadmap, [new("done", null, null)]))).EnsureSuccessStatusCode();
        Assert.Equal(2, (await FlowAsync(admin, $"&project={roadmap}")).Report.Completed);

        // An archived card no longer holds back completion: I_1 is now completed at organisation level too.
        GitHub.Boards[1].Cards[0] = GitHub.Boards[1].Cards[0] with { Archived = true, Updated = DateTimeOffset.UtcNow };
        GitHub.Boards[1].Updated = DateTimeOffset.UtcNow;
        await SyncAsync();
        Assert.Equal(2, (await FlowAsync(admin, $"&organisation={acme}")).Report.Completed);
    }

    [Fact]
    public async Task A_period_must_be_reasonable()
    {
        await PrepareAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/flow?from=1999-12-31&to=2000-02-01", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/flow?from=2020-01-01&to=2026-12-01", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/flow/items?metric=Completed&from=0001-01-01", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/flow?from=2022-01-01&to=2026-12-01", Ct)).StatusCode);
    }

    [Fact]
    public async Task Only_administrators_map_for_the_whole_portfolio_and_viewers_map_nothing()
    {
        await PrepareAsync();
        var (_, editor) = await app.UserAsync(admin, "editor-one", Role.Editor);
        var (_, viewer) = await app.UserAsync(admin, "viewer-one", Role.Viewer);
        await GrantAsync("editor-one", new AccessGrant(acme, true));
        await GrantAsync("viewer-one", new AccessGrant(acme, true));

        Assert.False((await Get<StatusLevelView>(editor, "/api/statuses")).CanEdit);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(editor, "/api/statuses", new SaveStatuses(null, null, Usual))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(viewer, "/api/statuses", new SaveStatuses(acme, null, Usual))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(viewer, "/api/statuses/preview", new SaveStatuses(acme, null, Usual))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(editor, "/api/statuses", new SaveStatuses(acme, roadmap, Usual))).StatusCode);

        (await Put(admin, "/api/statuses", new SaveStatuses(null, null, Usual))).EnsureSuccessStatusCode();
        Assert.Equal(1, (await FlowAsync(viewer)).Report.Completed);

        // Without private access, the organisation's level is read-only: it also applies to private boards. A public project can be mapped.
        var (_, publicEditor) = await app.UserAsync(admin, "editor-two", Role.Editor);
        await GrantAsync("editor-two", new AccessGrant(acme, false));
        Assert.False((await Get<StatusLevelView>(publicEditor, $"/api/statuses?organisationId={acme}")).CanEdit);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(publicEditor, "/api/statuses", new SaveStatuses(acme, null, Usual))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(publicEditor, "/api/rules", new NewRule(acme, null, RulePurpose.Blocked, RuleMatch.Label, "blocked", null, 1))).StatusCode);
        (await Put(publicEditor, "/api/statuses", new SaveStatuses(null, roadmap, Usual))).EnsureSuccessStatusCode();
        var inherited = (await Get<StatusLevelView>(viewer, $"/api/statuses?organisationId={acme}")).Statuses.Single(s => s.Key == "done");
        Assert.Equal((null, MappingLevel.Portfolio), (inherited.Own, inherited.InheritedFrom!.Value));
    }

    [Fact]
    public async Task Work_on_boards_and_in_repositories_a_user_may_not_see_is_left_out()
    {
        await PrepareAsync();
        (await Put(admin, "/api/statuses", new SaveStatuses(null, null, Usual))).EnsureSuccessStatusCode();
        var (_, viewer) = await app.UserAsync(admin, "viewer-one", Role.Viewer);
        await GrantAsync("viewer-one", new AccessGrant(acme, false));

        // Without the hidden board, I_1 is completed too; the secret issue is left out.
        var report = (await FlowAsync(viewer)).Report;
        Assert.Equal((2, 2, 2), (report.Completed, report.CycleCoverage.Used, report.CycleCoverage.Total));
        var items = await Get<List<FlowItemView>>(viewer, $"/api/flow/items?metric=CycleTime&{Period}");
        Assert.DoesNotContain(items, i => i.Title == "Hidden title");
        // Board names are sent for the search. An item that is also on a hidden board does not give that board away.
        (await Put(admin, "/api/statuses", new SaveStatuses(null, hidden, [new("to do", StatusCategory.Wip, FlowActivity.Active)]))).EnsureSuccessStatusCode();
        var both = Assert.Single(await Get<List<FlowItemView>>(admin, "/api/flow/items?metric=InProgress"), i => i.Projects.Contains("Hidden board"));
        Assert.Contains("Roadmap", both.Projects);
        Assert.Equal(["Roadmap"], items.Single(i => i.WorkItemId == both.WorkItemId).Projects);
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync($"/api/flow?project={hidden}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync($"/api/statuses?projectId={hidden}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Rules_give_work_types_and_mark_blocked_work()
    {
        await PrepareAsync();
        (await Put(admin, "/api/statuses", new SaveStatuses(null, null, Usual))).EnsureSuccessStatusCode();
        var (_, editor) = await app.UserAsync(admin, "editor-one", Role.Editor);
        await GrantAsync("editor-one", new AccessGrant(acme, true));

        var added = await Post(editor, "/api/rules", new NewRule(acme, null, RulePurpose.WorkType, RuleMatch.Label, " Imported ", "Migration", 1));
        added.EnsureSuccessStatusCode();
        var rule = Assert.Single((await added.Content.ReadFromJsonAsync<List<RuleView>>(App.Json, Ct))!);
        Assert.Equal((MappingLevel.Organisation, "Imported"), (rule.Level, rule.MatchValue));
        Assert.Equal(new Dictionary<string, int> { ["Migration"] = 1, [FlowRules.Unclassified] = 1 }, (await FlowAsync(admin, $"&project={roadmap}")).Report.WorkTypes);

        Assert.Equal(HttpStatusCode.Forbidden, (await Post(editor, "/api/rules", new NewRule(null, null, RulePurpose.Blocked, RuleMatch.Label, "blocked", null, 1))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(editor, "/api/rules", new NewRule(acme, null, RulePurpose.WorkType, RuleMatch.Label, "bug", " ", 1))).StatusCode);

        (await editor.DeleteAsync($"/api/rules/{rule.Id}", Ct)).EnsureSuccessStatusCode();
        Assert.Empty(await Get<List<RuleView>>(editor, "/api/rules"));
        Assert.Equal(2, await Db(d => d.AuditEntries.CountAsync(a => a.Action.StartsWith("rule."), Ct)));
    }
}
