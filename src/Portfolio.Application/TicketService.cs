using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

/// <param name="Repository">With its organisation.</param>
/// <param name="ProjectId">The board that the status comes from. Empty for a ticket that is on no visible board.</param>
/// <param name="ParentId">Empty when it has none, or one that the user may not see.</param>
/// <param name="BlockedBy">The visible tickets that it waits for, open or closed.</param>
public sealed record TicketView(long Id, string Title, string? Url, string? Repository, int? Number, bool IsPrivate, WorkItemState State, string? IssueType,
    long? ProjectId, string? Project, string? Status, TicketStage Stage, long? ParentId, IReadOnlyList<long> BlockedBy);

public enum MissingLinkKind { Checklist, Mention }
/// <param name="From">The ticket with the checklist or the mention.</param>
/// <param name="To">The ticket that it names.</param>
/// <param name="IsDismissed">A person decided that these tickets need no link.</param>
public sealed record MissingLink(MissingLinkKind Kind, long From, long To, bool IsDismissed);
/// <param name="Tickets">Every ticket that the other lists name.</param>
/// <param name="SimilarEpics">Open epics without a parent whose titles start the same.</param>
/// <param name="Untyped">Open tickets at the top of a tree without a type for that level.</param>
public sealed record MissingLinksView(IReadOnlyList<TicketView> Tickets, IReadOnlyList<MissingLink> Links, IReadOnlyList<IReadOnlyList<long>> SimilarEpics, IReadOnlyList<long> Untyped);

public sealed record TimelineView(IReadOnlyList<TicketView> Tickets, IReadOnlyList<TicketTime> Times);
public sealed record FoundTicket(long Id, string Title, string? Repository, int? Number, WorkItemState State);

/// <summary>Issues that GitHub links to each other: parent and child, and blocked by.</summary>
public class TicketService(IPortfolioDb db, FlowService flow, TimeProvider clock)
{
    /// <summary>Every visible issue with at least one link to another visible issue. A link to anything else is left out.</summary>
    public async Task<IReadOnlyList<TicketView>> LinkedAsync(AccessScope scope, CancellationToken ct) => (await LoadLinkedAsync(scope, [], ct)).Views;

    /// <summary>The linked tickets with the time of the work on them.</summary>
    /// <param name="others">Tickets without links that have to be there too.</param>
    public async Task<TimelineView> TimelineAsync(AccessScope scope, long[] others, CancellationToken ct)
    {
        var (tickets, views) = await LoadLinkedAsync(scope, others, ct);
        var data = await flow.LoadAsync(scope, new FlowFilter(null, null, null, null), ct, [.. tickets.Select(w => w.Id)]);
        var items = data.Evaluate(data.Mappings).ToDictionary(i => i.Issue.WorkItemId);
        return new(views, [.. tickets.Select(w => TicketTime.Of(w, items.GetValueOrDefault(w.Id)))]);
    }

    private const int MostFound = 20;

    /// <summary>Tickets that have every word in their title, or in their repository and number, such as "acme/api#12". Open ones first.</summary>
    public async Task<IReadOnlyList<FoundTicket>> FindAsync(AccessScope scope, string? text, CancellationToken ct)
    {
        var words = (text ?? "").ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is 0 or > 10) return [];
        var found = db.VisibleIssues(scope).AsNoTracking();
        foreach (var word in words) found = found.Where(w => (w.Title + " " + (w.RepositoryName ?? "") + "#" + w.Number).ToLower().Contains(word));
        var number = words.Select(w => int.TryParse(w[(w.LastIndexOf('#') + 1)..], out var n) ? n : (int?)null).FirstOrDefault(n => n is not null);
        return await found.OrderByDescending(w => number != null && w.Number == number).ThenByDescending(w => w.State == WorkItemState.Open).ThenByDescending(w => w.UpdatedAt).ThenBy(w => w.Id)
            .Take(MostFound).Select(w => new FoundTicket(w.Id, w.Title, w.RepositoryName, w.Number, w.State)).ToListAsync(ct);
    }

    private async Task<(IReadOnlyList<WorkItem> Tickets, IReadOnlyList<TicketView> Views)> LoadLinkedAsync(AccessScope scope, long[] others, CancellationToken ct)
    {
        var visible = db.VisibleIssues(scope).AsNoTracking();
        var linking = await visible.Where(w => w.ParentGitHubId != null || w.BlockedBy.Count > 0).ToListAsync(ct);
        var targets = linking.SelectMany(w => w.BlockedBy.Append(w.ParentGitHubId!)).OfType<string>().Distinct().ToArray();
        var issues = linking.Concat(await visible.Where(w => targets.Contains(w.GitHubId) || others.Contains(w.Id)).ToListAsync(ct)).DistinctBy(w => w.Id).ToDictionary(w => w.GitHubId);
        var links = Links(issues);
        var linked = links.Where(l => l.Value.Parent is not null || l.Value.BlockedBy.Count > 0)
            .SelectMany(l => l.Value.BlockedBy.Append(l.Key).Append(l.Value.Parent ?? l.Key)).Concat(others).ToHashSet();
        var tickets = issues.Values.Where(w => linked.Contains(w.Id)).ToList();
        return (tickets, await ViewsAsync(scope, tickets, links, ct));
    }

    /// <summary>
    /// What people wrote in open tickets, or show in their titles, but did not make a link on GitHub. These are only suggestions.
    /// Tickets that the user may not see are left out, as if they were not named.
    /// </summary>
    public async Task<MissingLinksView> MissingAsync(AccessScope scope, CancellationToken ct)
    {
        var visible = db.VisibleIssues(scope).AsNoTracking();
        var open = await visible.Where(w => w.State == WorkItemState.Open).ToDictionaryAsync(w => w.GitHubId, ct);
        var dismissed = (await db.DismissedLinks.AsNoTracking().Select(x => new { x.FirstId, x.SecondId }).ToListAsync(ct)).Select(x => (x.FirstId, x.SecondId)).ToHashSet();
        var links = new List<MissingLink>();
        var seen = new HashSet<(long, long)>();
        void Suggest(MissingLinkKind kind, WorkItem from, WorkItem to)
        {
            var isLinked = from.ParentGitHubId == to.GitHubId || to.ParentGitHubId == from.GitHubId || from.BlockedBy.Contains(to.GitHubId) || to.BlockedBy.Contains(from.GitHubId);
            var pair = DismissedLink.Pair(from.Id, to.Id);
            if (from.Id != to.Id && !isLinked && seen.Add(pair)) links.Add(new(kind, from.Id, to.Id, dismissed.Contains(pair)));
        }

        // A closed ticket in the checklist of an open one still belongs to it.
        var keys = open.Values.SelectMany(w => w.Checklist).Distinct().ToArray();
        var named = (await visible.Where(w => w.RepositoryName != null && keys.Contains(w.RepositoryName.ToLower() + "#" + w.Number)).ToListAsync(ct))
            .GroupBy(w => Checklists.Key(w.RepositoryName!, w.Number!.Value)).ToDictionary(g => g.Key, g => g.First());
        foreach (var w in open.Values.OrderBy(w => w.Id))
            foreach (var key in w.Checklist)
                // A ticket has one parent, so one that has it cannot get another.
                if (named.GetValueOrDefault(key) is { ParentGitHubId: null } child) Suggest(MissingLinkKind.Checklist, w, child);
        foreach (var w in open.Values.OrderBy(w => w.Id))
            foreach (var id in w.MentionedIn)
                if (open.GetValueOrDefault(id) is { } from) Suggest(MissingLinkKind.Mention, from, w);

        var parents = (await visible.Where(w => w.ParentGitHubId != null).Select(w => w.ParentGitHubId!).Distinct().ToListAsync(ct)).ToHashSet();
        var roots = open.Values.Where(w => w.ParentGitHubId is null).OrderBy(w => w.Title, StringComparer.OrdinalIgnoreCase).ThenBy(w => w.Id).ToList();
        // Two words, because one is often only a kind of work, such as "Add".
        var similar = roots.Where(w => TicketLevels.IsEpic(w.IssueType)).Select(w => (w.Id, Start: w.Title.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
            .Where(w => w.Start.Length > 1).GroupBy(w => (w.Start[0], w.Start[1])).Where(g => g.Count() > 1).Select(g => (IReadOnlyList<long>)[.. g.Select(w => w.Id)]).ToList();
        var untyped = roots.Where(w => parents.Contains(w.GitHubId) && !TicketLevels.IsHigher(w.IssueType)).Select(w => w.Id).ToList();

        var ids = links.SelectMany(l => new[] { l.From, l.To }).Concat(similar.SelectMany(s => s)).Concat(untyped).ToHashSet();
        var all = open.Values.Concat(named.Values).DistinctBy(w => w.Id).ToDictionary(w => w.GitHubId);
        return new(await ViewsAsync(scope, [.. all.Values.Where(w => ids.Contains(w.Id))], Links(all), ct), links, similar, untyped);
    }

    /// <summary>Dismisses a suggestion for everyone, or brings it back. GitHub does not change.</summary>
    public async Task DismissAsync(long actorId, AccessScope scope, long one, long other, bool isDismissed, CancellationToken ct)
    {
        var (first, second) = DismissedLink.Pair(one, other);
        if (first == second || await db.VisibleIssues(scope).CountAsync(w => w.Id == first || w.Id == second, ct) != 2) throw new RuleException("Ticket not found.", RuleError.NotFound);
        await db.ExclusiveAsync("missing-links", async () =>
        {
            var row = await db.DismissedLinks.SingleOrDefaultAsync(x => x.FirstId == first && x.SecondId == second, ct);
            if (row is not null == isDismissed) return 0;
            if (row is null) db.DismissedLinks.Add(new() { FirstId = first, SecondId = second });
            else db.DismissedLinks.Remove(row);
            // Names can be private and every administrator can read the audit log, so it holds only numbers.
            db.AuditEntries.Add(AuditFactory.Create(clock, actorId, "ticket-link.dismiss", $"tickets {first} and {second}", new { isDismissed = !isDismissed }, new { isDismissed }));
            return await db.SaveChangesAsync(ct);
        }, ct);
    }

    private static Dictionary<long, (long? Parent, List<long> BlockedBy)> Links(Dictionary<string, WorkItem> issues)
    {
        long? Id(string? gitHubId) => gitHubId is not null && issues.TryGetValue(gitHubId, out var w) ? w.Id : null;
        return issues.Values.ToDictionary(w => w.Id, w => (Parent: Id(w.ParentGitHubId), BlockedBy: w.BlockedBy.Select(Id).OfType<long>().ToList()));
    }

    /// <summary>The tickets with the status of their board.</summary>
    private async Task<IReadOnlyList<TicketView>> ViewsAsync(AccessScope scope, IReadOnlyList<WorkItem> issues, Dictionary<long, (long? Parent, List<long> BlockedBy)> links, CancellationToken ct)
    {
        var ids = issues.Select(w => w.Id).ToArray();
        var cards = (await (from i in db.BoardItems(scope).AsNoTracking()
                            join p in db.Projects on i.ProjectId equals p.Id
                            where i.WorkItemId != null && ids.Contains(i.WorkItemId.Value) && p.MissingSince == null
                            select new { WorkItemId = i.WorkItemId!.Value, i.ProjectId, i.CurrentStatus, i.UpdatedAt, IsOpen = !p.IsClosed && !i.IsArchived }).ToListAsync(ct))
            // One board gives the status: an open one, and then the one with the latest change.
            .GroupBy(c => c.WorkItemId).ToDictionary(g => g.Key, g => g.OrderByDescending(c => c.IsOpen).ThenByDescending(c => c.UpdatedAt).ThenBy(c => c.ProjectId).First());
        var projectIds = cards.Values.Select(c => c.ProjectId).Distinct().ToArray();
        var projects = await db.Projects.AsNoTracking().Include(p => p.Statuses).Where(p => projectIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var delivered = projects.Values.ToDictionary(p => p.Id, p => new DeliveredStatuses([.. p.Statuses.Where(s => s.IsCurrent).OrderBy(s => s.Position).Select(s => StatusKeys.Of(s.Name))]));
        var mappings = new MappingSet(await db.StatusMappings.AsNoTracking().ToListAsync(ct));

        return [.. from w in issues
                   orderby w.RepositoryName, w.Number
                   let card = cards.GetValueOrDefault(w.Id)
                   let project = card is null ? null : projects[card.ProjectId]
                   let stage = project is null ? TicketStage.NoBoard : TicketStages.Of(card!.CurrentStatus,
                       card.CurrentStatus is null ? null : mappings.Resolve(project.Id, project.OrganisationId, card.CurrentStatus)?.Mapping, delivered[project.Id])
                   select new TicketView(w.Id, w.Title, w.Url, w.RepositoryName, w.Number, w.IsPrivate, w.State, w.IssueType, project?.Id, project?.Title, card?.CurrentStatus, stage,
                       links[w.Id].Parent, links[w.Id].BlockedBy)];
    }
}
