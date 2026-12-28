using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

/// <param name="Names">How the status is written on the boards, also in history. They share one key.</param>
/// <param name="IsOnBoard">A board in this scope has the status now. Otherwise it is only in history.</param>
/// <param name="Items">Cards in this status now.</param>
/// <param name="Own">The mapping on this level.</param>
/// <param name="Inherited">What applies without one, and from which level.</param>
/// <param name="Suggestion">Has no effect until someone confirms it.</param>
public sealed record StatusRow(string Key, IReadOnlyList<string> Names, bool IsOnBoard, int Items, Mapping? Own, Mapping? Inherited, MappingLevel? InheritedFrom, Mapping? Suggestion);

public sealed record StatusLevelView(MappingLevel Level, long? OrganisationId, long? ProjectId, string Title, bool CanEdit, int NeedsDecision, IReadOnlyList<StatusRow> Statuses);

/// <param name="Category">Empty removes the mapping on this level, so the inherited one applies again.</param>
/// <param name="Activity">Only for WIP.</param>
/// <param name="AfterDevelopment">Only for WIP: whether development is finished, for the sprint report. Empty lets the name and the column order decide.</param>
public sealed record StatusChange(string StatusKey, StatusCategory? Category, FlowActivity? Activity, bool? AfterDevelopment = null);

public sealed record SaveStatuses(long? OrganisationId, long? ProjectId, IReadOnlyList<StatusChange> Changes);

public sealed record FlowSummary(int Completed, double? MedianCycleDays, double? CycleCoverage, int Unmapped);

public sealed record StatusPreview(FlowSummary Before, FlowSummary After);

public sealed record RuleView(long Id, MappingLevel Level, long? OrganisationId, long? ProjectId, RulePurpose Purpose, RuleMatch MatchOn, string MatchValue, string? Result, int Priority);

public sealed record NewRule(long? OrganisationId, long? ProjectId, RulePurpose Purpose, RuleMatch MatchOn, string MatchValue, string? Result, int Priority);

/// <summary>
/// Status mappings and classification rules on three levels. A level of the whole portfolio also affects organisations an editor
/// may not see, so only administrators change it.
/// </summary>
public class FlowConfigurationService(IPortfolioDb db, FlowService flow, TimeProvider clock)
{
    private const string Lock = "flow-configuration";

    public async Task<StatusLevelView> StatusesAsync(AccessScope scope, bool isAdministrator, long? organisationId, long? projectId, CancellationToken ct)
    {
        var (level, title, projectOrganisation, canEdit) = await LevelAsync(scope, isAdministrator, organisationId, projectId, edit: false, ct);
        var projects = db.Projects.AsNoTracking().VisibleTo(scope).Where(p => p.MissingSince == null
            && (organisationId == null || p.OrganisationId == organisationId) && (projectId == null || p.Id == projectId));
        var onBoards = await projects.SelectMany(p => p.Statuses).Select(s => new { s.Name, s.IsCurrent }).ToListAsync(ct);
        var cards = db.BoardItems(scope).Where(i => projects.Any(p => p.Id == i.ProjectId));
        var current = await cards.Where(i => i.CurrentStatus != null && i.CurrentStatus.Trim() != "").GroupBy(i => i.CurrentStatus!).Select(g => new { Name = g.Key, Count = g.Count() }).ToListAsync(ct);
        var inHistory = await (from x in db.StatusPeriods.AsNoTracking() join i in cards on x.ProjectItemId equals i.Id where x.Status != null && x.Status.Trim() != "" select x.Status!).Distinct().ToListAsync(ct);
        var mappings = new MappingSet(await db.StatusMappings.AsNoTracking().ToListAsync(ct));
        var own = await db.StatusMappings.AsNoTracking().Where(m => m.ProjectId == projectId && (projectId != null || m.OrganisationId == organisationId)).ToDictionaryAsync(m => m.StatusKey, ct);

        var names = onBoards.Select(s => s.Name).Concat(current.Select(c => c.Name)).Concat(inHistory);
        var rows = names.GroupBy(StatusKeys.Of).Where(g => g.Key.Length > 0).Select(g =>
        {
            var inherited = mappings.Inherited(organisationId, projectId, projectOrganisation, g.Key);
            var mine = own.GetValueOrDefault(g.Key);
            return new StatusRow(g.Key, [.. g.Distinct().Order()], onBoards.Any(s => s.IsCurrent && StatusKeys.Of(s.Name) == g.Key),
                current.Where(c => StatusKeys.Of(c.Name) == g.Key).Sum(c => c.Count), mine is null ? null : mine.ToMapping(),
                inherited?.Mapping, inherited?.Level, StatusKeys.Suggest(g.Key));
        }).OrderByDescending(r => r.IsOnBoard).ThenByDescending(r => r.Items).ThenBy(r => r.Key).ToList();
        return new(level, organisationId, projectId, title, canEdit, rows.Count(r => r.Own is null && r.Inherited is null), rows);
    }

    public async Task<StatusLevelView> SaveStatusesAsync(long actorId, AccessScope scope, bool isAdministrator, SaveStatuses body, CancellationToken ct)
    {
        var (level, _, _, _) = await LevelAsync(scope, isAdministrator, body.OrganisationId, body.ProjectId, edit: true, ct);
        var changes = Validate(body.Changes);
        await db.ExclusiveAsync(Lock, async () =>
        {
            var existing = await db.StatusMappings.Where(m => m.ProjectId == body.ProjectId && (body.ProjectId != null || m.OrganisationId == body.OrganisationId)).ToDictionaryAsync(m => m.StatusKey, ct);
            var now = clock.GetUtcNow();
            foreach (var change in changes)
            {
                var row = existing.GetValueOrDefault(change.StatusKey);
                if (change.Category is not { } category) { if (row is not null) db.StatusMappings.Remove(row); continue; }
                if (row is null) db.StatusMappings.Add(row = new StatusMapping { OrganisationId = body.ProjectId is null ? body.OrganisationId : null, ProjectId = body.ProjectId, StatusKey = change.StatusKey });
                (row.Category, row.Activity, row.AfterDevelopment, row.ConfirmedBy, row.ConfirmedAt) = (category, change.Activity, change.AfterDevelopment, actorId, now);
            }
            // Status names can be private and every administrator can read the audit log, so it holds only numbers.
            db.AuditEntries.Add(AuditFactory.Create(clock, actorId, "status.map", Target(level, body.OrganisationId, body.ProjectId), null, new { changes = changes.Count }));
            return await db.SaveChangesAsync(ct);
        }, ct);
        return await StatusesAsync(scope, isAdministrator, body.OrganisationId, body.ProjectId, ct);
    }

    /// <summary>The effect of changes on this level's figures over the default period, before they are saved.</summary>
    public async Task<StatusPreview> PreviewAsync(AccessScope scope, bool isAdministrator, SaveStatuses body, CancellationToken ct)
    {
        await LevelAsync(scope, isAdministrator, body.OrganisationId, body.ProjectId, edit: false, ct);
        var changes = Validate(body.Changes);
        var data = await flow.LoadAsync(scope, new FlowFilter(body.OrganisationId, body.ProjectId, null, null), ct);
        var after = data.Mappings.Where(m => !(m.ProjectId == body.ProjectId && (body.ProjectId != null || m.OrganisationId == body.OrganisationId) && changes.Any(c => c.StatusKey == m.StatusKey))).ToList();
        after.AddRange(changes.Where(c => c.Category is not null).Select(c => new StatusMapping
        {
            OrganisationId = body.ProjectId is null ? body.OrganisationId : null, ProjectId = body.ProjectId, StatusKey = c.StatusKey, Category = c.Category!.Value, Activity = c.Activity, AfterDevelopment = c.AfterDevelopment,
        }));
        FlowSummary Summary(IEnumerable<StatusMapping> mappings)
        {
            var report = FlowMetrics.Report(data.Evaluate(mappings), data.Options);
            return new(report.Completed, report.CycleTime.Median, report.CycleCoverage.Share, report.Unmapped);
        }
        return new(Summary(data.Mappings), Summary(after));
    }

    public async Task<IReadOnlyList<RuleView>> RulesAsync(AccessScope scope, CancellationToken ct)
    {
        var organisations = scope.Organisations.ToArray();
        var projects = db.Projects.VisibleTo(scope).Select(p => p.Id);
        return await db.ClassificationRules.AsNoTracking()
            .Where(r => r.ProjectId == null ? r.OrganisationId == null || organisations.Contains(r.OrganisationId.Value) : projects.Contains(r.ProjectId.Value))
            .OrderBy(r => r.Purpose).ThenBy(r => r.Priority).ThenBy(r => r.Id)
            .Select(r => new RuleView(r.Id, r.ProjectId != null ? MappingLevel.Project : r.OrganisationId != null ? MappingLevel.Organisation : MappingLevel.Portfolio,
                r.OrganisationId, r.ProjectId, r.Purpose, r.MatchOn, r.MatchValue, r.Result, r.Priority)).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<RuleView>> AddRuleAsync(long actorId, AccessScope scope, bool isAdministrator, NewRule body, CancellationToken ct)
    {
        var (level, _, _, _) = await LevelAsync(scope, isAdministrator, body.OrganisationId, body.ProjectId, edit: true, ct);
        var value = body.MatchValue.Trim();
        var result = body.Result?.Trim();
        if (value.Length is 0 or > 200) throw new RuleException("Enter what to match, at most 200 characters.");
        if (body.Purpose == RulePurpose.WorkType && result is not { Length: > 0 and <= 100 }) throw new RuleException("Enter the work type, at most 100 characters.");
        await db.ExclusiveAsync(Lock, async () =>
        {
            db.ClassificationRules.Add(new ClassificationRule
            {
                OrganisationId = body.ProjectId is null ? body.OrganisationId : null, ProjectId = body.ProjectId, Purpose = body.Purpose, MatchOn = body.MatchOn,
                MatchValue = value, Result = body.Purpose == RulePurpose.WorkType ? result : null, Priority = body.Priority,
            });
            db.AuditEntries.Add(AuditFactory.Create(clock, actorId, "rule.add", Target(level, body.OrganisationId, body.ProjectId), null, new { purpose = body.Purpose.ToString(), matchOn = body.MatchOn.ToString() }));
            return await db.SaveChangesAsync(ct);
        }, ct);
        return await RulesAsync(scope, ct);
    }

    public async Task<IReadOnlyList<RuleView>> DeleteRuleAsync(long actorId, AccessScope scope, bool isAdministrator, long id, CancellationToken ct)
    {
        var rule = await db.ClassificationRules.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new RuleException("Rule not found.", RuleError.NotFound);
        var (level, _, _, _) = await LevelAsync(scope, isAdministrator, rule.OrganisationId, rule.ProjectId, edit: true, ct);
        await db.ExclusiveAsync(Lock, async () =>
        {
            await db.ClassificationRules.Where(r => r.Id == id).ExecuteDeleteAsync(ct);
            db.AuditEntries.Add(AuditFactory.Create(clock, actorId, "rule.delete", Target(level, rule.OrganisationId, rule.ProjectId), new { id }, null));
            return await db.SaveChangesAsync(ct);
        }, ct);
        return await RulesAsync(scope, ct);
    }

    private static string Target(MappingLevel level, long? organisationId, long? projectId) =>
        level switch { MappingLevel.Project => $"project {projectId}", MappingLevel.Organisation => $"organisation {organisationId}", _ => "portfolio" };

    private static List<StatusChange> Validate(IReadOnlyList<StatusChange> changes)
    {
        if (changes.Count is 0 or > 500) throw new RuleException("Send between 1 and 500 changes.");
        var result = changes.Select(c => c with { StatusKey = StatusKeys.Of(c.StatusKey), Activity = c.Category == StatusCategory.Wip ? c.Activity : null, AfterDevelopment = c.Category == StatusCategory.Wip ? c.AfterDevelopment : null }).ToList();
        if (result.Any(c => c.StatusKey.Length is 0 or > 200)) throw new RuleException("Every change needs a status name of at most 200 characters.");
        if (result.GroupBy(c => c.StatusKey).Any(g => g.Count() > 1)) throw new RuleException("A status appears more than once.");
        return result;
    }

    /// <summary>Checks that the user may see, or change, the level.</summary>
    private async Task<(MappingLevel Level, string Title, long? ProjectOrganisation, bool CanEdit)> LevelAsync(AccessScope scope, bool isAdministrator, long? organisationId, long? projectId, bool edit, CancellationToken ct)
    {
        if (organisationId is not null && projectId is not null) throw new RuleException("Choose an organisation or a project, not both.");
        if (projectId is not null)
        {
            var project = await db.Projects.AsNoTracking().VisibleTo(scope).Where(p => p.Id == projectId).Select(p => new { p.Title, p.OrganisationId }).SingleOrDefaultAsync(ct)
                ?? throw new RuleException("Project not found.", RuleError.NotFound);
            return (MappingLevel.Project, project.Title, project.OrganisationId, true);
        }
        if (organisationId is not null)
        {
            if (!scope.Organisations.Contains(organisationId.Value)) throw new RuleException("Organisation not found.", RuleError.NotFound);
            // The organisation's level also applies to its private boards, so changing it needs access to those.
            var seesEverything = scope.WithPrivate.Contains(organisationId.Value);
            if (edit && !seesEverything) throw new RuleException("Changing the organisation's mapping and rules needs access to its private data, because they also apply to its private boards. Choose a project instead.", RuleError.Forbidden);
            var login = await db.Organisations.AsNoTracking().Where(o => o.Id == organisationId).Select(o => o.Login).SingleAsync(ct);
            return (MappingLevel.Organisation, login, null, seesEverything);
        }
        if (edit && !isAdministrator) throw new RuleException("Only administrators change the mapping of the whole portfolio, because it also applies to organisations you may not see.", RuleError.Forbidden);
        return (MappingLevel.Portfolio, "All organisations", null, isAdministrator);
    }
}
