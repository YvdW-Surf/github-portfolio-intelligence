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
