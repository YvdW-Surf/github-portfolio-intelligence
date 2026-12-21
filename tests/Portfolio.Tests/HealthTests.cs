using System.Net;
using Microsoft.EntityFrameworkCore;
using Portfolio.Application;
using Portfolio.Domain;

namespace Portfolio.Tests;

/// <summary>METRICS.md test case 10: health scores with fixed examples.</summary>
public sealed class HealthScoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
    private static readonly HealthThresholds Months = new(5, 7);

    private static HealthFacts Code(DateTimeOffset? commit = null, CiState? ci = CiState.Passing, DateTimeOffset? success = null, int projects = 1, bool release = false) =>
        new(RepositoryRole.Code, false, false, commit ?? Now.AddDays(-3), commit ?? Now.AddDays(-3), ci, ci is not CiState.NoWorkflow, success ?? Now.AddDays(-3), projects, release);

    private static HealthScore Score(HealthFacts facts, params HealthRule[] rules) =>
        Health.Score(facts, i => Health.Resolve(rules, 7, facts.Role, i), Months, Now);

    [Fact]
    public void A_healthy_code_repository_scores_100_and_the_release_indicator_is_off_by_default()
    {
        var score = Score(Code());
        Assert.Equal((100, false, 100.0, 100), (score.Score, score.IsIncomplete, score.Earned, score.Possible));
        Assert.Equal(IndicatorResult.Off, score.Lines.Single(l => l.Indicator == HealthIndicator.ReleaseAvailable).Result);
    }

    [Fact]
    public void A_commit_gives_half_the_points_between_the_warning_and_critical_age()
    {
        Assert.Equal(80, Score(Code(commit: Now.AddMonths(-6))).Score);
        Assert.Equal(60, Score(Code(commit: Now.AddMonths(-8))).Score);
        var line = Score(Code(commit: Now.AddMonths(-6))).Lines[0];
        Assert.Equal((IndicatorResult.Partly, 20.0), (line.Result, line.Points!.Value));
        Assert.Contains("half", line.Explanation);
    }

    [Fact]
    public void Unknown_is_left_out_and_marks_the_score_incomplete()
    {
        // The CI result is not known, so 30 of the 100 points are left out: 70 of 70.
        var score = Score(Code(ci: CiState.InProgress));
        Assert.Equal((100, true, 70), (score.Score, score.IsIncomplete, score.Possible));
        var failing = Score(Code(ci: CiState.Failing));
        Assert.Equal((70, false), (failing.Score, failing.IsIncomplete));
        var nothing = Score(new HealthFacts(RepositoryRole.Fork, false, false, null, null, null, false, null, 0, false));
        Assert.Equal((null, true), (nothing.Score, nothing.IsIncomplete));
    }

    [Fact]
    public void Switched_off_and_inapplicable_indicators_do_not_count()
    {
        var off = new HealthRule { OrganisationId = 7, Role = RepositoryRole.Code, Indicator = HealthIndicator.RelatedToProject, Weight = 10, IsEnabled = false };
        var score = Score(Code(projects: 0), off);
        Assert.Equal((100, 90), (score.Score, score.Possible));

        // A fork is judged on commits only.
        var fork = Score(Code(commit: Now.AddMonths(-6), ci: CiState.Failing) with { Role = RepositoryRole.Fork });
        Assert.Equal((50, 40), (fork.Score, fork.Possible));
        Assert.Equal(4, fork.Lines.Count(l => l.Result == IndicatorResult.NotApplicable));
    }

    [Fact]
    public void Only_commits_by_people_count()
    {
        // Renovate committed yesterday; the last person five months and a half ago.
        var bots = Score(Code() with { LastHumanCommitAt = Now.AddMonths(-6) });
        Assert.Equal((80, IndicatorResult.Partly), (bots.Score, bots.Lines[0].Result));
        var onlyBots = Score(Code() with { LastHumanCommitAt = null });
        Assert.Equal((60, IndicatorResult.NotMet), (onlyBots.Score, onlyBots.Lines[0].Result));
        Assert.Contains("bots", onlyBots.Lines[0].Explanation);
    }

    [Fact]
    public void Workflows_or_runs_that_were_never_read_are_unknown_not_missing()
    {
        // Workflows never read: both CI indicators are left out, 50 of 50.
        var unread = Score(Code(ci: null) with { HasOwnWorkflows = false, LastSuccessfulRunAt = null });
        Assert.Equal((100, true, 50), (unread.Score, unread.IsIncomplete, unread.Possible));
        // Runs never read: no success seen, but that is unknown too.
        var runs = Score(Code(ci: CiState.Unknown) with { LastSuccessfulRunAt = null });
        Assert.Equal((100, true, 50), (runs.Score, runs.IsIncomplete, runs.Possible));
    }

    [Fact]
    public void Planning_and_archived_repositories_get_no_score()
    {
        Assert.Null(Score(Code() with { Role = RepositoryRole.Planning }).Score);
        Assert.Contains("Archived", Score(Code() with { IsArchived = true }).NoScore);
    }

    [Fact]
    public void A_repository_without_workflows_fails_both_ci_indicators_and_an_empty_one_fails_the_commit()
    {
        var none = Score(Code(ci: CiState.NoWorkflow, projects: 0));
        Assert.Equal((40, false), (none.Score, none.IsIncomplete));
        Assert.Equal(0, Score(new HealthFacts(RepositoryRole.Infrastructure, false, true, null, null, CiState.NoWorkflow, false, null, 0, false)).Score);
    }

    [Fact]
    public void The_organisation_weight_comes_before_the_portfolio_weight()
    {
        HealthRule Rule(long? organisation, int weight) => new() { OrganisationId = organisation, Role = RepositoryRole.Code, Indicator = HealthIndicator.ReleaseAvailable, Weight = weight, IsEnabled = true };
        Assert.Equal(new IndicatorWeight(30, true), Health.Resolve([Rule(null, 20), Rule(7, 30), Rule(8, 40)], 7, RepositoryRole.Code, HealthIndicator.ReleaseAvailable));
        Assert.Equal(new IndicatorWeight(20, true), Health.Resolve([Rule(null, 20), Rule(8, 40)], 7, RepositoryRole.Code, HealthIndicator.ReleaseAvailable));
        Assert.Equal(new IndicatorWeight(10, false), Health.Resolve([], 7, RepositoryRole.Code, HealthIndicator.ReleaseAvailable));
        Assert.Null(Health.Resolve([Rule(null, 20)], 7, RepositoryRole.Fork, HealthIndicator.ReleaseAvailable));
        // 100 of 120: the release now counts and is missing.
        Assert.Equal(83, Score(Code(), Rule(7, 20)).Score);
    }
}

public sealed class HealthTests(PostgresServer postgres) : DiscoveryTest(postgres)
{
    private Task<List<RepositoryHealthView>> HealthAsync(HttpClient client) => Get<List<RepositoryHealthView>>(client, "/api/repository-health");
    private async Task<long> RepositoryAsync(string name) => await Db(d => d.Repositories.Where(r => r.Name == name).Select(r => r.Id).SingleAsync(Ct));

    [Fact]
    public async Task Every_score_shows_its_calculation()
    {
        await ConnectAsync();
        await SyncAsync();
        var (api, docs) = (await RepositoryAsync("api"), await RepositoryAsync("docs"));
        var all = await HealthAsync(admin);

        // api: recent commit, own Build passing, linked to the roadmap. Dependabot's failure does not count.
        var healthy = all.Single(h => h.RepositoryId == api);
        Assert.Equal((100, false, 100), (healthy.Score, healthy.IsIncomplete, healthy.Possible));
        Assert.All(healthy.Lines.Where(l => l.Indicator != HealthIndicator.ReleaseAvailable), l => Assert.Equal(IndicatorResult.Met, l.Result));

        // docs: only a recent commit.
        var bare = all.Single(h => h.RepositoryId == docs);
        Assert.Equal((40, 5, 7), (bare.Score, bare.WarningMonths, bare.CriticalMonths));
        Assert.Equal("The repository has no workflows of its own.", bare.Lines.Single(l => l.Indicator == HealthIndicator.CiPassing).Explanation);

        // Without private access the private repository is not listed.
        var (_, viewer) = await app.UserAsync(admin, "viewer-one", Role.Viewer);
        await GrantAsync("viewer-one", new AccessGrant(acme, false));
        var secret = await RepositoryAsync("secret");
        Assert.Contains(all, h => h.RepositoryId == secret);
        Assert.DoesNotContain(await HealthAsync(viewer), h => h.RepositoryId == secret);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(viewer, $"/api/repositories/{docs}/role", new SetRepositoryRole(RepositoryRole.Planning))).StatusCode);
    }

    [Fact]
    public async Task A_role_set_by_hand_stays_after_synchronisation()
    {
        await ConnectAsync();
        await SyncAsync();
        var docs = await RepositoryAsync("docs");
        var (_, editor) = await app.UserAsync(admin, "editor-one", Role.Editor);
        await GrantAsync("editor-one", new AccessGrant(acme, false));

        // Without a role set by hand, the synchronisation keeps the suggestion up to date.
        GitHub.Repos.Single(r => r.Name == "docs").Fork = true;
        await SyncAsync(full: true);
        Assert.Equal(RepositoryRole.Fork, (await HealthAsync(admin)).Single(h => h.RepositoryId == docs).Role);
        GitHub.Repos.Single(r => r.Name == "docs").Fork = false;

        var set = await Put(editor, $"/api/repositories/{docs}/role", new SetRepositoryRole(RepositoryRole.Planning));
        set.EnsureSuccessStatusCode();
        await SyncAsync(full: true);
        var planning = (await HealthAsync(admin)).Single(h => h.RepositoryId == docs);
        Assert.Equal((RepositoryRole.Planning, true, null), (planning.Role, planning.RoleSetByHand, planning.Score));
        Assert.NotNull(planning.NoScore);

        (await Put(editor, $"/api/repositories/{docs}/role", new SetRepositoryRole(null))).EnsureSuccessStatusCode();
        var restored = (await HealthAsync(admin)).Single(h => h.RepositoryId == docs);
        Assert.Equal((RepositoryRole.Code, false, 40), (restored.Role, restored.RoleSetByHand, restored.Score));
        Assert.Equal(2, await Db(d => d.AuditEntries.CountAsync(a => a.Action == "repository.role", Ct)));

        // A private repository is not found without private access.
        var secret = await RepositoryAsync("secret");
        Assert.Equal(HttpStatusCode.NotFound, (await Put(editor, $"/api/repositories/{secret}/role", new SetRepositoryRole(RepositoryRole.Planning))).StatusCode);
    }

    [Fact]
    public async Task Workflows_that_could_not_be_read_make_the_score_incomplete_instead_of_lower()
    {
        await ConnectAsync();
        GitHub.Failing.Add("acme/docs workflows");
        await SyncAsync();
        var id = await RepositoryAsync("docs");
        var unread = (await HealthAsync(admin)).Single(h => h.RepositoryId == id);
        // Recent commit 40 of 40, no project 0 of 10; both CI indicators are left out.
        Assert.Equal((80, true, 50), (unread.Score, unread.IsIncomplete, unread.Possible));
        Assert.Equal(IndicatorResult.Unknown, unread.Lines.Single(l => l.Indicator == HealthIndicator.CiPassing).Result);

        // Once read, a repository without workflows fails both CI indicators.
        GitHub.Failing.Clear();
        await SyncAsync(full: true);
        var read = (await HealthAsync(admin)).Single(h => h.RepositoryId == id);
        Assert.Equal((40, false), (read.Score, read.IsIncomplete));
    }

    [Fact]
    public async Task Weights_on_each_level_with_the_same_access_rules_as_status_mapping()
    {
        await ConnectAsync();
        await SyncAsync();
        var docs = await RepositoryAsync("docs");
        var (_, editor) = await app.UserAsync(admin, "editor-one", Role.Editor);
        await GrantAsync("editor-one", new AccessGrant(acme, true));
        var (_, publicEditor) = await app.UserAsync(admin, "editor-two", Role.Editor);
        await GrantAsync("editor-two", new AccessGrant(acme, false));
        var release = new SetHealthWeight(acme, RepositoryRole.Code, HealthIndicator.ReleaseAvailable, 20, true);

        var view = await Get<HealthRulesView>(editor, $"/api/repository-health/weights?organisationId={acme}");
        Assert.True(view.CanEdit);
        Assert.Equal(new IndicatorWeight(10, false), view.Weights.Single(w => w.Role == RepositoryRole.Code && w.Indicator == HealthIndicator.ReleaseAvailable).Inherited);
        Assert.DoesNotContain(view.Weights, w => w.Role == RepositoryRole.Fork && w.Indicator != HealthIndicator.RecentCommit);

        Assert.False((await Get<HealthRulesView>(publicEditor, $"/api/repository-health/weights?organisationId={acme}")).CanEdit);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(publicEditor, "/api/repository-health/weights", release)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Put(editor, "/api/repository-health/weights", release with { OrganisationId = null })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(editor, "/api/repository-health/weights", release with { Weight = 101 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(editor, "/api/repository-health/weights", release with { Role = RepositoryRole.Fork })).StatusCode);

        (await Put(editor, "/api/repository-health/weights", release)).EnsureSuccessStatusCode();
        // docs has no release: 40 of 120.
        Assert.Equal(33, (await HealthAsync(admin)).Single(h => h.RepositoryId == docs).Score);
        (await Put(admin, "/api/repository-health/weights", release with { OrganisationId = null, Weight = 50 })).EnsureSuccessStatusCode();
        Assert.Equal(33, (await HealthAsync(admin)).Single(h => h.RepositoryId == docs).Score);

        // Restoring the organisation's weight lets the portfolio's apply: 40 of 150.
        (await Put(editor, "/api/repository-health/weights", release with { Weight = null, IsEnabled = null })).EnsureSuccessStatusCode();
        Assert.Equal(27, (await HealthAsync(admin)).Single(h => h.RepositoryId == docs).Score);
        Assert.Equal(3, await Db(d => d.AuditEntries.CountAsync(a => a.Action == "health.weight", Ct)));
    }
}
