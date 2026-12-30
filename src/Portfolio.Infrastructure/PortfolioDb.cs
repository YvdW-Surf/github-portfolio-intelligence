using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Portfolio.Application;
using Portfolio.Domain;

namespace Portfolio.Infrastructure;

public class PortfolioDb(DbContextOptions<PortfolioDb> options) : DbContext(options), IPortfolioDb
{
    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<OrganisationAccess> OrganisationAccess => Set<OrganisationAccess>();
    public DbSet<Organisation> Organisations => Set<Organisation>();
    public DbSet<Setting> Settings => Set<Setting>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<Repository> Repositories => Set<Repository>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectRepository> ProjectRepositories => Set<ProjectRepository>();
    public DbSet<WorkItem> WorkItems => Set<WorkItem>();
    public DbSet<DismissedLink> DismissedLinks => Set<DismissedLink>();
    public DbSet<ProjectItem> ProjectItems => Set<ProjectItem>();
    public DbSet<ProjectIteration> ProjectIterations => Set<ProjectIteration>();
    public DbSet<PlannedItem> PlannedItems => Set<PlannedItem>();
    public DbSet<Workflow> Workflows => Set<Workflow>();
    public DbSet<WorkflowRun> WorkflowRuns => Set<WorkflowRun>();
    public DbSet<Release> Releases => Set<Release>();
    public DbSet<SyncRun> SyncRuns => Set<SyncRun>();
    public DbSet<SyncMessage> SyncMessages => Set<SyncMessage>();
    public DbSet<EventRecord> EventRecords => Set<EventRecord>();
    public DbSet<StatusPeriod> StatusPeriods => Set<StatusPeriod>();
    public DbSet<RepositorySnapshot> RepositorySnapshots => Set<RepositorySnapshot>();
    public DbSet<ProjectSnapshot> ProjectSnapshots => Set<ProjectSnapshot>();
    public DbSet<StatusMapping> StatusMappings => Set<StatusMapping>();
    public DbSet<ClassificationRule> ClassificationRules => Set<ClassificationRule>();
    public DbSet<HealthRule> HealthRules => Set<HealthRule>();
    public DbSet<SavedView> SavedViews => Set<SavedView>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<AppUser>(e =>
        {
            e.ToTable("app_user");
            e.Property(x => x.GitHubUserId).HasColumnName("github_user_id");
            e.HasIndex(x => x.GitHubUserId).IsUnique();
            e.Property(x => x.Login).HasMaxLength(100);
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(20);
            e.HasMany(x => x.Access).WithOne().HasForeignKey(x => x.UserId);
        });
        b.Entity<OrganisationAccess>(e =>
        {
            e.ToTable("organisation_access");
            e.HasKey(x => new { x.UserId, x.OrganisationId });
            e.HasOne<Organisation>().WithMany().HasForeignKey(x => x.OrganisationId);
            e.HasMany(x => x.Projects).WithOne().HasForeignKey(x => new { x.UserId, x.OrganisationId });
        });
        b.Entity<ProjectAccess>(e =>
        {
            e.ToTable("project_access");
            e.HasKey(x => new { x.UserId, x.OrganisationId, x.ProjectId });
            e.HasIndex(x => x.ProjectId);
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId);
        });
        b.Entity<Organisation>(e =>
        {
            e.ToTable("organisation");
            e.Property(x => x.GitHubId).HasColumnName("github_id").HasMaxLength(100);
            e.HasIndex(x => x.GitHubId).IsUnique();
            e.Property(x => x.Login).HasMaxLength(100);
        });
        b.Entity<Setting>(e =>
        {
            e.ToTable("setting");
            e.Property(x => x.Key).HasMaxLength(100);
            e.Property(x => x.Value).HasMaxLength(500);
            e.HasIndex(x => new { x.Key, x.OrganisationId }).IsUnique().AreNullsDistinct(false);
            e.HasOne<Organisation>().WithMany().HasForeignKey(x => x.OrganisationId);
        });
        b.Entity<AuditEntry>(e =>
        {
            e.ToTable("audit_log");
            e.Property(x => x.Action).HasMaxLength(100);
            e.Property(x => x.Subject).HasMaxLength(300);
            e.Property(x => x.OldValue).HasColumnType("jsonb");
            e.Property(x => x.NewValue).HasColumnType("jsonb");
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });
        PortfolioModel.Configure(b);
    }

    public async Task<T> ExclusiveAsync<T>(string name, Func<Task<T>> work, CancellationToken ct)
    {
        await using var transaction = await Database.BeginTransactionAsync(ct);
        await Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({name}, 0))", ct);
        var result = await work();
        await transaction.CommitAsync(ct);
        return result;
    }

    public Task RecalculateRelationshipsAsync(CancellationToken ct) => Database.ExecuteSqlRawAsync("""
        WITH items AS (
            SELECT i.project_id, w.repository_id, count(*)::int AS items
            FROM project_item i JOIN work_item w ON w.id = i.work_item_id
            WHERE i.missing_since IS NULL AND w.repository_id IS NOT NULL GROUP BY 1, 2),
        refs AS (
            SELECT i.project_id, r.id AS repository_id, count(*)::int AS refs
            FROM project_item i JOIN work_item w ON w.id = i.work_item_id CROSS JOIN LATERAL unnest(w.referenced_from) AS source JOIN repository r ON r.github_id = source
            WHERE i.missing_since IS NULL GROUP BY 1, 2),
        found AS (SELECT project_id, repository_id, coalesce(items, 0) AS items, coalesce(refs, 0) AS refs FROM items FULL JOIN refs USING (project_id, repository_id)),
        cleared AS (
            UPDATE project_repository p SET item_count = 0, inferred_references = 0
            WHERE NOT EXISTS (SELECT 1 FROM found f WHERE f.project_id = p.project_id AND f.repository_id = p.repository_id))
        INSERT INTO project_repository (project_id, repository_id, is_linked, item_count, inferred_references, decision)
        SELECT project_id, repository_id, false, items, refs, 'None' FROM found
        ON CONFLICT (project_id, repository_id) DO UPDATE SET item_count = excluded.item_count, inferred_references = excluded.inferred_references
        """, ct);

    public static void Configure(DbContextOptionsBuilder options, string connection) =>
        options.UseNpgsql(connection).UseSnakeCaseNamingConvention();
}

/// <summary>Used only by "dotnet ef" when creating migrations; it never connects.</summary>
public class DesignTimeFactory : IDesignTimeDbContextFactory<PortfolioDb>
{
    public PortfolioDb CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PortfolioDb>();
        PortfolioDb.Configure(options, "Host=design-time-only");
        return new(options.Options);
    }
}
