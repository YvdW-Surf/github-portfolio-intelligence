using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Portfolio.Domain;

namespace Portfolio.Infrastructure;

/// <summary>Tables for everything that comes from GitHub, and for synchronisation.</summary>
internal static class PortfolioModel
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<Repository>(e =>
        {
            Named(e, "repository", x => x.GitHubId);
            e.HasIndex(x => x.OrganisationId);
            e.Property(x => x.Role).HasConversion<string>();
            e.HasOne<Organisation>().WithMany().HasForeignKey(x => x.OrganisationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.RoleSetBy);
        });
        b.Entity<Project>(e =>
        {
            Named(e, "project", x => x.GitHubId);
            e.HasIndex(x => new { x.OrganisationId, x.Number });
            e.HasMany(x => x.Statuses).WithOne().HasForeignKey(x => x.ProjectId);
            e.HasOne<Organisation>().WithMany().HasForeignKey(x => x.OrganisationId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ProjectStatus>(e => { e.ToTable("project_status"); e.HasIndex(x => new { x.ProjectId, x.Name }).IsUnique(); });
        b.Entity<ProjectIteration>(e => { e.ToTable("project_iteration"); e.Property(x => x.GitHubId).HasColumnName("github_id"); e.HasIndex(x => new { x.ProjectId, x.GitHubId }).IsUnique(); });
        b.Entity<PlannedItem>(e =>
        {
            e.ToTable("planned_item");
            e.HasIndex(x => new { x.IterationId, x.ProjectItemId }).IsUnique().HasFilter("removed_at IS NULL");
            e.HasIndex(x => x.ProjectItemId);
            e.HasOne<ProjectIteration>().WithMany().HasForeignKey(x => x.IterationId);
            e.HasOne<ProjectItem>().WithMany().HasForeignKey(x => x.ProjectItemId);
        });
        b.Entity<ProjectRepository>(e =>
        {
            e.ToTable("project_repository");
            e.HasIndex(x => new { x.ProjectId, x.RepositoryId }).IsUnique();
            e.Property(x => x.Decision).HasConversion<string>();
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId);
            e.HasOne<Repository>().WithMany().HasForeignKey(x => x.RepositoryId);
        });
        b.Entity<DismissedLink>(e =>
        {
            e.ToTable("dismissed_link");
            e.HasIndex(x => new { x.FirstId, x.SecondId }).IsUnique();
            e.HasOne<WorkItem>().WithMany().HasForeignKey(x => x.FirstId);
            e.HasOne<WorkItem>().WithMany().HasForeignKey(x => x.SecondId);
        });
        b.Entity<WorkItem>(e =>
        {
            Named(e, "work_item", x => x.GitHubId);
            e.Property(x => x.ParentGitHubId).HasColumnName("parent_github_id");
            e.Property(x => x.Kind).HasConversion<string>();
            e.Property(x => x.State).HasConversion<string>();
            e.HasIndex(x => new { x.RepositoryId, x.State });
            e.HasIndex(x => x.ClosedAt);
            e.HasIndex(x => x.Labels).HasMethod("gin");
            e.HasOne<Repository>().WithMany().HasForeignKey(x => x.RepositoryId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ProjectItem>(e =>
        {
            Named(e, "project_item", x => x.GitHubId);
            e.HasIndex(x => new { x.ProjectId, x.CurrentStatus });
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId);
            e.HasOne<WorkItem>().WithMany().HasForeignKey(x => x.WorkItemId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Workflow>(e =>
        {
            Named(e, "workflow", x => x.GitHubId);
            e.Property(x => x.State).HasConversion<string>();
            e.HasOne<Repository>().WithMany().HasForeignKey(x => x.RepositoryId);
        });
        b.Entity<WorkflowRun>(e =>
        {
            Named(e, "workflow_run", x => x.GitHubId);
            e.HasIndex(x => new { x.WorkflowId, x.StartedAt });
            e.HasOne<Workflow>().WithMany().HasForeignKey(x => x.WorkflowId);
        });
        b.Entity<Release>(e =>
        {
            Named(e, "release", x => x.GitHubId);
            e.HasOne<Repository>().WithMany().HasForeignKey(x => x.RepositoryId);
        });
        b.Entity<EventRecord>(e =>
        {
            e.ToTable("event_record");
            e.Property(x => x.Source).HasConversion<string>();
            e.Ignore(x => x.Moment);
            e.HasIndex(x => new { x.Source, x.ExternalId }).IsUnique();
            e.HasIndex(x => new { x.WorkItemId, x.OccurredAt });
            e.HasIndex(x => x.ProjectItemId);
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId);
            e.HasOne<WorkItem>().WithMany().HasForeignKey(x => x.WorkItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<ProjectItem>().WithMany().HasForeignKey(x => x.ProjectItemId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<StatusPeriod>(e =>
        {
            e.ToTable("status_period");
            e.Property(x => x.Quality).HasConversion<string>();
            e.HasIndex(x => new { x.ProjectItemId, x.StartedAt });
            e.HasIndex(x => new { x.StartedAt, x.EndedAt });
            e.HasIndex(x => new { x.ProjectId, x.Status });
            e.HasOne<ProjectItem>().WithMany().HasForeignKey(x => x.ProjectItemId);
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId);
        });
        b.Entity<RepositorySnapshot>(e =>
        {
            e.ToTable("repository_snapshot");
            e.HasKey(x => new { x.RepositoryId, x.Day });
            e.Property(x => x.CiState).HasConversion<string>();
            e.HasOne<Repository>().WithMany().HasForeignKey(x => x.RepositoryId);
        });
        b.Entity<ProjectSnapshot>(e =>
        {
            e.ToTable("project_snapshot");
            e.HasKey(x => new { x.ProjectId, x.Day, x.Status });
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId);
        });
        b.Entity<StatusMapping>(e =>
        {
            e.ToTable("status_mapping");
            e.Property(x => x.Category).HasConversion<string>();
            e.Property(x => x.Activity).HasConversion<string>();
            // One mapping per status on each level: the portfolio (both empty), an organisation or a project.
            e.HasIndex(x => new { x.OrganisationId, x.ProjectId, x.StatusKey }).IsUnique().AreNullsDistinct(false);
            e.HasOne<Organisation>().WithMany().HasForeignKey(x => x.OrganisationId);
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ConfirmedBy);
            e.ToTable(t => t.HasCheckConstraint("ck_status_mapping_level", "organisation_id IS NULL OR project_id IS NULL"));
        });
        b.Entity<ClassificationRule>(e =>
        {
            e.ToTable("classification_rule");
            e.Property(x => x.Purpose).HasConversion<string>();
            e.Property(x => x.MatchOn).HasConversion<string>();
            e.HasOne<Organisation>().WithMany().HasForeignKey(x => x.OrganisationId);
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId);
            e.ToTable(t => t.HasCheckConstraint("ck_classification_rule_level", "organisation_id IS NULL OR project_id IS NULL"));
        });
        b.Entity<SavedView>(e =>
        {
            e.ToTable("saved_view");
            e.Property(x => x.Kind).HasConversion<string>();
            e.Property(x => x.Content).HasColumnType("jsonb");
            e.HasIndex(x => new { x.UserId, x.Kind, x.Name }).IsUnique();
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<HealthRule>(e =>
        {
            e.ToTable("health_rule");
            e.Property(x => x.Role).HasConversion<string>();
            e.Property(x => x.Indicator).HasConversion<string>();
            // One weight per role and indicator on each level: the portfolio (empty) or an organisation.
            e.HasIndex(x => new { x.OrganisationId, x.Role, x.Indicator }).IsUnique().AreNullsDistinct(false);
            e.HasOne<Organisation>().WithMany().HasForeignKey(x => x.OrganisationId);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ChangedBy);
            e.ToTable(t => t.HasCheckConstraint("ck_health_rule_weight", "weight BETWEEN 0 AND 100"));
        });
        b.Entity<SyncRun>(e =>
        {
            e.ToTable("sync_run");
            e.Property(x => x.State).HasConversion<string>();
            e.Property(x => x.Kind).HasConversion<string>();
            // Filled only while a run is active, so the unique index allows one active run at a time.
            e.Property<int?>("ActiveSlot").HasComputedColumnSql("CASE WHEN state IN ('Queued', 'Running') THEN 1 END", stored: true);
            e.HasIndex("ActiveSlot").IsUnique();
        });
        b.Entity<SyncMessage>(e =>
        {
            e.ToTable("sync_message");
            e.HasOne<SyncRun>().WithMany().HasForeignKey(x => x.SyncRunId);
            e.HasOne<Organisation>().WithMany().HasForeignKey(x => x.OrganisationId);
        });
    }

    private static void Named<T>(EntityTypeBuilder<T> e, string table, System.Linq.Expressions.Expression<Func<T, object?>> gitHubId) where T : class
    {
        e.ToTable(table);
        e.Property(gitHubId).HasColumnName("github_id");
        e.HasIndex(gitHubId).IsUnique();
    }
}
