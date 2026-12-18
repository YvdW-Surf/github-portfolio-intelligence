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
    }

    public async Task<T> ExclusiveAsync<T>(string name, Func<Task<T>> work, CancellationToken ct)
    {
        await using var transaction = await Database.BeginTransactionAsync(ct);
        await Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({name}, 0))", ct);
        var result = await work();
        await transaction.CommitAsync(ct);
        return result;
    }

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
