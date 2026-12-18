using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

/// <param name="HasConflict">Rejected by a person, although GitHub itself shows the relationship.</param>
public sealed record RelationshipView(long ProjectId, string ProjectTitle, long RepositoryId, string RepositoryName, RelationshipState State, RelationshipDecision Decision,
    bool IsLinked, int ItemCount, int InferredReferences, bool HasConflict);

public class RelationshipService(IPortfolioDb db, TimeProvider clock)
{
    /// <summary>Synchronisation uses the same lock, so a decision and a new link cannot collide.</summary>
    internal const string Lock = "relationships";

    public async Task<IReadOnlyList<RelationshipView>> ListAsync(AccessScope scope, CancellationToken ct)
    {
        var rows = await (from x in db.ProjectRepositories.AsNoTracking()
                          join p in db.Projects.VisibleTo(scope) on x.ProjectId equals p.Id
                          join r in db.Repositories.VisibleTo(scope) on x.RepositoryId equals r.Id
                          orderby p.Title, r.FullName
                          select new { x, p.Title, r.FullName }).ToListAsync(ct);
        return [.. from row in rows
                   let x = row.x
                   let state = ProjectRepository.StateOf(x.IsLinked, x.ItemCount, x.InferredReferences, x.Decision)
                   where state is not null
                   select new RelationshipView(x.ProjectId, row.Title, x.RepositoryId, row.FullName, state.Value, x.Decision, x.IsLinked, x.ItemCount, x.InferredReferences,
                       state == RelationshipState.Rejected && (x.IsLinked || x.ItemCount > 0))];
    }

    /// <param name="decision">None returns to what GitHub shows.</param>
    public async Task DecideAsync(long actorId, AccessScope scope, long projectId, long repositoryId, RelationshipDecision decision, CancellationToken ct)
    {
        if (!await db.Projects.VisibleTo(scope).AnyAsync(p => p.Id == projectId, ct) || !await db.Repositories.VisibleTo(scope).AnyAsync(r => r.Id == repositoryId, ct))
            throw new RuleException("Project or repository not found.", RuleError.NotFound);
        await db.ExclusiveAsync(Lock, async () =>
        {
            var row = await db.ProjectRepositories.SingleOrDefaultAsync(x => x.ProjectId == projectId && x.RepositoryId == repositoryId, ct);
            if (row is null) db.ProjectRepositories.Add(row = new ProjectRepository { ProjectId = projectId, RepositoryId = repositoryId });
            var old = row.Decision;
            row.Decision = decision;
            // Names can be private and every administrator can read the audit log, so it holds only numbers.
            db.AuditEntries.Add(AuditFactory.Create(clock, actorId, "relationship.decide", $"project {projectId}, repository {repositoryId}", new { decision = old }, new { decision }));
            return await db.SaveChangesAsync(ct);
        }, ct);
    }
}
