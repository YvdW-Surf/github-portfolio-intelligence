using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

/// <param name="RoleSetByHand">An Editor chose the role; the synchronisation leaves it alone.</param>
public sealed record RepositoryHealthView(long RepositoryId, RepositoryRole Role, bool RoleSetByHand, int? Score, bool IsIncomplete, string? NoScore,
    double Earned, int Possible, int WarningMonths, int CriticalMonths, IReadOnlyList<HealthLine> Lines);

/// <param name="Role">Empty returns the repository to the role the synchronisation suggests.</param>
public sealed record SetRepositoryRole(RepositoryRole? Role);

/// <param name="Own">The weight on this level.</param>
/// <param name="Inherited">What applies without one: the portfolio's weight or the starting weight.</param>
public sealed record HealthWeightRow(RepositoryRole Role, HealthIndicator Indicator, IndicatorWeight? Own, IndicatorWeight Inherited);

public sealed record HealthRulesView(long? OrganisationId, string Title, bool CanEdit, IReadOnlyList<HealthWeightRow> Weights);

/// <param name="Weight">Empty with <paramref name="IsEnabled"/> empty removes the weight on this level, so the inherited one applies again.</param>
public sealed record SetHealthWeight(long? OrganisationId, RepositoryRole Role, HealthIndicator Indicator, int? Weight, bool? IsEnabled);

/// <summary>Repository health: an explained score per repository, and the weights behind it.</summary>
public class HealthService(IPortfolioDb db, TimeProvider clock)
{
    public async Task<IReadOnlyList<RepositoryHealthView>> ListAsync(AccessScope scope, CancellationToken ct)
    {
        var repositories = await db.Repositories.AsNoTracking().VisibleTo(scope).Where(r => r.MissingSince == null).ToListAsync(ct);
        return await ScoreAsync(scope, repositories, ct);
    }

    public async Task<RepositoryHealthView> SetRoleAsync(long actorId, AccessScope scope, long repositoryId, SetRepositoryRole body, CancellationToken ct)
    {
        var repository = await db.Repositories.VisibleTo(scope).SingleOrDefaultAsync(r => r.Id == repositoryId, ct) ?? throw new RuleException("Repository not found.", RuleError.NotFound);
        var old = repository.RoleSetBy is null ? null : repository.Role.ToString();
        if (body.Role is { } role)
        {
            if (!Enum.IsDefined(role)) throw new RuleException("Unknown role.");
            (repository.Role, repository.RoleSetBy, repository.RoleSetAt) = (role, actorId, clock.GetUtcNow());
        }
        else
        {
            // The suggestion from what GitHub showed at the last synchronisation; the next run refreshes it.
            var issues = await db.WorkItems.CountAsync(w => w.RepositoryId == repositoryId && w.Kind == WorkItemKind.Issue, ct);
            (repository.Role, repository.RoleSetBy, repository.RoleSetAt) = (Repository.SuggestRole(repository.IsFork, repository.IsEmpty, repository.PrimaryLanguage, issues), null, null);
        }
        var now = body.Role?.ToString();
        if (old != now) db.AuditEntries.Add(AuditFactory.Create(clock, actorId, "repository.role", repository.Id.ToString(), old, now));
        await db.SaveChangesAsync(ct);
        return (await ScoreAsync(scope, [repository], ct)).Single();
    }

    public async Task<HealthRulesView> RulesAsync(AccessScope scope, bool isAdministrator, long? organisationId, CancellationToken ct)
    {
        var (title, canEdit) = await LevelAsync(scope, isAdministrator, organisationId, false, ct);
        var rules = await db.HealthRules.AsNoTracking().Where(r => r.OrganisationId == null || r.OrganisationId == organisationId).ToListAsync(ct);
        var rows = new List<HealthWeightRow>();
        foreach (var role in Health.ScoredRoles)
            foreach (var indicator in Health.Indicators)
            {
                if (Health.Default(role, indicator) is null) continue;
                var own = rules.FirstOrDefault(r => r.OrganisationId == organisationId && r.Role == role && r.Indicator == indicator);
                var inherited = organisationId is null ? Health.Default(role, indicator)! : Health.Resolve(rules.Where(r => r.OrganisationId is null), null, role, indicator)!;
                rows.Add(new(role, indicator, own is null ? null : new(own.Weight, own.IsEnabled), inherited));
            }
        return new(organisationId, title, canEdit, rows);
    }

    public Task<HealthRulesView> SetWeightAsync(long actorId, AccessScope scope, bool isAdministrator, SetHealthWeight body, CancellationToken ct) =>
        db.ExclusiveAsync("health-rules", async () =>
        {
            var (title, _) = await LevelAsync(scope, isAdministrator, body.OrganisationId, true, ct);
            if (Health.Default(body.Role, body.Indicator) is null) throw new RuleException("This indicator does not apply to this kind of repository.");
            if ((body.Weight is null) != (body.IsEnabled is null)) throw new RuleException("Give a weight and whether it is switched on, or neither to restore the inherited weight.");
            if (body.Weight is < 0 or > 100) throw new RuleException("Enter a weight from 0 to 100.");

            var current = await db.HealthRules.SingleOrDefaultAsync(r => r.OrganisationId == body.OrganisationId && r.Role == body.Role && r.Indicator == body.Indicator, ct);
            object? old = current is null ? null : new { current.Weight, current.IsEnabled };
            object? now = body.Weight is null ? null : new { Weight = body.Weight.Value, IsEnabled = body.IsEnabled!.Value };
            if (body.Weight is null) { if (current is not null) db.HealthRules.Remove(current); }
            else
            {
                if (current is null) db.HealthRules.Add(current = new HealthRule { OrganisationId = body.OrganisationId, Role = body.Role, Indicator = body.Indicator });
                (current.Weight, current.IsEnabled, current.ChangedBy, current.ChangedAt) = (body.Weight.Value, body.IsEnabled!.Value, actorId, clock.GetUtcNow());
            }
            if (old is not null || now is not null)
                db.AuditEntries.Add(AuditFactory.Create(clock, actorId, "health.weight", $"{body.Role} {body.Indicator} ({body.OrganisationId?.ToString() ?? "portfolio"})", old, now));
            await db.SaveChangesAsync(ct);
            return await RulesAsync(scope, isAdministrator, body.OrganisationId, ct);
        }, ct);

    private async Task<IReadOnlyList<RepositoryHealthView>> ScoreAsync(AccessScope scope, IReadOnlyList<Repository> repositories, CancellationToken ct)
    {
        var ids = repositories.Select(r => r.Id).ToArray();
        var workflows = await db.Workflows.AsNoTracking().Where(w => ids.Contains(w.RepositoryId) && w.IsActive && !w.IsGitHubManaged && w.MissingSince == null)
            .Select(w => new { w.Id, w.RepositoryId, w.State }).ToListAsync(ct);
        var workflowIds = workflows.Select(w => w.Id).ToArray();
        var lastSuccess = (await (from run in db.WorkflowRuns.AsNoTracking()
                                  join w in db.Workflows on run.WorkflowId equals w.Id
                                  join r in db.Repositories on w.RepositoryId equals r.Id
                                  where workflowIds.Contains(run.WorkflowId) && run.Status == "completed" && run.Conclusion == "success" && run.Branch == r.DefaultBranch
                                  group run by w.RepositoryId into g
                                  select new { RepositoryId = g.Key, At = g.Max(x => x.StartedAt) }).ToListAsync(ct)).ToDictionary(x => x.RepositoryId, x => x.At);
        var released = (await db.Releases.AsNoTracking().Where(r => ids.Contains(r.RepositoryId) && r.PublishedAt != null && !r.IsDraft && r.MissingSince == null)
            .Select(r => r.RepositoryId).Distinct().ToListAsync(ct)).ToHashSet();
        var projects = db.Projects.VisibleTo(scope).Select(p => p.Id);
        var related = (await db.ProjectRepositories.AsNoTracking().Where(x => ids.Contains(x.RepositoryId) && projects.Contains(x.ProjectId)).ToListAsync(ct))
            .Where(x => ProjectRepository.StateOf(x.IsLinked, x.ItemCount, x.InferredReferences, x.Decision) == RelationshipState.Confirmed)
            .CountBy(x => x.RepositoryId).ToDictionary();
        var rules = await db.HealthRules.AsNoTracking().ToListAsync(ct);
        var settings = await db.Settings.AsNoTracking().Where(s => s.Key == SettingCatalogue.StaleWarningMonths || s.Key == SettingCatalogue.StaleCriticalMonths).ToListAsync(ct);
        var byRepository = workflows.ToLookup(w => w.RepositoryId, w => w.State);
        var now = clock.GetUtcNow();

        return [.. repositories.OrderBy(r => r.FullName).Select(r =>
        {
            var warning = int.Parse(SettingCatalogue.Resolve(SettingCatalogue.Find(SettingCatalogue.StaleWarningMonths)!, settings, r.OrganisationId));
            var critical = Math.Max(warning, int.Parse(SettingCatalogue.Resolve(SettingCatalogue.Find(SettingCatalogue.StaleCriticalMonths)!, settings, r.OrganisationId)));
            var own = byRepository[r.Id].ToList();
            var facts = new HealthFacts(r.Role, r.IsArchived, r.IsEmpty, r.LastCommitAt, r.LastHumanCommitAt, r.WorkflowsReadAt is null ? null : Ci.OfRepository(own), own.Count > 0,
                lastSuccess.TryGetValue(r.Id, out var at) ? at : null, related.GetValueOrDefault(r.Id), released.Contains(r.Id));
            var score = Health.Score(facts, i => Health.Resolve(rules, r.OrganisationId, r.Role, i), new(warning, critical), now);
            return new RepositoryHealthView(r.Id, r.Role, r.RoleSetBy is not null, score.Score, score.IsIncomplete, score.NoScore, score.Earned, score.Possible, warning, critical, score.Lines);
        })];
    }

    /// <summary>The portfolio's weights apply to organisations an editor may not see, and an organisation's to its private repositories.</summary>
    private async Task<(string Title, bool CanEdit)> LevelAsync(AccessScope scope, bool isAdministrator, long? organisationId, bool edit, CancellationToken ct)
    {
        if (organisationId is { } id)
        {
            if (!scope.Organisations.Contains(id)) throw new RuleException("Organisation not found.", RuleError.NotFound);
            var seesEverything = scope.WithPrivate.Contains(id);
            if (edit && !seesEverything) throw new RuleException("Changing the organisation's health weights needs access to its private data, because they also apply to its private repositories.", RuleError.Forbidden);
            return (await db.Organisations.AsNoTracking().Where(o => o.Id == id).Select(o => o.Login).SingleAsync(ct), seesEverything);
        }
        if (edit && !isAdministrator) throw new RuleException("Only administrators change the weights for all organisations, because they also apply to organisations you may not see.", RuleError.Forbidden);
        return ("All organisations", isAdministrator);
    }
}
