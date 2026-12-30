using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Portfolio.Tests;

/// <summary>
/// GitHub data that a test can change between runs. Answers have the same fields as the real API, which was checked with the queries of the application.
/// All names are made up.
/// </summary>
public sealed class FakePortfolio : HttpMessageHandler
{
    public const string Token = "ghp_very_secret_token";
    public static readonly DateTimeOffset Day = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);
    public string Scopes { get; set; } = "read:org, read:project, repo";
    public List<Repo> Repos { get; } = [];
    public List<Board> Boards { get; } = [];
    /// <summary>Parts that fail, such as "acme/api issues". The answer is a permission error.</summary>
    public HashSet<string> Failing { get; } = [];
    public TaskCompletionSource? Hold { get; set; }
    public ConcurrentQueue<string> Seen { get; } = new();
    /// <summary>What was asked for, such as "acme/api issues", "P_acme_1 items" or "history I_1".</summary>
    public ConcurrentQueue<string> Asked { get; } = new();
    /// <summary>Project status changes per issue or pull request, as GitHub records them.</summary>
    public Dictionary<string, List<Change>> History { get; } = [];
    /// <summary>Parent and blocking issues per issue. Like GitHub, adding one does not change the update time of the issue.</summary>
    public Dictionary<string, (string? Parent, string[] BlockedBy)> Links { get; } = [];
    /// <summary>The text of an issue, and the issues that mention it.</summary>
    public Dictionary<string, string> Bodies { get; } = [];
    public Dictionary<string, string[]> Mentions { get; } = [];
    /// <summary>Due date of the milestone per issue.</summary>
    public Dictionary<string, DateTimeOffset> Due { get; } = [];
    public sealed record Change(string Id, string ProjectId, string? From, string? To, DateTimeOffset At);

    public sealed record Item(string Id, int Number, string Title = "Title", string State = "OPEN", string[]? Labels = null, string[]? ReferencedFrom = null, DateTimeOffset? Updated = null);

    public sealed class Repo(string owner, string name)
    {
        public string Owner => owner;
        public string Name => name;
        public string Full => $"{owner}/{name}";
        public string Id => $"R_{name}";
        public bool Private, Archived, Fork;
        public List<Item> Issues = [], PullRequests = [];
        public List<string> Releases = [];
        public List<(long Id, string Name, string Path, string[] Conclusions)> Workflows = [];
    }

    public sealed record Card(string Id, string? Status, Repo? Repo, Item? Item, bool Archived = false, DateTimeOffset? Updated = null, string? Draft = null, string? Iteration = null);

    public sealed class Board(string owner, int number, string title)
    {
        public string Owner => owner;
        public int Number => number;
        public string Title => title;
        public string Id => $"P_{owner}_{number}";
        public bool Private;
        public DateTimeOffset Updated = Day;
        public string[] Statuses = ["To do", "Done"];
        public List<Repo> Linked = [];
        /// <summary>What GitHub reports as the total, when it differs from the list it returns.</summary>
        public int? LinkedTotal;
        public List<Card> Cards = [];
        /// <summary>The iteration field, here named Sprint. The first one is running or to come, as GitHub separates them from completed ones.</summary>
        public List<(string Id, string Title, DateOnly Start, int Days)> Iterations = [];
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Assert.Equal(Token, request.Headers.Authorization!.Parameter);
        if (Hold is { } hold) await hold.Task.WaitAsync(ct);
        var path = request.RequestUri!.AbsolutePath;
        Seen.Enqueue(path);
        if (path == "/graphql") return await QueryAsync(request, ct);
        if (path == "/user")
        {
            var user = Json(new { login = "token-owner" });
            user.Headers.Add("X-OAuth-Scopes", Scopes);
            user.Headers.Add("github-authentication-token-expiration", "2027-03-01 10:00:00 UTC");
            return user;
        }
        if (path == "/user/orgs") return Json(new[] { new { id = 1, node_id = "O_acme", login = "acme" }, new { id = 2, node_id = "O_lab", login = "lab" } });
        var parts = path.Split('/');
        var repo = Repos.Single(r => r.Full == $"{parts[2]}/{parts[3]}");
        if (Failing.Contains($"{repo.Full} workflows")) return new(HttpStatusCode.Forbidden) { Content = JsonContent.Create(new { message = "Resource not accessible" }) };
        if (parts.Length == 6) return Json(new { workflows = repo.Workflows.Select(w => new { id = w.Id, name = w.Name, path = w.Path, html_url = "https://github.test/w", state = "active" }) });
        if (Failing.Contains($"{repo.Full} runs")) return new(HttpStatusCode.Forbidden) { Content = JsonContent.Create(new { message = "Resource not accessible" }) };
        var id = long.Parse(parts[6]);
        return Json(new
        {
            workflow_runs = repo.Workflows.Single(w => w.Id == id).Conclusions.Select((c, i) => new
            {
                id = id * 100 + i, status = c == "running" ? "in_progress" : "completed", conclusion = c == "running" ? null : c, head_branch = "main", @event = "push", html_url = "https://github.test/r",
                run_started_at = Day.AddHours(-i), created_at = Day.AddHours(-i), updated_at = Day.AddHours(-i).AddMinutes(3),
            }),
        });
    }

    private async Task<HttpResponseMessage> QueryAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
        var query = body.GetProperty("query").GetString()!;
        string Variable(string name) => body.GetProperty("variables").GetProperty(name).GetString()!;
        if (query.Contains("node(id:$id)"))
        {
            Assert.Contains("archivedStates:[ARCHIVED,NOT_ARCHIVED]", query);
            var board = Boards.Single(b => b.Id == Variable("id"));
            Asked.Enqueue($"{board.Id} items");
            return Fails($"{board.Id} items") ?? Data(new
            {
                node = new
                {
                    items = Page(board.Cards.Select(c => (object)new
                    {
                        id = c.Id, isArchived = c.Archived, createdAt = Day.AddDays(-30), updatedAt = c.Updated ?? Day, fieldValueByName = c.Status is null ? null : new { name = c.Status },
                        iteration = c.Iteration is null || !body.GetProperty("variables").GetProperty("hasIterations").GetBoolean() || Variable("iteration") != "Sprint" ? null : new { iterationId = c.Iteration },
                        content = c.Draft is { } draft ? new Dictionary<string, object?> { ["__typename"] = "DraftIssue", ["id"] = "D_" + c.Id, ["title"] = draft, ["createdAt"] = Day, ["updatedAt"] = Day }
                            : c.Repo is null ? null : Content(c.Repo, Current(c.Repo, c.Item!)),
                    })),
                },
            });
        }
        if (query.Contains("nodes(ids:$ids)"))
        {
            var ids = body.GetProperty("variables").GetProperty("ids").EnumerateArray().Select(i => i.GetString()!).ToList();
            if (query.Contains("parent{id}"))
            {
                // "links I_2" in Failing: GitHub answers for the others and reports an error for that one.
                var bad = ids.Where(id => Failing.Contains($"links {id}")).ToList();
                return Fails("links") ?? Json(new
                {
                    data = new
                    {
                        nodes = ids.Select(id =>
                        {
                            var (parent, blockedBy) = bad.Contains(id) ? default : Links.GetValueOrDefault(id, (null, []));
                            var asked = body.GetProperty("variables").GetProperty("mentions").GetBoolean() && !bad.Contains(id);
                            return new
                            {
                                id, parent = parent is null ? null : new { id = parent }, blockedBy = new { nodes = (blockedBy ?? []).Select(b => new { id = b }) },
                                body = asked ? Bodies.GetValueOrDefault(id, "") : null, repository = new { nameWithOwner = Repos.FirstOrDefault(r => r.Issues.Any(i => i.Id == id))?.Full },
                                milestone = asked && Due.TryGetValue(id, out var due) ? new { dueOn = due } : null,
                                timelineItems = new { nodes = (asked ? Mentions.GetValueOrDefault(id, []) : []).Select(m => new { source = new { id = m } }) },
                            };
                        }),
                    },
                    errors = bad.Select(id => new { type = "FORBIDDEN", message = "No permission for this link" }),
                });
            }
            foreach (var id in ids) Asked.Enqueue($"history {id}");
            return Fails("history") ?? Data(new
            {
                // "history I_2" in Failing: GitHub leaves out that one item, as it does for one the token may not read.
                nodes = ids.Select(id => Failing.Contains($"history {id}") ? null : (object)new
                {
                    id,
                    timelineItems = Page(History.GetValueOrDefault(id, []).Select(c => (object)new
                    {
                        id = c.Id, createdAt = c.At, previousStatus = c.From, status = c.To, wasAutomated = false, project = new { id = c.ProjectId },
                    })),
                }),
            });
        }
        var owner = Variable("owner");
        if (query.Contains("projectsV2"))
            return Fails($"{owner} projects") ?? Data(new
            {
                organization = new
                {
                    projectsV2 = Page(Boards.Where(b => b.Owner == owner).Select(b => (object)new
                    {
                        id = b.Id, number = b.Number, title = b.Title, shortDescription = (string?)null, url = "https://github.test/p", @public = !b.Private, closed = false, updatedAt = b.Updated,
                        repositories = new { totalCount = b.LinkedTotal ?? b.Linked.Count, nodes = b.Linked.Select(r => new { id = r.Id }) }, field = new { options = b.Statuses.Select(s => new { name = s }) },
                        fields = new { nodes = b.Iterations.Count == 0 ? [new { }] : new object[] { new { }, new { name = "Sprint", configuration = new { iterations = b.Iterations.Take(1).Select(Iteration), completedIterations = b.Iterations.Skip(1).Select(Iteration) } } } },
                    })),
                },
            });
        if (query.Contains("{organization")) return Fails($"{owner} repositories") ?? Data(new { organization = new { repositories = Page(Repos.Where(r => r.Owner == owner).Select(Describe)) } });
        var repo = Repos.Single(r => r.Owner == owner && r.Name == Variable("name"));
        var kind = query.Contains("pullRequests(") ? "pullRequests" : query.Contains("issues(") ? "issues" : "releases";
        Asked.Enqueue($"{repo.Full} {kind}");
        var since = body.GetProperty("variables").TryGetProperty("since", out var value) ? value.GetDateTimeOffset() : (DateTimeOffset?)null;
        var page = kind switch
        {
            "issues" => Page(repo.Issues.Where(i => since is null || (i.Updated ?? Day) >= since).Select(i => Content(repo, i))),
            // Newest change first when asked for, as GitHub does.
            "pullRequests" => Page((query.Contains("UPDATED_AT,direction:DESC") ? repo.PullRequests.OrderByDescending(i => i.Updated ?? Day) : repo.PullRequests.AsEnumerable()).Select(i => Content(repo, i))),
            _ => Page(repo.Releases.Select(t => (object)new { id = $"RE_{repo.Name}_{t}", name = t, tagName = t, url = "https://github.test/v", isPrerelease = false, isDraft = false, publishedAt = Day })),
        };
        return Fails($"{repo.Full} {kind}") ?? Data(new { repository = new Dictionary<string, object> { [kind] = page } });
    }

    private static object Describe(Repo r) => new
    {
        id = r.Id, name = r.Name, nameWithOwner = r.Full, description = (string?)null, url = "https://github.test/" + r.Full, visibility = r.Private ? "PRIVATE" : "PUBLIC", createdAt = Day.AddYears(-1),
        isArchived = r.Archived, isFork = r.Fork, isEmpty = false, primaryLanguage = new { name = "C#" }, repositoryTopics = new { nodes = Array.Empty<object>() },
        defaultBranchRef = new
        {
            name = "main",
            target = new
            {
                committedDate = Day,
                history = new
                {
                    nodes = new object[]
                    {
                        new { committedDate = Day, author = new { name = "renovate[bot]", user = (object?)null } },
                        new { committedDate = Day.AddDays(-9), author = new { name = "Someone", user = new { login = "someone" } } },
                    },
                },
            },
        },
        openIssues = Total(r.Issues.Count(i => i.State == "OPEN")), issues = Total(r.Issues.Count), openPullRequests = Total(r.PullRequests.Count(i => i.State == "OPEN")), pullRequests = Total(r.PullRequests.Count),
        releases = Total(r.Releases.Count), refs = new { totalCount = 0, nodes = Array.Empty<object>() },
    };

    /// <summary>A card shows the issue as it is now.</summary>
    private static Item Current(Repo r, Item i) => r.Issues.Concat(r.PullRequests).FirstOrDefault(x => x.Id == i.Id) ?? i;

    private static object Content(Repo r, Item i) => new Dictionary<string, object?>
    {
        ["__typename"] = r.PullRequests.Contains(i) ? "PullRequest" : "Issue", ["id"] = i.Id, ["number"] = i.Number, ["title"] = i.Title, ["url"] = "https://github.test/i", ["state"] = i.State,
        ["createdAt"] = Day.AddDays(-5), ["closedAt"] = i.State == "OPEN" ? null : Day, ["updatedAt"] = i.Updated ?? Day, ["repository"] = new { id = r.Id, nameWithOwner = r.Full, visibility = r.Private ? "PRIVATE" : "PUBLIC" },
        ["labels"] = new { nodes = (i.Labels ?? []).Select(l => new { name = l }) }, ["stateReason"] = null, ["issueType"] = null,
        ["timelineItems"] = new { nodes = (i.ReferencedFrom ?? []).Select(x => new { isCrossRepository = true, source = new { repository = new { id = x } } }) },
    };

    private HttpResponseMessage? Fails(string part) =>
        Failing.Contains(part) ? Json(new { data = (object?)null, errors = new[] { new { type = "FORBIDDEN", message = $"No permission for {part}" } } }) : null;
    private static object Iteration((string Id, string Title, DateOnly Start, int Days) i) => new { id = i.Id, title = i.Title, startDate = i.Start.ToString("yyyy-MM-dd"), duration = i.Days };
    private static object Total(int n) => new { totalCount = n };
    private static object Page(IEnumerable<object> nodes) => new { pageInfo = new { hasNextPage = false, endCursor = (string?)null }, nodes };
    private static HttpResponseMessage Data(object data) => Json(new { data });
    private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
}
