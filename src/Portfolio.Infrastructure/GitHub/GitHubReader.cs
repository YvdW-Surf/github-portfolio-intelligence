using System.Globalization;
using System.Text.Json;
using Portfolio.Application;
using Portfolio.Domain;

namespace Portfolio.Infrastructure.GitHub;

public sealed class GitHubReader(GitHubTransport transport) : IGitHubReader
{
    private static readonly string[] NeededScopes = ["repo", "read:org", "read:project"];
    public int Requests => transport.Requests;
    public DateTimeOffset? WaitingUntil => transport.WaitingUntil;

    public async Task<GitHubAccess> AccessAsync(CancellationToken ct)
    {
        var (user, headers) = await transport.GetAsync(null, "user", ct);
        var granted = headers.TryGetValues("x-oauth-scopes", out var scopes) ? string.Join(',', scopes).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : [];
        // A broader scope includes the narrower one.
        bool Has(string scope) => granted.Contains(scope) || (scope == "read:org" && (granted.Contains("write:org") || granted.Contains("admin:org"))) || (scope == "read:project" && granted.Contains("project"));
        DateTimeOffset? expires = headers.TryGetValues("github-authentication-token-expiration", out var e)
            && DateTimeOffset.TryParse(e.First().Replace(" UTC", "Z"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ? parsed.ToUniversalTime() : null;
        var organisations = await RestAsync(null, "user/orgs", null, o => new GitHubOrganisation(Str(o, "node_id")!, Str(o, "login")!), ct);
        return new(Str(user, "login")!, [.. NeededScopes.Where(s => !Has(s))], expires, [.. organisations.OrderBy(o => o.Login, StringComparer.OrdinalIgnoreCase)]);
    }

    public Task<Listing<RepositoryData>> RepositoriesAsync(string organisation, CancellationToken ct) =>
        PagesAsync(organisation, organisation, """
            query($owner:String!,$after:String){organization(login:$owner){repositories(first:20,after:$after,orderBy:{field:NAME,direction:ASC}){pageInfo{hasNextPage endCursor} nodes{
              id name nameWithOwner description url visibility createdAt isArchived isFork isEmpty primaryLanguage{name} repositoryTopics(first:20){nodes{topic{name}}}
              defaultBranchRef{name target{... on Commit{committedDate history(first:30){nodes{committedDate author{name user{login}}}}}}}
              openIssues:issues(states:OPEN){totalCount} issues{totalCount} openPullRequests:pullRequests(states:OPEN){totalCount} pullRequests{totalCount} releases{totalCount}
              refs(refPrefix:"refs/tags/",first:1,orderBy:{field:TAG_COMMIT_DATE,direction:DESC}){totalCount nodes{name}}}}}}
            """, new { owner = organisation }, d => Prop(d, "organization", "repositories"), ReadRepository, ct);

    private static RepositoryData ReadRepository(JsonElement r)
    {
        var commit = Prop(r, "defaultBranchRef", "target");
        var human = Nodes(commit, "history").FirstOrDefault(c => !IsBot(Prop(c, "author")));
        return new(Str(r, "id")!, Str(r, "name")!, Str(r, "nameWithOwner")!, Str(r, "description"), Str(r, "url")!, Str(r, "visibility") != "PUBLIC", Str(Prop(r, "primaryLanguage"), "name"),
            [.. Nodes(r, "repositoryTopics").Select(t => Str(Prop(t, "topic"), "name")!)], Str(Prop(r, "defaultBranchRef"), "name"), Flag(r, "isFork"), Flag(r, "isEmpty"), Flag(r, "isArchived"),
            Date(r, "createdAt")!.Value, Date(commit, "committedDate"), Date(human, "committedDate"),
            Count(r, "openIssues"), Count(r, "issues"), Count(r, "openPullRequests"), Count(r, "pullRequests"), Count(r, "releases"), Count(r, "refs"), Str(Nodes(r, "refs").FirstOrDefault(), "name"));
    }

    /// <summary>Names are only used here to recognise bots. They are not kept.</summary>
    private static bool IsBot(JsonElement author)
    {
        string[] names = [Str(author, "name") ?? "", Str(Prop(author, "user"), "login") ?? ""];
        return names.Any(n => n.Contains("[bot]", StringComparison.OrdinalIgnoreCase) || new[] { "renovate", "dependabot", "github-actions" }.Any(b => n.StartsWith(b, StringComparison.OrdinalIgnoreCase)));
    }

    private const string ItemFields = "__typename id number title url state createdAt closedAt updatedAt repository{id nameWithOwner visibility} labels(first:50){nodes{name}}";

    // GitHub can filter issues on their update time.
    public Task<Listing<WorkItemData>> IssuesAsync(string repository, DateTimeOffset? since, CancellationToken ct) =>
        RepositoryPagesAsync(repository, "issues", """
            issues(first:50,after:$after,orderBy:{field:CREATED_AT,direction:ASC}FILTER){pageInfo{hasNextPage endCursor} nodes{ ITEM_FIELDS stateReason issueType{name}
              timelineItems(first:50,itemTypes:[CROSS_REFERENCED_EVENT]){nodes{... on CrossReferencedEvent{isCrossRepository source{... on Issue{repository{id}} ... on PullRequest{repository{id}}}}}}}}
            """.Replace("FILTER", since is null ? "" : ",filterBy:{since:$since}"), n => ReadItem(n)!, ct,
            since is null ? null : ("$since:DateTime!", since.Value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)));

    // Pull requests cannot be filtered, so they are read newest change first until an older one comes up.
    public Task<Listing<WorkItemData>> PullRequestsAsync(string repository, DateTimeOffset? since, CancellationToken ct) =>
        RepositoryPagesAsync(repository, "pullRequests",
            "pullRequests(first:100,after:$after,orderBy:{field:ORDER}){pageInfo{hasNextPage endCursor} nodes{ ITEM_FIELDS }}".Replace("ORDER", since is null ? "CREATED_AT,direction:ASC" : "UPDATED_AT,direction:DESC"),
            n => ReadItem(n)!, ct, stop: since is null ? null : i => i.UpdatedAt < since);

    public Task<Listing<ReleaseData>> ReleasesAsync(string repository, CancellationToken ct) =>
        RepositoryPagesAsync(repository, "releases", "releases(first:100,after:$after,orderBy:{field:CREATED_AT,direction:DESC}){pageInfo{hasNextPage endCursor} nodes{id name tagName url isPrerelease isDraft publishedAt}}",
            r => new ReleaseData(Str(r, "id")!, Str(r, "name"), Str(r, "tagName")!, Str(r, "url")!, Flag(r, "isPrerelease"), Flag(r, "isDraft"), Date(r, "publishedAt")), ct);

    public Task<Listing<ProjectData>> ProjectsAsync(string organisation, CancellationToken ct) =>
        PagesAsync(organisation, $"{organisation} projects", """
            query($owner:String!,$after:String){organization(login:$owner){projectsV2(first:20,after:$after,orderBy:{field:NUMBER,direction:ASC}){pageInfo{hasNextPage endCursor} nodes{
              id number title shortDescription url public closed updatedAt repositories(first:100){totalCount nodes{id}}
              field(name:"Status"){... on ProjectV2SingleSelectField{options{name}}}
              fields(first:50){nodes{... on ProjectV2IterationField{name configuration{iterations{id title startDate duration} completedIterations{id title startDate duration}}}}}}}}}
            """, new { owner = organisation }, d => Prop(d, "organization", "projectsV2"), p => new ProjectData(
                Str(p, "id")!, p.GetProperty("number").GetInt32(), Str(p, "title")!, Str(p, "shortDescription"), Str(p, "url")!, !Flag(p, "public"), Flag(p, "closed"), Date(p, "updatedAt")!.Value,
                [.. List(Prop(p, "field"), "options").Select(o => Str(o, "name")!)], [.. Nodes(p, "repositories").Select(r => Str(r, "id")!)], Count(p, "repositories"), ReadIterations(p)), ct);

    /// <summary>A board can have several iteration fields; the one with the most iterations is taken to hold the sprints.</summary>
    private static IterationFieldData? ReadIterations(JsonElement project) => Nodes(project, "fields").Where(f => Prop(f, "configuration").ValueKind == JsonValueKind.Object)
        .Select(f => new IterationFieldData(Str(f, "name")!, [.. List(Prop(f, "configuration"), "iterations").Concat(List(Prop(f, "configuration"), "completedIterations"))
            .Select(i => new IterationData(Str(i, "id")!, Str(i, "title")!, DateOnly.ParseExact(Str(i, "startDate")!, "yyyy-MM-dd", CultureInfo.InvariantCulture), i.GetProperty("duration").GetInt32()))]))
        .Where(f => f.Iterations.Count > 0).MaxBy(f => f.Iterations.Count);

    // GitHub leaves archived items out unless they are requested: 61% of the items found in phase 1.
    public Task<Listing<ProjectItemData>> ProjectItemsAsync(string organisation, string projectId, string? iterationField, CancellationToken ct) =>
        PagesAsync(organisation, "project items", """
            query($id:ID!,$after:String,$iteration:String!,$hasIterations:Boolean!){node(id:$id){... on ProjectV2{items(first:100,after:$after,archivedStates:[ARCHIVED,NOT_ARCHIVED]){pageInfo{hasNextPage endCursor} nodes{
              id isArchived createdAt updatedAt fieldValueByName(name:"Status"){... on ProjectV2ItemFieldSingleSelectValue{name}}
              iteration:fieldValueByName(name:$iteration) @include(if:$hasIterations){... on ProjectV2ItemFieldIterationValue{iterationId}}
              content{__typename ... on DraftIssue{id title createdAt updatedAt} ... on Issue{ ITEM_FIELDS stateReason issueType{name}} ... on PullRequest{ ITEM_FIELDS }}}}}}}
            """, new { id = projectId, iteration = iterationField ?? "", hasIterations = iterationField is not null }, d => Prop(d, "node", "items"), i => new ProjectItemData(
                Str(i, "id")!, StatusKeys.Name(Str(Prop(i, "fieldValueByName"), "name")), Flag(i, "isArchived"), Date(i, "createdAt")!.Value, Date(i, "updatedAt")!.Value, ReadItem(Prop(i, "content")), Str(Prop(i, "iteration"), "iterationId")), ct);

    private const string StatusEvents = "timelineItems(first:100,after:$after,itemTypes:[PROJECT_V2_ITEM_STATUS_CHANGED_EVENT]){pageInfo{hasNextPage endCursor} nodes{"
        + "... on ProjectV2ItemStatusChangedEvent{id createdAt previousStatus status wasAutomated project{id}}}}";
    private const string HistoryQuery = "query($ids:[ID!]!,$after:String){nodes(ids:$ids){... on Issue{id " + StatusEvents + "} ... on PullRequest{id " + StatusEvents + "}}}";

    // The issue keeps the history of every board it is on, including changes made before this application existed.
    public async Task<Listing<StatusEventData>> StatusHistoryAsync(string organisation, IReadOnlyList<string> workItemIds, CancellationToken ct)
    {
        if (workItemIds.Count > IGitHubReader.HistoryBatch) throw new ArgumentException($"At most {IGitHubReader.HistoryBatch} at a time.", nameof(workItemIds));
        var events = new List<StatusEventData>();
        var problems = new HashSet<string>();
        var (data, errors) = await transport.QueryAsync(organisation, HistoryQuery, new Dictionary<string, object?> { ["ids"] = workItemIds, ["after"] = null }, "status history", ct);
        problems.UnionWith(errors);
        var nodes = List(data, "nodes").ToList();
        if (nodes.Count != workItemIds.Count) problems.Add("GitHub did not return the history of every item.");
        foreach (var node in nodes)
        {
            if (Str(node, "id") is not { } id) { problems.Add("GitHub left out the history of something this token may not read."); continue; }
            for (var page = Prop(node, "timelineItems"); ;)
            {
                if (page.ValueKind != JsonValueKind.Object) { problems.Add("GitHub did not return the history."); break; }
                foreach (var e in List(page, "nodes").Where(n => n.ValueKind == JsonValueKind.Object))
                    // A board this token cannot see has no ID here. It is not part of the portfolio.
                    if (Str(Prop(e, "project"), "id") is { } project && Str(e, "id") is { } eventId)
                        events.Add(new(eventId, id, project, StatusKeys.Name(Str(e, "previousStatus")), StatusKeys.Name(Str(e, "status")), Flag(e, "wasAutomated"), Date(e, "createdAt")!.Value));
                if (!Flag(Prop(page, "pageInfo"), "hasNextPage")) break;
                var (more, moreErrors) = await transport.QueryAsync(organisation, HistoryQuery,
                    new Dictionary<string, object?> { ["ids"] = new[] { id }, ["after"] = Str(Prop(page, "pageInfo"), "endCursor") }, "status history", ct);
                problems.UnionWith(moreErrors);
                page = Prop(List(more, "nodes").FirstOrDefault(), "timelineItems");
            }
        }
        return new(events, [.. problems]);
    }

    public async Task<Listing<IssueLinksData>> IssueLinksAsync(string organisation, IReadOnlyList<string> issueIds, bool withMentions, CancellationToken ct)
    {
        if (issueIds.Count > IGitHubReader.LinksBatch) throw new ArgumentException($"At most {IGitHubReader.LinksBatch} at a time.", nameof(issueIds));
        var (data, errors) = await transport.QueryAsync(organisation, """
            query($ids:[ID!]!,$mentions:Boolean!){nodes(ids:$ids){... on Issue{id parent{id} blockedBy(first:50){nodes{id}}
              ... @include(if:$mentions){body repository{nameWithOwner} milestone{dueOn} timelineItems(last:50,itemTypes:[CROSS_REFERENCED_EVENT]){nodes{... on CrossReferencedEvent{source{... on Issue{id}}}}}}}}}
            """, new { ids = issueIds, mentions = withMentions }, "links between issues", ct);
        return new([.. from n in List(data, "nodes")
                       let id = Str(n, "id")
                       where id is not null
                       select new IssueLinksData(id, Str(Prop(n, "parent"), "id"), Ids(Nodes(n, "blockedBy")),
                           withMentions ? Checklists.Of(Str(n, "body"), Str(Prop(n, "repository"), "nameWithOwner") ?? "") : null,
                           withMentions ? Ids(Nodes(n, "timelineItems").Select(e => Prop(e, "source"))) : null,
                           Date(Prop(n, "milestone"), "dueOn") is { } due ? DateOnly.FromDateTime(due.UtcDateTime) : null)], errors);
        static IReadOnlyList<string> Ids(IEnumerable<JsonElement> nodes) => [.. nodes.Select(b => Str(b, "id")).OfType<string>().Distinct().Order(StringComparer.Ordinal)];
    }

    private static WorkItemData? ReadItem(JsonElement n)
    {
        if (Str(n, "id") is not { } id) return null;
        var created = Date(n, "createdAt")!.Value;
        var updated = Date(n, "updatedAt")!.Value;
        if (Str(n, "__typename") == "DraftIssue") return new(id, WorkItemKind.Draft, null, null, Str(n, "title")!, null, WorkItemState.Open, null, null, [], created, null, updated, null);
        var repository = Prop(n, "repository");
        List<string>? references = n.TryGetProperty("timelineItems", out _)
            ? [.. Nodes(n, "timelineItems").Where(e => Flag(e, "isCrossRepository")).Select(e => Str(Prop(e, "source", "repository"), "id")).OfType<string>()] : null;
        return new(id, Str(n, "__typename") == "PullRequest" ? WorkItemKind.PullRequest : WorkItemKind.Issue, new(Str(repository, "id")!, Str(repository, "nameWithOwner")!, Str(repository, "visibility") != "PUBLIC"),
            n.GetProperty("number").GetInt32(), Str(n, "title")!, Str(n, "url"), Str(n, "state") switch { "OPEN" => WorkItemState.Open, "MERGED" => WorkItemState.Merged, _ => WorkItemState.Closed },
            Str(n, "stateReason"), Str(Prop(n, "issueType"), "name"), [.. Nodes(n, "labels").Select(l => Str(l, "name")!)], created, Date(n, "closedAt"), updated, references);
    }

    public async Task<Listing<WorkflowData>> WorkflowsAsync(string repository, CancellationToken ct) =>
        new(await RestAsync(Owner(repository), $"repos/{repository}/actions/workflows", "workflows",
            w => new WorkflowData(w.GetProperty("id").GetInt64(), Str(w, "name")!, Str(w, "path")!, Str(w, "html_url")!, Str(w, "state") == "active"), ct), []);

    public async Task<IReadOnlyList<WorkflowRunData>> RunsAsync(string repository, long workflow, string branch, CancellationToken ct)
    {
        var (body, _) = await transport.GetAsync(Owner(repository), $"repos/{repository}/actions/workflows/{workflow}/runs?branch={Uri.EscapeDataString(branch)}&per_page=30&exclude_pull_requests=true", ct);
        return [.. List(body, "workflow_runs").Select(r =>
        {
            var start = Date(r, "run_started_at") ?? Date(r, "created_at")!.Value;
            var completed = Str(r, "status") == "completed";
            return new WorkflowRunData(r.GetProperty("id").GetInt64(), Str(r, "status")!, Str(r, "conclusion"), Str(r, "head_branch"), Str(r, "event")!, Str(r, "html_url")!, start,
                completed ? (int)Math.Clamp((Date(r, "updated_at")!.Value - start).TotalSeconds, 0, int.MaxValue) : null);
        })];
    }

    private async Task<List<T>> RestAsync<T>(string? organisation, string path, string? property, Func<JsonElement, T> read, CancellationToken ct)
    {
        var all = new List<T>();
        var seen = new HashSet<string>(); // Items can shift to the next page while reading.
        for (var page = 1; ; page++)
        {
            var (body, _) = await transport.GetAsync(organisation, $"{path}?per_page=100&page={page}", ct);
            var items = property is null ? [.. body.EnumerateArray()] : List(body, property).ToList();
            all.AddRange(items.Where(i => seen.Add(i.GetProperty("id").GetRawText())).Select(read));
            if (items.Count < 100) return all;
        }
    }

    /// <param name="extra">One more query variable: its declaration and value.</param>
    private Task<Listing<T>> RepositoryPagesAsync<T>(string repository, string connection, string selection, Func<JsonElement, T> read, CancellationToken ct,
        (string Declaration, object Value)? extra = null, Func<T, bool>? stop = null)
    {
        var variables = new Dictionary<string, object?> { ["owner"] = Owner(repository), ["name"] = repository[(repository.IndexOf('/') + 1)..] };
        if (extra is { } x) variables[x.Declaration[1..x.Declaration.IndexOf(':')]] = x.Value;
        return PagesAsync(Owner(repository), $"{repository} {connection}",
            $"query($owner:String!,$name:String!,$after:String{(extra is { } e ? "," + e.Declaration : "")}){{repository(owner:$owner,name:$name){{" + selection + "}}",
            variables, d => Prop(d, "repository", connection), read, ct, stop);
    }

    /// <param name="stop">Ends the listing at the first item it is true for. That item and the rest are left out.</param>
    private async Task<Listing<T>> PagesAsync<T>(string organisation, string subject, string query, object variables, Func<JsonElement, JsonElement> connection, Func<JsonElement, T> read, CancellationToken ct,
        Func<T, bool>? stop = null)
    {
        query = query.Replace("ITEM_FIELDS", ItemFields);
        var items = new List<T>();
        var seen = new HashSet<string>(); // Items can shift to the next page while reading.
        var problems = new HashSet<string>();
        var values = variables as Dictionary<string, object?> ?? variables.GetType().GetProperties().ToDictionary(p => p.Name, p => p.GetValue(variables));
        for (values["after"] = null; ;)
        {
            var (data, errors) = await transport.QueryAsync(organisation, query, values, subject, ct);
            problems.UnionWith(errors);
            var page = connection(data);
            if (page.ValueKind != JsonValueKind.Object) { problems.Add("GitHub did not return the list."); break; }
            var stopped = false;
            foreach (var node in page.GetProperty("nodes").EnumerateArray())
                if (node.ValueKind != JsonValueKind.Object) problems.Add("GitHub left out something this token may not read.");
                else if (seen.Add(Str(node, "id")!))
                {
                    var item = read(node);
                    if (stop?.Invoke(item) == true) { stopped = true; break; }
                    items.Add(item);
                }
            if (stopped || !Flag(page.GetProperty("pageInfo"), "hasNextPage")) break;
            values["after"] = Str(page.GetProperty("pageInfo"), "endCursor");
        }
        return new(items, [.. problems]);
    }

    private static string Owner(string repository) => repository[..repository.IndexOf('/')];

    // Reading helpers that treat missing and null values the same.
    private static JsonElement Prop(JsonElement e, params ReadOnlySpan<string> path)
    {
        foreach (var name in path) e = e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var next) ? next : default;
        return e;
    }
    private static string? Str(JsonElement e, string name) => Prop(e, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
    private static bool Flag(JsonElement e, string name) => Prop(e, name).ValueKind == JsonValueKind.True;
    private static DateTimeOffset? Date(JsonElement e, string name) => Prop(e, name) is { ValueKind: JsonValueKind.String } v ? v.GetDateTimeOffset().ToUniversalTime() : null;
    private static int Count(JsonElement e, string name) => Prop(e, name, "totalCount") is { ValueKind: JsonValueKind.Number } v ? v.GetInt32() : 0;
    private static IEnumerable<JsonElement> List(JsonElement e, string name) => Prop(e, name) is { ValueKind: JsonValueKind.Array } v ? v.EnumerateArray() : [];
    private static IEnumerable<JsonElement> Nodes(JsonElement e, string name) => List(Prop(e, name), "nodes").Where(n => n.ValueKind == JsonValueKind.Object);
}
