using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

/// <param name="Repository">With its organisation.</param>
/// <param name="ProjectId">The board that the status comes from. Empty for a ticket that is on no visible board.</param>
/// <param name="ParentId">Empty when it has none, or one that the user may not see.</param>
/// <param name="BlockedBy">The visible tickets that it waits for, open or closed.</param>
public sealed record TicketView(long Id, string Title, string? Url, string? Repository, int? Number, bool IsPrivate, WorkItemState State, string? IssueType,
    long? ProjectId, string? Project, string? Status, TicketStage Stage, long? ParentId, IReadOnlyList<long> BlockedBy);

/// <summary>Issues that GitHub links to each other: parent and child, and blocked by.</summary>
public class TicketService(IPortfolioDb db)
{
    /// <summary>Every visible issue with at least one link to another visible issue. A link to anything else is left out.</summary>
    public async Task<IReadOnlyList<TicketView>> LinkedAsync(AccessScope scope, CancellationToken ct)
    {
        var visible = db.VisibleIssues(scope).AsNoTracking();
        var linking = await visible.Where(w => w.ParentGitHubId != null || w.BlockedBy.Count > 0).ToListAsync(ct);
        var targets = linking.SelectMany(w => w.BlockedBy.Append(w.ParentGitHubId!)).OfType<string>().Distinct().ToArray();
        var issues = linking.Concat(await visible.Where(w => targets.Contains(w.GitHubId)).ToListAsync(ct)).DistinctBy(w => w.Id).ToDictionary(w => w.GitHubId);
        long? Id(string? gitHubId) => gitHubId is not null && issues.TryGetValue(gitHubId, out var w) ? w.Id : null;
        var links = issues.Values.ToDictionary(w => w.Id, w => (Parent: Id(w.ParentGitHubId), BlockedBy: w.BlockedBy.Select(Id).OfType<long>().ToList()));
        var linked = links.Where(l => l.Value.Parent is not null || l.Value.BlockedBy.Count > 0)
            .SelectMany(l => l.Value.BlockedBy.Append(l.Key).Append(l.Value.Parent ?? l.Key)).ToHashSet();

        var ids = linked.ToArray();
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

        return [.. from w in issues.Values
                   where linked.Contains(w.Id)
                   orderby w.RepositoryName, w.Number
                   let card = cards.GetValueOrDefault(w.Id)
                   let project = card is null ? null : projects[card.ProjectId]
                   let stage = project is null ? TicketStage.NoBoard : TicketStages.Of(card!.CurrentStatus,
                       card.CurrentStatus is null ? null : mappings.Resolve(project.Id, project.OrganisationId, card.CurrentStatus)?.Mapping, delivered[project.Id])
                   select new TicketView(w.Id, w.Title, w.Url, w.RepositoryName, w.Number, w.IsPrivate, w.State, w.IssueType, project?.Id, project?.Title, card?.CurrentStatus, stage,
                       links[w.Id].Parent, links[w.Id].BlockedBy)];
    }
}
