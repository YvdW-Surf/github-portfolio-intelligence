using System.Net;
using Microsoft.EntityFrameworkCore;
using Portfolio.Api;
using Portfolio.Application;
using Portfolio.Domain;

namespace Portfolio.Tests;

/// <summary>Parent, child and blocked links. I_1 and I_2 are in a public repository, I_9 in a private one.</summary>
public sealed class TicketTests(PostgresServer postgres) : DiscoveryTest(postgres)
{
    private static Task<List<TicketView>> TicketsAsync(HttpClient client) => Get<List<TicketView>>(client, "/api/tickets");

    [Fact]
    public async Task Links_come_with_every_run_although_GitHub_does_not_change_the_issue()
    {
        await ConnectAsync();
        await SyncAsync();
        Assert.Empty(await TicketsAsync(admin));

        // Nothing else changed, and one of the issues is closed.
        GitHub.Links["I_2"] = ("I_9", []);
        GitHub.Links["I_1"] = (null, ["I_2", "I_unknown"]);
        await SyncAsync();
        var tickets = (await TicketsAsync(admin)).ToDictionary(t => (t.Repository, t.Number));
        var (parent, child, waiting) = (tickets[("acme/secret", 1)], tickets[("acme/api", 2)], tickets[("acme/api", 1)]);
        Assert.Equal(3, tickets.Count);
        Assert.Equal((parent.Id, null), (child.ParentId, parent.ParentId));
        // A blocker that nobody knows is left out.
        Assert.Equal([child.Id], waiting.BlockedBy);
        Assert.Equal((true, WorkItemState.Closed), (parent.IsPrivate, child.State));

        GitHub.Links.Clear();
        await SyncAsync();
        Assert.Empty(await TicketsAsync(admin));
    }

    [Fact]
    public async Task An_issue_whose_links_cannot_be_read_keeps_them_and_holds_back_no_other()
    {
        await ConnectAsync();
        GitHub.Links["I_1"] = ("I_9", []);
        await SyncAsync();
        GitHub.Failing.Add("links I_1");
        GitHub.Links["I_1"] = (null, []);
        GitHub.Links["I_2"] = ("I_9", []);
        // The rest was read, so the figures are complete.
        Assert.Equal(SyncState.Succeeded, (await SyncAsync()).State);
        Assert.Equal(2, (await TicketsAsync(admin)).Count(t => t.ParentId is not null));
        Assert.Contains("Some links between issues", await admin.GetStringAsync("/api/sync", Ct));

        GitHub.Failing.Clear();
        GitHub.Failing.Add("links");
        Assert.NotEqual(SyncState.Succeeded, (await SyncAsync()).State);
        Assert.Equal(2, (await TicketsAsync(admin)).Count(t => t.ParentId is not null));
    }

    [Fact]
    public async Task A_link_to_a_hidden_ticket_is_not_shown()
    {
        await ConnectAsync();
        GitHub.Links["I_1"] = ("I_9", ["I_2"]);
        GitHub.Links["I_2"] = ("I_9", []);
        await SyncAsync();
        Assert.Equal(3, (await TicketsAsync(admin)).Count);
        var (_, viewer) = await app.UserAsync(admin, "viewer-one", Role.Viewer);
        Assert.Empty(await TicketsAsync(viewer));
        await GrantAsync("viewer-one", new AccessGrant(acme, false));
        var seen = await TicketsAsync(viewer);
        Assert.Equal([1, 2], seen.Select(t => t.Number));
        Assert.All(seen, t => Assert.Null(t.ParentId));
        Assert.DoesNotContain("Hidden", await viewer.GetStringAsync("/api/tickets", Ct));
        // Only the board with the private card is chosen: that card may be seen, as everywhere else.
        var roadmap = await Db(d => d.Projects.Where(p => p.Title == "Roadmap").Select(p => p.Id).SingleAsync(Ct));
        await GrantAsync("viewer-one", new AccessGrant(acme, false, [roadmap]));
        Assert.Contains("Hidden title", await viewer.GetStringAsync("/api/tickets", Ct));
    }

    [Fact]
    public async Task What_people_wrote_becomes_a_suggestion_until_it_is_a_link()
    {
        await ConnectAsync();
        var api = GitHub.Repos.Single(r => r.Name == "api");
        api.Issues.Add(new("I_4", 4));
        api.Issues.Add(new("I_5", 5));
        GitHub.Bodies["I_1"] = "Steps:\r\n- [ ] Refactor #2\r\n- [x] https://github.com/Acme/Secret/issues/1 first\r\n- [ ] #99 is gone\r\nSee also #5";
        // Both ways, and one that the checklist already shows. The closed one says nothing any more.
        GitHub.Mentions["I_4"] = ["I_1", "I_4", "I_2"];
        GitHub.Mentions["I_1"] = ["I_4", "I_9"];
        await SyncAsync();
        async Task<string[]> Links(HttpClient client)
        {
            var view = await Get<MissingLinksView>(client, "/api/tickets/missing-links");
            var names = view.Tickets.ToDictionary(t => t.Id, t => $"{t.Repository}#{t.Number}");
            return [.. view.Links.Select(l => $"{l.Kind} {names[l.From]} {names[l.To]}").Order()];
        }
        Assert.Equal(["Checklist acme/api#1 acme/api#2", "Checklist acme/api#1 acme/secret#1", "Mention acme/api#4 acme/api#1"], await Links(admin));

        var (_, viewer) = await app.UserAsync(admin, "viewer-one", Role.Viewer);
        await GrantAsync("viewer-one", new AccessGrant(acme, false));
        Assert.Equal(["Checklist acme/api#1 acme/api#2", "Mention acme/api#4 acme/api#1"], await Links(viewer));
        Assert.DoesNotContain("secret", await viewer.GetStringAsync("/api/tickets/missing-links", Ct), StringComparison.OrdinalIgnoreCase);

        // One became a child, one a blocker, and one a child of something else, but that one still mentions the ticket.
        GitHub.Links["I_2"] = ("I_1", []);
        GitHub.Links["I_1"] = (null, ["I_4"]);
        GitHub.Links["I_9"] = ("I_5", []);
        await SyncAsync();
        Assert.Equal(["Mention acme/secret#1 acme/api#1"], await Links(admin));
    }

    [Fact]
    public async Task An_editor_dismisses_a_suggestion_for_everyone_and_can_undo_it()
    {
        await ConnectAsync();
        var api = GitHub.Repos.Single(r => r.Name == "api");
        api.Issues.Add(new("I_4", 4));
        GitHub.Mentions["I_1"] = ["I_4", "I_9"];
        await SyncAsync();
        var ids = await Db(d => d.WorkItems.Where(w => w.Kind == WorkItemKind.Issue).ToDictionaryAsync(w => w.GitHubId, w => w.Id, Ct));
        var (_, editor) = await app.UserAsync(admin, "editor-one", Role.Editor);
        var (_, viewer) = await app.UserAsync(admin, "viewer-one", Role.Viewer);
        await GrantAsync("editor-one", new AccessGrant(acme, false));
        await GrantAsync("viewer-one", new AccessGrant(acme, false));
        Task<HttpResponseMessage> Dismiss(HttpClient client, string one, string other, bool isDismissed = true) => Put(client, $"/api/tickets/missing-links/{ids[one]}/{ids[other]}", new DismissLink(isDismissed));
        async Task<bool> IsDismissed(HttpClient client) => (await Get<MissingLinksView>(client, "/api/tickets/missing-links")).Links.Single(l => l.From == ids["I_4"]).IsDismissed;

        Assert.False(await IsDismissed(viewer));
        Assert.Equal(HttpStatusCode.Forbidden, (await Dismiss(viewer, "I_4", "I_1")).StatusCode);
        // The other ticket is in a private repository.
        Assert.Equal(HttpStatusCode.NotFound, (await Dismiss(editor, "I_9", "I_1")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Dismiss(editor, "I_1", "I_1")).StatusCode);
        // The order does not matter, and twice is the same as once.
        Assert.Equal(HttpStatusCode.NoContent, (await Dismiss(editor, "I_1", "I_4")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Dismiss(editor, "I_4", "I_1")).StatusCode);
        await SyncAsync();
        Assert.True(await IsDismissed(viewer));
        Assert.False((await Get<MissingLinksView>(admin, "/api/tickets/missing-links")).Links.Single(l => l.From == ids["I_9"]).IsDismissed);
        Assert.Equal(HttpStatusCode.NoContent, (await Dismiss(editor, "I_4", "I_1", false)).StatusCode);
        Assert.False(await IsDismissed(viewer));
        Assert.Equal(2, (await Get<List<AuditView>>(admin, "/api/admin/audit")).Count(a => a.Action == "ticket-link.dismiss"));
    }

    [Fact]
    public async Task Epics_that_start_the_same_and_parents_without_a_type_are_suggested()
    {
        await ConnectAsync();
        await SyncAsync();
        GitHub.Links["I_2"] = ("I_1", []);
        await SyncAsync();
        var parent = Assert.Single((await Get<MissingLinksView>(admin, "/api/tickets/missing-links")).Untyped);
        await Db(async d =>
        {
            var issues = await d.WorkItems.Where(w => w.Kind == WorkItemKind.Issue).ToDictionaryAsync(w => w.GitHubId, Ct);
            Assert.Equal(issues["I_1"].Id, parent);
            foreach (var w in issues.Values) (w.IssueType, w.State) = ("Epic", WorkItemState.Open);
            (issues["I_1"].Title, issues["I_9"].Title, issues["I_2"].Title) = ("Move servers to  A", "move  Servers to B", "Move servers later");
            return await d.SaveChangesAsync(Ct);
        });
        var view = await Get<MissingLinksView>(admin, "/api/tickets/missing-links");
        Assert.Empty(view.Untyped);
        // The third has a parent already.
        Assert.Equal(["move  Servers to B", "Move servers to  A"], Assert.Single(view.SimilarEpics).Select(id => view.Tickets.Single(t => t.Id == id).Title));
    }

    [Fact]
    public async Task The_timeline_has_the_linked_tickets_and_the_chosen_ones()
    {
        await ConnectAsync();
        GitHub.Links["I_1"] = ("I_9", []);
        GitHub.Due["I_1"] = new(2027, 2, 1, 0, 0, 0, TimeSpan.Zero);
        await SyncAsync();
        var other = await Db(d => d.WorkItems.Where(w => w.GitHubId == "I_2").Select(w => w.Id).SingleAsync(Ct));
        var secret = await Db(d => d.WorkItems.Where(w => w.GitHubId == "I_9").Select(w => w.Id).SingleAsync(Ct));
        var view = await Get<TimelineView>(admin, "/api/tickets/timeline");
        Assert.Equal(2, view.Tickets.Count);
        Assert.Equal(view.Tickets.Select(t => t.Id).Order(), view.Times.Select(t => t.Id).Order());
        Assert.Equal(new DateOnly(2027, 2, 1), Assert.Single(view.Times, t => t.DueOn is not null).DueOn);
        Assert.Equal(3, (await Get<TimelineView>(admin, $"/api/tickets/timeline?add={other}")).Tickets.Count);
        // The milestone is gone.
        GitHub.Due.Clear();
        await SyncAsync();
        Assert.All((await Get<TimelineView>(admin, "/api/tickets/timeline")).Times, t => Assert.Null(t.DueOn));

        var (_, viewer) = await app.UserAsync(admin, "viewer-one", Role.Viewer);
        await GrantAsync("viewer-one", new AccessGrant(acme, false));
        var seen = await Get<TimelineView>(viewer, $"/api/tickets/timeline?add={secret}&add={other}");
        Assert.Equal((other, other), (Assert.Single(seen.Tickets).Id, Assert.Single(seen.Times).Id));

        async Task<string[]> Find(HttpClient client, string q) => [.. (await Get<List<FoundTicket>>(client, "/api/tickets/find?q=" + Uri.EscapeDataString(q))).Select(t => $"{t.Repository}#{t.Number}")];
        Assert.Equal(["acme/secret#1"], await Find(admin, "TITLE hidden"));
        Assert.Empty(await Find(viewer, "hidden"));
        // Open ones first, but the asked number before those.
        Assert.Equal(["acme/api#1", "acme/api#2"], await Find(viewer, "acme/api"));
        Assert.Equal(["acme/api#2"], await Find(viewer, "api#2"));
        Assert.Empty(await Find(viewer, " "));
    }

    private static readonly DateTimeOffset T0 = new(2026, 11, 2, 9, 0, 0, TimeSpan.Zero);
    private static FlowPeriod Period(string status, int from, int? to, bool known = true) => new(status, T0.AddDays(from), to is { } t ? T0.AddDays(t) : null, known, known ? DataQuality.GitHubHistory : DataQuality.Estimated);

    private static TicketTime TimeOf(WorkItemState state, int? closed, params FlowPeriod[] periods)
    {
        var ticket = new WorkItem { Id = 7, GitHubId = "I_7", State = state, ClosedAt = closed is { } c ? T0.AddDays(c) : null, DueOn = new(2027, 1, 1) };
        if (periods.Length == 0) return TicketTime.Of(ticket, null);
        Mapping? Resolve(FlowCard _, string s) => s switch { "To do" => new(StatusCategory.ToDo, null), "Doing" => new(StatusCategory.Wip, FlowActivity.Active), "Done" => new(StatusCategory.Done, null), _ => null };
        var issue = new FlowIssue(7, "Title", null, null, T0, false, state, ticket.ClosedAt, null, null, [], [new(1, 1, 1, true, periods)]);
        return TicketTime.Of(ticket, FlowMetrics.Evaluate(issue, Resolve, new([]), new(T0.AddDays(50), TimeZoneInfo.Utc, T0, T0.AddDays(50))));
    }

    [Fact]
    public void The_time_of_a_ticket_follows_its_moves()
    {
        static (double?, bool, double?, bool, TicketEnd?) Days(TicketTime t) => ((t.StartedAt - T0)?.TotalDays, t.StartIsKnown, (t.EndedAt - T0)?.TotalDays, t.EndIsKnown, t.End);
        Assert.Equal((null, false, null, false, null), Days(TimeOf(WorkItemState.Open, null, Period("To do", 0, null))));
        Assert.Equal((3, true, null, false, null), Days(TimeOf(WorkItemState.Open, null, Period("To do", 0, 3), Period("Doing", 3, null))));
        Assert.Equal((3, true, 9, true, TicketEnd.Done), Days(TimeOf(WorkItemState.Open, null, Period("Doing", 3, 9), Period("Done", 9, null))));
        // Closing alone is not done.
        Assert.Equal((3, true, 12, true, TicketEnd.Closed), Days(TimeOf(WorkItemState.Closed, 12, Period("Doing", 3, null))));
        Assert.Equal((3, true, 8, true, TicketEnd.Paused), Days(TimeOf(WorkItemState.Open, null, Period("Doing", 3, 5), Period("To do", 5, 6), Period("Doing", 6, 8), Period("To do", 8, null))));
        // First seen in progress, or after a status without a meaning: it started then or earlier.
        Assert.Equal((0, false, null, false, null), Days(TimeOf(WorkItemState.Open, null, Period("Doing", 0, null, known: false))));
        Assert.Equal((4, false, null, false, null), Days(TimeOf(WorkItemState.Open, null, Period("Strange", 0, 4), Period("Doing", 4, null))));
        Assert.Equal((null, false, 0, false, TicketEnd.Done), Days(TimeOf(WorkItemState.Closed, 1, Period("Done", 0, null, known: false))));
        // On no board only the closing is known.
        Assert.Equal((null, false, 5, true, TicketEnd.Closed), Days(TimeOf(WorkItemState.Closed, 5)));
        Assert.Equal((null, false, null, false, null), Days(TimeOf(WorkItemState.Open, null)));
        Assert.Null(TimeOf(WorkItemState.Closed, 5).DueOn);
        Assert.NotNull(TimeOf(WorkItemState.Open, null).DueOn);
    }

    [Theory]
    [InlineData("- [ ] #12", "acme/api#12")]
    [InlineData("  * [X] Do Other/Repo.js#3 and #4", "other/repo.js#3")]
    [InlineData("1. [ ] [title](https://github.com/Acme/web/issues/7#comment)", "acme/web#7")]
    [InlineData("- [ ] a pull request https://github.com/acme/web/pull/7", null)]
    [InlineData("- [ ] colour &#39; and C#7", null)]
    [InlineData("- see #12\n[ ] #13", null)]
    [InlineData(null, null)]
    public void A_checklist_names_issues(string? text, string? expected) => Assert.Equal(expected is null ? [] : [expected], Checklists.Of(text, "Acme/API"));

    [Theory]
    [InlineData("Backlog", StatusCategory.ToDo, null, TicketStage.ToDo)]
    [InlineData("In progress", StatusCategory.Wip, FlowActivity.Active, TicketStage.Development)]
    [InlineData("In review", StatusCategory.Wip, FlowActivity.Active, TicketStage.Review)]
    [InlineData("Testing lane", StatusCategory.Wip, FlowActivity.Active, TicketStage.Review)]
    [InlineData("Latest news", StatusCategory.Wip, FlowActivity.Active, TicketStage.Development)]
    [InlineData("External testing", StatusCategory.Wip, FlowActivity.Active, TicketStage.Delivered)]
    [InlineData("Delivered", StatusCategory.Wip, FlowActivity.Waiting, TicketStage.Delivered)]
    [InlineData("On hold", StatusCategory.Wip, FlowActivity.Waiting, TicketStage.Waiting)]
    [InlineData("Stuck", StatusCategory.Wip, FlowActivity.Blocked, TicketStage.Blocked)]
    [InlineData("Done", StatusCategory.Done, null, TicketStage.Done)]
    [InlineData("Archive", StatusCategory.Excluded, null, TicketStage.Excluded)]
    public void The_stage_follows_the_meaning_of_the_status(string status, StatusCategory category, FlowActivity? activity, TicketStage expected) =>
        Assert.Equal(expected, TicketStages.Of(status, new(category, activity), new(["backlog", "in progress", "in review", "delivered", "done"])));

    [Fact]
    public void A_status_without_a_meaning_has_no_stage()
    {
        Assert.Equal(TicketStage.Unknown, TicketStages.Of("New column", null, new([])));
        Assert.Equal(TicketStage.Unknown, TicketStages.Of(null, null, new([])));
    }
}
