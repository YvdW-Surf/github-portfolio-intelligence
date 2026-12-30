using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Portfolio.Application;
using Portfolio.Domain;
using static Portfolio.Tests.FakePortfolio;

namespace Portfolio.Tests;

/// <summary>
/// The portfolio page with as much data as the Phase 1 test found: about 8,300 board items over 40 boards and 300 repositories.
/// The page asks these in parallel; the target is under one second. The test allows more, because shared build machines vary.
/// </summary>
public sealed class PerformanceTests(PostgresServer postgres, ITestOutputHelper output) : DiscoveryTest(postgres)
{
    private const int Boards = 40, Repositories = 300, Issues = 6_000;

    [Fact]
    public async Task The_portfolio_page_answers_quickly_with_a_full_portfolio()
    {
        await ConnectAsync();
        await SyncAsync();
        await SeedAsync();
        (await Put(admin, "/api/statuses", new SaveStatuses(acme, null,
            [new("To do", StatusCategory.ToDo, null), new("In progress", StatusCategory.Wip, FlowActivity.Active), new("Done", StatusCategory.Done, null)]))).EnsureSuccessStatusCode();
        string[] page = ["/api/flow", "/api/changes", "/api/repositories", "/api/repository-health", "/api/overview", "/api/relationships", "/api/tickets", "/api/tickets/missing-links", "/api/tickets/timeline", "/api/projects", "/api/layout", "/api/organisations"];

        async Task<long> LoadAsync()
        {
            var watch = Stopwatch.StartNew();
            await Task.WhenAll(page.Select(async url => (await admin.GetAsync(url, Ct)).EnsureSuccessStatusCode()));
            return watch.ElapsedMilliseconds;
        }

        await LoadAsync();
        var times = new List<long>();
        for (var i = 0; i < 3; i++) times.Add(await LoadAsync());
        var flow = await Get<FlowView>(admin, "/api/flow");
        var line = $"Portfolio page with {flow.Report.Completed:N0} completed and {flow.Report.InProgress:N0} open items: {string.Join(", ", times)} ms";
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("PERFORMANCE_REPORT") is { Length: > 0 } report) await File.WriteAllTextAsync(report, line, Ct);
        Assert.True(flow.Report.Completed > 500, $"Only {flow.Report.Completed} completed items.");
        Assert.True(times.Min() < 3000, $"The portfolio page took {times.Min()} ms.");
    }

    private Task SeedAsync() => Db(async d =>
    {
        var now = DateTimeOffset.UtcNow;
        var projects = Enumerable.Range(100, Boards).Select(n => new Project { GitHubId = $"P_seed_{n}", OrganisationId = acme, Number = n, Title = $"Board {n}", Url = "https://github.test/p", UpdatedAt = now }).ToList();
        var repositories = Enumerable.Range(0, Repositories).Select(n => new Repository
        {
            GitHubId = $"R_seed_{n}", OrganisationId = acme, Name = $"repo-{n}", FullName = $"acme/repo-{n}", Url = "https://github.test/r", DefaultBranch = "main",
            LastCommitAt = now.AddDays(-n), LastHumanCommitAt = now.AddDays(-n), CreatedAt = now.AddYears(-2), WorkflowsReadAt = now,
        }).ToList();
        d.Projects.AddRange(projects);
        d.Repositories.AddRange(repositories);
        await d.SaveChangesAsync(Ct);
        foreach (var r in repositories.Take(200))
        {
            var workflow = new Workflow { GitHubId = r.Id * 10, RepositoryId = r.Id, Name = "Build", Path = ".github/workflows/build.yml", Url = "https://github.test/w", IsActive = true, State = r.Id % 7 == 0 ? CiState.Failing : CiState.Passing };
            d.Workflows.Add(workflow);
        }
        await d.SaveChangesAsync(Ct);

        var random = new Random(7);
        var items = new List<(WorkItem Work, ProjectItem Card, int Started, int Days, bool Done)>();
        for (var i = 0; i < Issues; i++)
        {
            var repository = repositories[i % Repositories];
            var done = random.NextDouble() < 0.7;
            var started = random.Next(1, 300);
            var work = new WorkItem
            {
                GitHubId = $"I_seed_{i}", Kind = WorkItemKind.Issue, RepositoryId = repository.Id, RepositoryName = repository.FullName, Number = i, Title = $"Issue {i}", Url = "https://github.test/i",
                State = done ? WorkItemState.Closed : WorkItemState.Open, CreatedAt = now.AddDays(-started - 5), UpdatedAt = now,
            };
            // A third of the issues are on two boards, as in the Phase 1 test.
            var days = Math.Min(started, random.Next(1, 40));
            foreach (var project in random.NextDouble() < 0.35 ? [projects[i % Boards], projects[(i + 1) % Boards]] : new[] { projects[i % Boards] })
                items.Add((work, new ProjectItem { GitHubId = $"PI_seed_{i}_{project.Id}", ProjectId = project.Id, UpdatedAt = now }, started, days, done));
        }
        d.WorkItems.AddRange(items.Select(x => x.Work).Distinct());
        await d.SaveChangesAsync(Ct);
        foreach (var x in items) (x.Card.WorkItemId, x.Card.CurrentStatus) = (x.Work.Id, x.Done ? "Done" : "In progress");
        d.ProjectItems.AddRange(items.Select(x => x.Card));
        await d.SaveChangesAsync(Ct);
        foreach (var x in items)
        {
            var created = now.AddDays(-x.Started - 5);
            var start = now.AddDays(-x.Started);
            var end = start.AddDays(x.Days);
            d.StatusPeriods.Add(new StatusPeriod { ProjectItemId = x.Card.Id, ProjectId = x.Card.ProjectId, Status = "To do", StartedAt = created, EndedAt = start, StartIsKnown = true, Quality = DataQuality.GitHubHistory });
            d.StatusPeriods.Add(new StatusPeriod { ProjectItemId = x.Card.Id, ProjectId = x.Card.ProjectId, Status = "In progress", StartedAt = start, EndedAt = x.Done ? end : null, StartIsKnown = true, Quality = DataQuality.GitHubHistory });
            if (x.Done) d.StatusPeriods.Add(new StatusPeriod { ProjectItemId = x.Card.Id, ProjectId = x.Card.ProjectId, Status = "Done", StartedAt = end, StartIsKnown = true, Quality = DataQuality.GitHubHistory });
        }
        await d.SaveChangesAsync(Ct);
        return 0;
    });
}
