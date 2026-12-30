using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Portfolio.Api;
using Portfolio.Application;
using Portfolio.Domain;
using Portfolio.Infrastructure;
using static Portfolio.Tests.FakePortfolio;

namespace Portfolio.Tests;

public abstract class DiscoveryTest(PostgresServer postgres) : ApiTest(postgres)
{
    protected HttpClient admin = null!;
    protected long acme;
    protected FakePortfolio GitHub => app.Portfolio;

    /// <summary>A public and a private repository and board, with work and references between them.</summary>
    protected async Task<(Repo Api, Board Board)> ConnectAsync()
    {
        var api = new Repo("acme", "api")
        {
            Issues = [new("I_1", 1, Labels: ["imported"], ReferencedFrom: ["R_docs", "R_docs"]), new("I_2", 2, State: "CLOSED")], PullRequests = [new("PR_1", 3)], Releases = ["v1", "v2"],
            Workflows = [(10, "Build", ".github/workflows/build.yml", ["skipped", "success"]), (11, "Dependabot Updates", "dynamic/dependabot", ["failure"])],
        };
        var secret = new Repo("acme", "secret") { Private = true, Issues = [new("I_9", 1, "Hidden title")] };
        var board = new Board("acme", 1, "Roadmap")
        {
            Linked = [api],
            Cards = [new("C_1", "To do", api, api.Issues[0]), new("C_2", "Done", api, api.Issues[1], Archived: true), new("C_3", "Done", secret, secret.Issues[0]), new("C_4", null, null, null)],
        };
        GitHub.Repos.AddRange([api, secret, new("acme", "docs")]);
        GitHub.Boards.AddRange([board, new("acme", 2, "Hidden board") { Private = true, Cards = [new("C_5", "To do", api, api.Issues[0])] }]);
        admin = await app.AdministratorAsync();
        (await Post(admin, "/api/admin/organisations", new ConnectOrganisation("O_acme"))).EnsureSuccessStatusCode();
        acme = (await Get<List<OrganisationView>>(admin, "/api/admin/organisations")).Single().Id;
        await GrantAsync(App.Admin, new AccessGrant(acme, true));
        return (api, board);
    }

    protected async Task GrantAsync(string login, params AccessGrant[] grants)
    {
        var id = (await Get<List<UserView>>(admin, "/api/admin/users")).Single(u => u.Login == login).Id;
        (await Put(admin, $"/api/admin/users/{id}/access", new SetAccess(grants))).EnsureSuccessStatusCode();
    }

    protected Task<HttpResponseMessage> StartAsync(bool full = false) => admin.PostAsync(full ? "/api/sync?full=true" : "/api/sync", null, Ct);

    /// <param name="full">Read everything. Otherwise only the first run of an organisation does.</param>
    protected async Task<SyncRunView> SyncAsync(bool full = false)
    {
        Assert.Equal(HttpStatusCode.NoContent, (await StartAsync(full)).StatusCode);
        return await FinishedAsync();
    }

    protected async Task<SyncRunView> FinishedAsync()
    {
        for (var i = 0; i < 400; i++)
        {
            if ((await Get<SyncView>(admin, "/api/sync")).Latest is { State: not (SyncState.Queued or SyncState.Running) } run) return run;
            await Task.Delay(50, Ct);
        }
        throw new TimeoutException("The run did not end.");
    }

    protected async Task<T> Db<T>(Func<PortfolioDb, Task<T>> read)
    {
        await using var scope = app.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<PortfolioDb>());
    }

    protected async Task<ReportRow> ReportAsync(HttpClient client) => Assert.Single(await Get<List<ReportRow>>(client, "/api/report"));
    protected async Task<RelationshipView> RelationAsync(string repository) =>
        (await Get<List<RelationshipView>>(admin, "/api/relationships")).Single(r => r.ProjectTitle == "Roadmap" && r.RepositoryName == repository);
}

public sealed class RepeatedRunTests(PostgresServer postgres) : DiscoveryTest(postgres)
{
    [Fact]
    public async Task A_run_stores_everything_and_repeating_it_changes_nothing()
    {
        await ConnectAsync();
        var run = await SyncAsync();
        Assert.Equal((SyncState.Succeeded, 0), (run.State, run.Messages.Count(m => !m.Message.Contains("may not read"))));
        var first = await ReportAsync(admin);
        Assert.Equal((3, 1, 2, 5, 1, 1), (first.Repositories, first.PrivateRepositories, first.Projects, first.BoardItems, first.ArchivedBoardItems, first.UnreadableBoardItems));
        Assert.Equal((3, 1, 2, 2, 1, 0), (first.Issues, first.PullRequests, first.Workflows, first.Releases, first.UnreliableCreationDates, first.Missing));

        var api = (await Get<List<RepositoryView>>(admin, "/api/repositories")).Single(r => r.Name == "api");
        Assert.Equal((CiState.Passing, Day, Day.AddDays(-9), 1, 1), (api.Ci, api.LastCommitAt, api.LastHumanCommitAt, api.OpenIssues, api.OpenPullRequests));

        Assert.Equal(SyncState.Succeeded, (await SyncAsync()).State);
        var second = await ReportAsync(admin);
        Assert.Equal(first with { LastSuccessfulSync = null }, second with { LastSuccessfulSync = null });
        Assert.True(second.LastSuccessfulSync > first.LastSuccessfulSync);
        Assert.Equal((4, 5), (await Db(d => d.WorkItems.CountAsync(Ct)), await Db(d => d.ProjectItems.CountAsync(Ct))));
        Assert.DoesNotContain(app.Logs.Lines, l => l.Contains(Token));
    }
}

public sealed class FailedPartTests(PostgresServer postgres) : DiscoveryTest(postgres)
{
    [Theory]
    [InlineData("acme repositories")]
    [InlineData("acme projects")]
    [InlineData("acme/api issues")]
    [InlineData("acme/api pullRequests")]
    [InlineData("acme/api releases")]
    [InlineData("acme/api workflows")]
    [InlineData("P_acme_1 items")]
    [InlineData("history")]
    public async Task A_failed_part_is_reported_and_marks_nothing_as_missing(string part)
    {
        await ConnectAsync();
        await SyncAsync();
        var before = await ReportAsync(admin);
        GitHub.Failing.Add(part);
        var run = await SyncAsync(full: true);
        Assert.Equal(SyncState.CompletedWithErrors, run.State);
        // History is read per visibility, so that a message about private boards reaches only people who may see them.
        Assert.Equal(part == "history" ? 2 : 1, run.Messages.Count(m => m.Message.Contains("No permission") || m.Message.Contains("not accessible")));
        Assert.Equal(before with { LastFullSync = null }, (await ReportAsync(admin)) with { LastFullSync = null });
        GitHub.Failing.Clear();
        Assert.Equal(SyncState.Succeeded, (await SyncAsync(full: true)).State);
    }
}

public sealed class ChangedDataTests(PostgresServer postgres) : DiscoveryTest(postgres)
{
    [Fact]
    public async Task Removed_data_is_kept_as_missing_and_can_come_back()
    {
        var (api, board) = await ConnectAsync();
        await SyncAsync();
        var issue = api.Issues[1];
        api.Issues.RemoveAt(1);
        board.Cards.RemoveAt(1);
        api.PullRequests[0] = api.PullRequests[0] with { State = "MERGED" };
        await SyncAsync(full: true);
        Assert.NotNull(await Db(d => d.WorkItems.Where(w => w.GitHubId == "I_2").Select(w => w.MissingSince).SingleAsync(Ct)));
        Assert.Equal(1, (await ReportAsync(admin)).Missing);
        var merged = await Db(d => d.WorkItems.SingleAsync(w => w.GitHubId == "PR_1", Ct));
        Assert.Equal((WorkItemState.Merged, null), (merged.State, merged.MissingSince));
        api.Issues.Add(issue);
        await SyncAsync(full: true);
        Assert.Equal(0, (await ReportAsync(admin)).Missing);
    }

    [Fact]
    public async Task Runs_that_cannot_be_read_keep_the_last_known_CI_state()
    {
        var (api, _) = await ConnectAsync();
        await SyncAsync();
        api.Workflows[0] = api.Workflows[0] with { Conclusions = ["failure"] };
        GitHub.Failing.Add("acme/api runs");
        await SyncAsync();
        async Task<CiState?> Ci() => (await Get<List<RepositoryView>>(admin, "/api/repositories")).Single(r => r.Name == "api").Ci;
        Assert.Equal(CiState.Passing, await Ci());
        GitHub.Failing.Clear();
        await SyncAsync();
        Assert.Equal(CiState.Failing, await Ci());
    }

    [Fact]
    public async Task Links_beyond_what_GitHub_returns_are_kept()
    {
        var (_, board) = await ConnectAsync();
        await SyncAsync();
        board.Linked.Clear();
        board.LinkedTotal = 150;
        var run = await SyncAsync();
        Assert.Contains(run.Messages, m => m.Message.StartsWith("Only 0 of 150 linked repositories"));
        Assert.DoesNotContain(run.Messages, m => m.Message.Contains("outside the connected organisations"));
        Assert.True((await RelationAsync("acme/api")).IsLinked);
        board.LinkedTotal = null;
        await SyncAsync();
        Assert.False((await RelationAsync("acme/api")).IsLinked);
    }

    [Fact]
    public async Task Removed_statuses_keep_their_items_and_stay_recognisable()
    {
        var (_, board) = await ConnectAsync();
        await SyncAsync();
        board.Statuses = ["Backlog", "Done"];
        await SyncAsync();
        var statuses = (await Get<List<ProjectView>>(admin, "/api/projects")).Single(p => p.Title == "Roadmap").Statuses;
        Assert.Equal([new("Backlog", true, 0), new("Done", true, 2), new("To do", false, 1)], statuses);
    }

    [Fact]
    public async Task Decisions_survive_a_sync_and_references_never_confirm_by_themselves()
    {
        await ConnectAsync();
        await SyncAsync();
        var linked = await RelationAsync("acme/api");
        var inferred = await RelationAsync("acme/docs");
        Assert.Equal((RelationshipState.Confirmed, true, 2), (linked.State, linked.IsLinked, linked.ItemCount));
        Assert.Equal((RelationshipState.Inferred, 2), (inferred.State, inferred.InferredReferences));
        // One issue is on both boards, and the pair is there once.
        var shared = Assert.Single(await Get<List<SharedCards>>(admin, "/api/relationships/shared-cards"));
        Assert.Equal((1, linked.ProjectId), (shared.Cards, new[] { shared.ProjectId, shared.OtherProjectId }.Single(id => id == linked.ProjectId)));

        async Task Decide(RelationshipView r, RelationshipDecision d) => (await Put(admin, $"/api/relationships/{r.ProjectId}/{r.RepositoryId}", new DecideRelationship(d))).EnsureSuccessStatusCode();
        await Decide(linked, RelationshipDecision.Rejected);
        await Decide(inferred, RelationshipDecision.Confirmed);
        await SyncAsync();
        linked = await RelationAsync("acme/api");
        Assert.Equal((RelationshipState.Rejected, true, 2), (linked.State, linked.HasConflict, linked.ItemCount));
        Assert.Equal(RelationshipState.Confirmed, (await RelationAsync("acme/docs")).State);
        await Decide(linked, RelationshipDecision.None);
        Assert.Equal(RelationshipState.Confirmed, (await RelationAsync("acme/api")).State);
        Assert.Equal(3, (await Get<List<AuditView>>(admin, "/api/admin/audit")).Count(a => a.Action == "relationship.decide"));
    }
}

public sealed class VisibilityTests(PostgresServer postgres) : DiscoveryTest(postgres)
{
    [Fact]
    public async Task Private_data_is_never_shown_or_counted_without_access()
    {
        await ConnectAsync();
        await SyncAsync();
        GitHub.Failing.Add("acme/secret issues");
        await SyncAsync();
        var (_, editor) = await app.UserAsync(admin, "editor-one", Role.Editor);
        string[] pages = ["/api/overview", "/api/projects", "/api/repositories", "/api/relationships", "/api/relationships/shared-cards", "/api/tickets", "/api/tickets/missing-links", "/api/tickets/timeline", "/api/tickets/find?q=i", "/api/report", "/api/sync"];
        async Task<string> Everything() => string.Concat(await Task.WhenAll(pages.Select(p => editor.GetStringAsync(p, Ct))));

        var nothing = await Everything();
        Assert.DoesNotContain("acme", nothing);
        Assert.DoesNotContain("Roadmap", nothing);

        await GrantAsync("editor-one", new AccessGrant(acme, false));
        var publicOnly = await Everything();
        Assert.Contains("Roadmap", publicOnly);
        Assert.DoesNotContain("secret", publicOnly);
        Assert.DoesNotContain("Hidden board", publicOnly);
        var row = await ReportAsync(editor);
        Assert.Equal((2, 0, 1, 3, 2, false), (row.Repositories, row.PrivateRepositories, row.Projects, row.BoardItems, row.Issues, row.IncludesPrivate));
        Assert.Equal(3, Assert.Single(await Get<List<ProjectView>>(editor, "/api/projects")).Items);
        Assert.Equal(1, (await Get<SyncView>(editor, "/api/sync")).Latest!.HiddenMessages);

        var hidden = await Db(d => d.Projects.Where(p => p.Title == "Hidden board").Select(p => p.Id).SingleAsync(Ct));
        var repository = (await Get<List<RepositoryView>>(editor, "/api/repositories"))[0].Id;
        Assert.Equal(HttpStatusCode.NotFound, (await Put(editor, $"/api/relationships/{hidden}/{repository}", new DecideRelationship(RelationshipDecision.Added))).StatusCode);

        await GrantAsync("editor-one", new AccessGrant(acme, true));
        Assert.Contains("secret", await Everything());
    }

    [Fact]
    public async Task Totals_explain_what_is_left_out()
    {
        await ConnectAsync();
        GitHub.Repos.AddRange([new("acme", "copy") { Fork = true }, new("acme", "old") { Archived = true }]);
        await SyncAsync();
        var overview = await Get<OverviewView>(admin, "/api/overview");
        Assert.Equal((1, 2, 3, 2, 1), (overview.Organisations, overview.Projects, overview.Repositories, overview.OpenIssues, overview.OpenPullRequests));
        Assert.Equal((1, 1, 0), (overview.NotCounted.Forks, overview.NotCounted.Archived, overview.NotCounted.Missing));
        Assert.Equal([new(CiState.Passing, 1), new(CiState.NoWorkflow, 2)], overview.Ci);

        (await Put(admin, $"/api/admin/organisations/{acme}", new UpdateOrganisation(true, false))).EnsureSuccessStatusCode();
        overview = await Get<OverviewView>(admin, "/api/overview");
        Assert.Equal((0, 0, "acme"), (overview.Organisations, overview.Repositories, Assert.Single(overview.NotCounted.Organisations)));
        Assert.Equal(5, (await Get<List<RepositoryView>>(admin, "/api/repositories")).Count);
    }
}

public sealed class RunControlTests(PostgresServer postgres) : DiscoveryTest(postgres)
{
    [Fact]
    public async Task Only_one_run_at_a_time_and_only_for_connected_organisations()
    {
        admin = await app.AdministratorAsync();
        Assert.Equal("Connect an organisation first.", await Title(await StartAsync()));
        await ConnectAsync();
        var hold = GitHub.Hold = new();
        Assert.Equal(HttpStatusCode.NoContent, (await StartAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await StartAsync()).StatusCode);
        GitHub.Hold = null;
        hold.SetResult();
        Assert.Equal(SyncState.Succeeded, (await FinishedAsync()).State);

        GitHub.Seen.Clear();
        (await Put(admin, $"/api/admin/organisations/{acme}", new UpdateOrganisation(false, true))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await StartAsync()).StatusCode);
        Assert.Empty(GitHub.Seen);
        Assert.Equal(3, (await Get<List<RepositoryView>>(admin, "/api/repositories")).Count);
    }

    [Fact]
    public async Task A_run_of_a_crashed_process_does_not_block_new_runs()
    {
        await ConnectAsync();
        var old = DateTimeOffset.UtcNow.AddHours(-1);
        await Db(d => { d.SyncRuns.Add(new SyncRun { State = SyncState.Running, CreatedAt = old, HeartbeatAt = old }); return d.SaveChangesAsync(Ct); });
        app.Services.GetRequiredService<ISyncSignal>().Wake();
        Assert.Equal(SyncState.Interrupted, (await FinishedAsync()).State);
        Assert.Equal(SyncState.Succeeded, (await SyncAsync()).State);
    }

    [Fact]
    public async Task Connection_page_explains_the_token_and_offers_only_readable_organisations()
    {
        admin = await app.AdministratorAsync();
        GitHub.Scopes = "repo, project";
        var connection = await Get<GitHubConnectionView>(admin, "/api/admin/github");
        Assert.Equal("read:org", Assert.Single(connection.MissingScopes));
        Assert.Equal(new DateTimeOffset(2027, 3, 1, 10, 0, 0, TimeSpan.Zero), connection.ExpiresAt);
        Assert.Equal(["acme", "lab"], connection.Available.Select(o => o.Login));
        Assert.Equal(HttpStatusCode.NotFound, (await Post(admin, "/api/admin/organisations", new ConnectOrganisation("O_other"))).StatusCode);
        (await Post(admin, "/api/admin/organisations", new ConnectOrganisation("O_lab"))).EnsureSuccessStatusCode();
        Assert.Equal("acme", Assert.Single((await Get<GitHubConnectionView>(admin, "/api/admin/github")).Available).Login);
        Assert.DoesNotContain(Token, await admin.GetStringAsync("/api/admin/github", Ct));
    }
}
