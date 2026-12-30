using System.Net;
using Microsoft.EntityFrameworkCore;
using Portfolio.Api;
using Portfolio.Application;
using Portfolio.Domain;
using static Portfolio.Tests.FakePortfolio;

namespace Portfolio.Tests;

/// <summary>Users with chosen projects. "Roadmap" is public and holds a card from a private repository; "Hidden board" is private.</summary>
public sealed class ProjectAccessTests(PostgresServer postgres) : DiscoveryTest(postgres)
{
    private Task<long> ProjectAsync(string title) => Db(d => d.Projects.Where(p => p.Title == title).Select(p => p.Id).SingleAsync(Ct));
    private Task<long> RepositoryAsync(string name) => Db(d => d.Repositories.Where(r => r.Name == name).Select(r => r.Id).SingleAsync(Ct));
    private AccessGrant Only(params long[] projects) => new(acme, false, projects);

    /// <summary>Every page that shows organisation data, as text. The lists of items behind each figure are part of it.</summary>
    private async Task<string> EverythingAsync(HttpClient client)
    {
        string[] pages = ["/api/organisations", "/api/overview", "/api/projects", "/api/repositories", "/api/relationships", "/api/relationships/shared-cards", "/api/tickets", "/api/tickets/missing-links", "/api/tickets/timeline", "/api/tickets/find?q=i", "/api/report", "/api/sync", "/api/flow", "/api/statuses", $"/api/statuses?organisationId={acme}",
            "/api/rules", "/api/repository-health", $"/api/repository-health/weights?organisationId={acme}", .. Enum.GetNames<FlowMetric>().Select(m => $"/api/flow/items?metric={m}")];
        return string.Concat(await Task.WhenAll(pages.Select(p => client.GetStringAsync(p, Ct))));
    }

    [Fact]
    public async Task A_user_with_one_chosen_project_sees_nothing_of_the_others()
    {
        var (_, board) = await ConnectAsync();
        board.Statuses = ["To do", "Done", "Only on Roadmap"];
        GitHub.Failing.Add("acme/docs issues");
        await SyncAsync();
        var (roadmap, hidden) = (await ProjectAsync("Roadmap"), await ProjectAsync("Hidden board"));
        (await Post(admin, "/api/rules", new NewRule(null, roadmap, RulePurpose.WorkType, RuleMatch.Label, "rule-of-roadmap", "Bug", 1))).EnsureSuccessStatusCode();
        var all = await EverythingAsync(admin);
        string[] others = ["Roadmap", "only on roadmap", "rule-of-roadmap", "secret", "Hidden title", "acme/docs"];
        Assert.All(others, text => Assert.Contains(text, all));

        var (_, viewer) = await app.UserAsync(admin, "viewer-one", Role.Viewer);
        await GrantAsync("viewer-one", Only(hidden));
        var seen = await EverythingAsync(viewer);
        Assert.Contains("Hidden board", seen);
        // The other board that holds the same issue is not even counted.
        Assert.Empty(await Get<List<SharedCards>>(viewer, "/api/relationships/shared-cards"));
        Assert.All(others, text => Assert.DoesNotContain(text, seen));

        // Totals and counts cover the chosen project and its one repository.
        var overview = await Get<OverviewView>(viewer, "/api/overview");
        Assert.Equal((1, 1, 1), (overview.Organisations, overview.Projects, overview.Repositories));
        Assert.Equal("api", Assert.Single(await Get<List<RepositoryView>>(viewer, "/api/repositories")).Name);
        var row = await ReportAsync(viewer);
        Assert.Equal((1, 1, 1, false, true), (row.Projects, row.BoardItems, row.Repositories, row.IncludesPrivate, row.SelectedProjectsOnly));
        Assert.True((await Get<SyncView>(viewer, "/api/sync")).Latest!.HiddenMessages > 0);

        // The issue is on both boards. Its history names only the chosen one.
        var issue = await Db(d => d.WorkItems.Where(w => w.GitHubId == "I_1").Select(w => w.Id).SingleAsync(Ct));
        Assert.Equal(["Hidden board"], (await Get<WorkItemHistoryView>(viewer, $"/api/work-items/{issue}")).Cards.Select(c => c.ProjectTitle));

        // Nor by an address with the number of something else.
        var other = await Db(d => d.WorkItems.Where(w => w.GitHubId == "I_9").Select(w => w.Id).SingleAsync(Ct));
        foreach (var path in new[] { $"/api/sprints?project={roadmap}", $"/api/flow?project={roadmap}", $"/api/flow/items?metric=InProgress&project={roadmap}", $"/api/statuses?projectId={roadmap}", $"/api/work-items/{other}",
            $"/api/repositories/{await RepositoryAsync("secret")}", $"/api/repositories/{await RepositoryAsync("docs")}" })
            Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync(path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync("/api/admin/projects", Ct)).StatusCode);
    }

    [Fact]
    public async Task A_chosen_project_shows_all_its_cards_but_not_the_private_repository_behind_them()
    {
        await ConnectAsync();
        await SyncAsync();
        var roadmap = await ProjectAsync("Roadmap");
        var (_, viewer) = await app.UserAsync(admin, "viewer-one", Role.Viewer);
        await GrantAsync("viewer-one", Only(roadmap));
        async Task<ProjectView> Board(HttpClient client) => (await Get<List<ProjectView>>(client, "/api/projects")).Single(p => p.Id == roadmap);
        Assert.Equal((await Board(admin)).Items, (await Board(viewer)).Items);
        Assert.Contains("Hidden title", await viewer.GetStringAsync("/api/flow/items?metric=Unmapped", Ct));
        Assert.Equal(["api"], (await Get<List<RepositoryView>>(viewer, "/api/repositories")).Select(r => r.Name));

        // A new project stays hidden until someone chooses it.
        GitHub.Boards.Add(new("acme", 3, "Brand new"));
        await SyncAsync();
        Assert.Single(await Get<List<ProjectView>>(viewer, "/api/projects"));
        Assert.Contains("Brand new", await admin.GetStringAsync("/api/projects", Ct));

        // Back to public data: the private card and the private board are out again, and the choice is gone.
        await GrantAsync("viewer-one", new AccessGrant(acme, false));
        Assert.Equal(3, (await Board(viewer)).Items);
        Assert.Equal(["Brand new", "Roadmap"], (await Get<List<ProjectView>>(viewer, "/api/projects")).Select(p => p.Title));
        Assert.Equal(0, await Db(d => d.Set<ProjectAccess>().CountAsync(Ct)));
    }

    [Fact]
    public async Task An_editor_with_chosen_projects_changes_only_those()
    {
        await ConnectAsync();
        await SyncAsync();
        var (roadmap, hidden, api) = (await ProjectAsync("Roadmap"), await ProjectAsync("Hidden board"), await RepositoryAsync("api"));
        var (_, editor) = await app.UserAsync(admin, "editor-one", Role.Editor);
        await GrantAsync("editor-one", Only(hidden));
        async Task<HttpStatusCode> Map(long? organisation, long? project) => (await Put(editor, "/api/statuses", new SaveStatuses(organisation, project, [new("To do", StatusCategory.ToDo, null)]))).StatusCode;
        Assert.Equal(HttpStatusCode.OK, await Map(null, hidden));
        Assert.Equal(HttpStatusCode.NotFound, await Map(null, roadmap));
        Assert.Equal(HttpStatusCode.Forbidden, await Map(acme, null));
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(editor, "/api/repository-health/weights", new SetHealthWeight(acme, RepositoryRole.Code, Health.Indicators[0], 5, true))).StatusCode);

        // Rejecting a link hides the repository, but not the cards, and it can be undone.
        async Task Decide(RelationshipDecision decision) => (await Put(editor, $"/api/relationships/{hidden}/{api}", new DecideRelationship(decision))).EnsureSuccessStatusCode();
        await Decide(RelationshipDecision.Rejected);
        Assert.Empty(await Get<List<RepositoryView>>(editor, "/api/repositories"));
        Assert.Equal(1, Assert.Single(await Get<List<ProjectView>>(editor, "/api/projects")).Items);
        Assert.Equal(RelationshipState.Rejected, Assert.Single(await Get<List<RelationshipView>>(editor, "/api/relationships")).State);
        await Decide(RelationshipDecision.None);
        Assert.Single(await Get<List<RepositoryView>>(editor, "/api/repositories"));
        Assert.Equal(HttpStatusCode.NotFound, (await Put(editor, $"/api/relationships/{hidden}/{await RepositoryAsync("docs")}", new DecideRelationship(RelationshipDecision.Added))).StatusCode);
    }

    [Fact]
    public async Task A_choice_is_checked_kept_and_recorded()
    {
        await ConnectAsync();
        await SyncAsync();
        var (roadmap, hidden) = (await ProjectAsync("Roadmap"), await ProjectAsync("Hidden board"));
        var lab = await app.OrganisationAsync("lab");
        Assert.Equal([("Hidden board", true), ("Roadmap", false)], (await Get<List<ProjectChoice>>(admin, "/api/admin/projects")).Select(p => (p.Title, p.IsPrivate)));
        var (user, _) = await app.UserAsync(admin, "viewer-one", Role.Viewer);
        Task<HttpResponseMessage> Set(params AccessGrant[] grants) => Put(admin, $"/api/admin/users/{user.Id}/access", new SetAccess(grants));
        async Task<AccessGrant> Kept() => Assert.Single((await Get<List<UserView>>(admin, "/api/admin/users")).Single(u => u.Id == user.Id).Access);

        (await Set(Only(hidden, roadmap))).EnsureSuccessStatusCode();
        (await Set(Only(hidden))).EnsureSuccessStatusCode();
        foreach (var wrong in new[] { Only(), Only(hidden, hidden), Only(999), new AccessGrant(lab, false, [hidden]), new AccessGrant(acme, true, [hidden]) })
            Assert.Equal(HttpStatusCode.BadRequest, (await Set(wrong)).StatusCode);
        Assert.Equal([hidden], (await Kept()).Projects!);

        // Another change to the user leaves the choice alone, and the audit log holds numbers, not the names of private projects.
        (await Put(admin, $"/api/admin/users/{user.Id}", new UpdateUser(Role.Editor, true))).EnsureSuccessStatusCode();
        Assert.Equal([hidden], (await Kept()).Projects!);
        var entry = await Db(d => d.AuditEntries.Where(a => a.Action == "user.access" && a.Subject == "viewer-one").OrderByDescending(a => a.Id).FirstAsync(Ct));
        Assert.Contains(roadmap.ToString(), entry.OldValue);
        Assert.Contains(hidden.ToString(), entry.NewValue);
        Assert.DoesNotContain("Hidden board", entry.NewValue);
    }
}
