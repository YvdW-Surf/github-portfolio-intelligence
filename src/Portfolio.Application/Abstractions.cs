using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

public interface IPortfolioDb
{
    DbSet<AppUser> Users { get; }
    DbSet<OrganisationAccess> OrganisationAccess { get; }
    DbSet<Organisation> Organisations { get; }
    DbSet<Setting> Settings { get; }
    DbSet<AuditEntry> AuditEntries { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
    /// <summary>Runs the work in a transaction that only one caller at a time can hold for the same name.</summary>
    Task<T> ExclusiveAsync<T>(string name, Func<Task<T>> work, CancellationToken ct);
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

public enum RuleError { Invalid, NotFound, Conflict, Unavailable }
