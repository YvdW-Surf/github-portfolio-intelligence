using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

public interface IPortfolioDb : IAsyncDisposable
{
    DbSet<AppUser> Users { get; }
    DbSet<OrganisationAccess> OrganisationAccess { get; }
    DbSet<Organisation> Organisations { get; }
    DbSet<Setting> Settings { get; }
    DbSet<AuditEntry> AuditEntries { get; }
    DbSet<Repository> Repositories { get; }
    DbSet<Project> Projects { get; }
    DbSet<ProjectRepository> ProjectRepositories { get; }
    DbSet<WorkItem> WorkItems { get; }
    DbSet<DismissedLink> DismissedLinks { get; }
    DbSet<ProjectItem> ProjectItems { get; }
    DbSet<ProjectIteration> ProjectIterations { get; }
    DbSet<PlannedItem> PlannedItems { get; }
    DbSet<Workflow> Workflows { get; }
    DbSet<WorkflowRun> WorkflowRuns { get; }
    DbSet<Release> Releases { get; }
    DbSet<SyncRun> SyncRuns { get; }
    DbSet<SyncMessage> SyncMessages { get; }
    DbSet<EventRecord> EventRecords { get; }
    DbSet<StatusPeriod> StatusPeriods { get; }
    DbSet<RepositorySnapshot> RepositorySnapshots { get; }
    DbSet<ProjectSnapshot> ProjectSnapshots { get; }
    DbSet<StatusMapping> StatusMappings { get; }
    DbSet<ClassificationRule> ClassificationRules { get; }
    DbSet<HealthRule> HealthRules { get; }
    DbSet<SavedView> SavedViews { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
    /// <summary>Runs the work in a transaction that only one caller at a time can hold for the same name.</summary>
    Task<T> ExclusiveAsync<T>(string name, Func<Task<T>> work, CancellationToken ct);
    /// <summary>Counts board items and references per project and repository again. Leaves manual decisions alone.</summary>
    Task RecalculateRelationshipsAsync(CancellationToken ct);
}

/// <summary>For work outside a web request, where each step needs its own short-lived context.</summary>
public interface IPortfolioDbFactory
{
    IPortfolioDb Create();
}

public sealed record GitHubIdentity(long Id, string Login);

public interface IGitHubUserLookup
{
    /// <returns>Null when GitHub has no such user.</returns>
    Task<GitHubIdentity?> FindAsync(string login, CancellationToken ct);
}

/// <summary>An error whose message is safe to show to the user.</summary>
public class RuleException(string message, RuleError kind = RuleError.Invalid) : Exception(message)
{
    public RuleError Kind { get; } = kind;
}

public enum RuleError { Invalid, NotFound, Conflict, Unavailable, Forbidden }
