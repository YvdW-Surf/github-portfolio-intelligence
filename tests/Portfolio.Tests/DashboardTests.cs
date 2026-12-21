using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Portfolio.Application;
using Portfolio.Domain;
using static Portfolio.Tests.FakePortfolio;

namespace Portfolio.Tests;

public sealed class DashboardTests(PostgresServer postgres) : DiscoveryTest(postgres)
{
    [Fact]
    public async Task Views_and_layouts_are_personal()
    {
        await ConnectAsync();
        var (_, viewer) = await app.UserAsync(admin, "viewer-one", Role.Viewer);

        var views = await (await Post(viewer, "/api/views", new NewView(" Failing CI ", "/repositories", "?ci=Failing&scope=counted"))).Content.ReadFromJsonAsync<List<ViewView>>(App.Json, Ct);
        Assert.Equal(new ViewView(views![0].Id, "Failing CI", "/repositories", "ci=Failing&scope=counted"), Assert.Single(views));
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(viewer, "/api/views", new NewView("failing ci", "/flow", ""))).StatusCode);
        foreach (var page in new[] { "https://elsewhere.test/", "//elsewhere.test", "/flow?x=1", "", "flow" })
            Assert.Equal(HttpStatusCode.BadRequest, (await Post(viewer, "/api/views", new NewView("Other", page, ""))).StatusCode);

        // Someone else sees none of it and cannot remove it.
        Assert.Empty(await Get<List<ViewView>>(admin, "/api/views"));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync($"/api/views/{views[0].Id}", Ct)).StatusCode);
        (await viewer.DeleteAsync($"/api/views/{views[0].Id}", Ct)).EnsureSuccessStatusCode();
        Assert.Empty(await Get<List<ViewView>>(viewer, "/api/views"));

        Assert.Empty((await Get<DashboardLayout>(viewer, "/api/layout")).Widgets);
        var layout = new DashboardLayout([new("ci", false), new("attention", true)]);
        (await Put(viewer, "/api/layout", layout)).EnsureSuccessStatusCode();
        Assert.Equal(layout.Widgets, (await Get<DashboardLayout>(viewer, "/api/layout")).Widgets);
        Assert.Empty((await Get<DashboardLayout>(admin, "/api/layout")).Widgets);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(viewer, "/api/layout", new DashboardLayout([new("ci", false), new("ci", true)]))).StatusCode);
        (await Put(viewer, "/api/layout", new DashboardLayout([]))).EnsureSuccessStatusCode();
        Assert.Empty((await Get<DashboardLayout>(viewer, "/api/layout")).Widgets);
        Assert.Equal(0, await Db(d => d.AuditEntries.CountAsync(a => a.Action.StartsWith("view"), Ct)));
    }

    [Fact]
    public async Task A_work_item_shows_its_history_on_every_board_the_user_may_see()
    {
        var (_, board) = await ConnectAsync();
        board.Cards[0] = board.Cards[0] with { Status = "Done" };
        GitHub.History["I_1"] = [new("E1", "P_acme_1", null, "To do", Day.AddDays(-20)), new("E2", "P_acme_1", "To do", "Done", Day.AddDays(-2))];
        await SyncAsync();
        var issue = await Db(d => d.WorkItems.Where(w => w.GitHubId == "I_1").Select(w => w.Id).SingleAsync(Ct));
        var secret = await Db(d => d.WorkItems.Where(w => w.GitHubId == "I_9").Select(w => w.Id).SingleAsync(Ct));
        var pullRequest = await Db(d => d.WorkItems.Where(w => w.GitHubId == "PR_1").Select(w => w.Id).SingleAsync(Ct));

        var history = await Get<WorkItemHistoryView>(admin, $"/api/work-items/{issue}");
        Assert.Equal(["Hidden board", "Roadmap"], history.Cards.Select(c => c.ProjectTitle).Order());
        var roadmap = history.Cards.Single(c => c.ProjectTitle == "Roadmap");
        Assert.Equal(["To do", "Done"], roadmap.Periods.Select(p => p.Status));
        Assert.Equal((DataQuality.GitHubHistory, (StatusCategory?)null), (roadmap.Periods[0].Quality, roadmap.Periods[0].Category));
        Assert.Equal(LeftOut.Unmapped, history.Item.LeftOut);

        var (_, viewer) = await app.UserAsync(admin, "viewer-one", Role.Viewer);
        await GrantAsync("viewer-one", new AccessGrant(acme, false));
        Assert.Equal(["Roadmap"], (await Get<WorkItemHistoryView>(viewer, $"/api/work-items/{issue}")).Cards.Select(c => c.ProjectTitle));
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync($"/api/work-items/{secret}", Ct)).StatusCode);
        // Pull requests are not work items, as decided on 2026-12-21.
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/work-items/{pullRequest}", Ct)).StatusCode);
    }

    [Fact]
    public async Task A_repository_shows_its_workflows_runs_and_releases()
    {
        await ConnectAsync();
        await SyncAsync();
        var api = await Db(d => d.Repositories.Where(r => r.Name == "api").Select(r => r.Id).SingleAsync(Ct));
        var secret = await Db(d => d.Repositories.Where(r => r.Name == "secret").Select(r => r.Id).SingleAsync(Ct));

        var detail = await Get<RepositoryDetailView>(admin, $"/api/repositories/{api}");
        Assert.Equal(["Build", "Dependabot Updates"], detail.Workflows.Select(w => w.Name));
        var build = detail.Workflows[0];
        Assert.Equal((CiState.Passing, false, 2), (build.State, build.IsGitHubManaged, build.Runs.Count));
        Assert.Equal("skipped", build.Runs[0].Conclusion);
        Assert.True(detail.Workflows[1].IsGitHubManaged);
        Assert.Equal(["v1", "v2"], detail.Releases.Select(r => r.Tag).Order());

        var (_, viewer) = await app.UserAsync(admin, "viewer-one", Role.Viewer);
        await GrantAsync("viewer-one", new AccessGrant(acme, false));
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync($"/api/repositories/{secret}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Flow_figures_compare_with_the_period_before()
    {
        await ConnectAsync();
        await SyncAsync();
        var view = await Get<FlowView>(admin, "/api/flow?from=2026-11-02&to=2026-11-29");
        Assert.Equal((new DateOnly(2026, 10, 5), new DateOnly(2026, 11, 1)), (view.PreviousFrom, view.PreviousTo));
        Assert.Equal(0, view.Previous.Completed);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/flow/items?metric=Ageing", Ct)).StatusCode);
    }
}
