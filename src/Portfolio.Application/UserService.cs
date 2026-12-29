using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

/// <param name="Projects">Only these projects. Null means the whole organisation.</param>
public sealed record AccessGrant(long OrganisationId, bool IncludePrivate, IReadOnlyList<long>? Projects = null);
/// <summary>A project to choose for a user.</summary>
public sealed record ProjectChoice(long Id, long OrganisationId, int Number, string Title, bool IsPrivate, bool IsClosed, bool IsMissing);
public sealed record UserView(long Id, string Login, Role Role, bool IsActive, DateTimeOffset? LastSignInAt, IReadOnlyList<AccessGrant> Access);

public class UserService(IPortfolioDb db, IGitHubUserLookup gitHub, TimeProvider clock)
{
    private const string AdministratorLock = "administrators";

    /// <summary>
    /// Returns the application user for a verified GitHub identity, or null when access was not granted.
    /// The bootstrap login becomes administrator only while there is no administrator at all.
    /// </summary>
    public Task<AppUser?> SignInAsync(GitHubIdentity identity, string? bootstrapLogin, CancellationToken ct) =>
        db.ExclusiveAsync<AppUser?>(AdministratorLock, async () =>
        {
            var user = await db.Users.SingleOrDefaultAsync(u => u.GitHubUserId == identity.Id, ct);
            if (user is null)
            {
                var isBootstrap = !string.IsNullOrWhiteSpace(bootstrapLogin) && string.Equals(bootstrapLogin, identity.Login, StringComparison.OrdinalIgnoreCase);
                if (!isBootstrap || await db.Users.AnyAsync(u => u.Role == Role.Administrator, ct)) return null;
                user = new AppUser { GitHubUserId = identity.Id, Login = identity.Login, Role = Role.Administrator, CreatedAt = clock.GetUtcNow() };
                db.Users.Add(user);
                Audit(null, "user.bootstrap", identity.Login, null, new { user.Role });
            }
            if (!user.IsActive) return null;
            user.Login = identity.Login; // GitHub logins can change; the numeric ID cannot.
            user.LastSignInAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
            return user;
        }, ct);

    public async Task<IReadOnlyList<UserView>> ListAsync(CancellationToken ct) =>
        [.. (await db.Users.AsNoTracking().Include(u => u.Access).ThenInclude(a => a.Projects).OrderBy(u => u.Login).ToListAsync(ct)).Select(View)];

    public async Task<UserView> AddAsync(long actorId, string login, Role role, CancellationToken ct)
    {
        login = login.Trim().TrimStart('@');
        if (login.Length is 0 or > 39 || !login.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) throw new RuleException("Enter a valid GitHub username.");
        var identity = await gitHub.FindAsync(login, ct) ?? throw new RuleException($"GitHub has no user named {login}.");
        if (await db.Users.AnyAsync(u => u.GitHubUserId == identity.Id, ct)) throw new RuleException($"{identity.Login} already has access.", RuleError.Conflict);
        var user = new AppUser { GitHubUserId = identity.Id, Login = identity.Login, Role = role, CreatedAt = clock.GetUtcNow() };
        db.Users.Add(user);
        Audit(actorId, "user.add", user.Login, null, new { user.Role });
        await db.SaveChangesAsync(ct);
        return View(user);
    }

    public Task<UserView> UpdateAsync(long actorId, long userId, Role role, bool isActive, CancellationToken ct) =>
        db.ExclusiveAsync(AdministratorLock, async () =>
        {
            var user = await db.Users.Include(u => u.Access).ThenInclude(a => a.Projects).SingleOrDefaultAsync(u => u.Id == userId, ct) ?? throw new RuleException("User not found.", RuleError.NotFound);
            var keepsAdministrator = role == Role.Administrator && isActive;
            if (!keepsAdministrator && !await db.Users.AnyAsync(u => u.Id != userId && u.Role == Role.Administrator && u.IsActive, ct))
                throw new RuleException("At least one active administrator is required.", RuleError.Conflict);
            var old = new { user.Role, user.IsActive };
            (user.Role, user.IsActive) = (role, isActive);
            Audit(actorId, "user.update", user.Login, old, new { user.Role, user.IsActive });
            await db.SaveChangesAsync(ct);
            return View(user);
        }, ct);

    /// <summary>
    /// Every project of every organisation, for administrators only. They see the names of projects they have no access to themselves,
    /// because they decide about them.
    /// </summary>
    public async Task<IReadOnlyList<ProjectChoice>> ProjectChoicesAsync(CancellationToken ct) =>
        await db.Projects.AsNoTracking().OrderBy(p => p.Title).ThenBy(p => p.Id)
            .Select(p => new ProjectChoice(p.Id, p.OrganisationId, p.Number, p.Title, p.IsPrivate, p.IsClosed, p.MissingSince != null)).ToListAsync(ct);

    public async Task<UserView> SetAccessAsync(long actorId, long userId, IReadOnlyList<AccessGrant> grants, CancellationToken ct)
    {
        var user = await db.Users.Include(u => u.Access).ThenInclude(a => a.Projects).SingleOrDefaultAsync(u => u.Id == userId, ct) ?? throw new RuleException("User not found.", RuleError.NotFound);
        var ids = grants.Select(g => g.OrganisationId).ToArray();
        if (ids.Distinct().Count() != ids.Length) throw new RuleException("Each organisation can be listed only once.");
        if (await db.Organisations.CountAsync(o => ids.Contains(o.Id), ct) != ids.Length) throw new RuleException("One of the organisations does not exist.");
        foreach (var grant in grants)
            if (grant.Projects is { } chosen)
            {
                if (chosen.Count == 0) throw new RuleException("Choose at least one project, or give no access to the organisation.");
                if (grant.IncludePrivate) throw new RuleException("Choose projects or all private data, not both.");
                if (chosen.Distinct().Count() != chosen.Count) throw new RuleException("Each project can be listed only once.");
                var wanted = chosen.ToArray();
                if (await db.Projects.CountAsync(p => wanted.Contains(p.Id) && p.OrganisationId == grant.OrganisationId, ct) != wanted.Length) throw new RuleException("One of the projects does not exist in this organisation.");
            }
        var old = View(user).Access;
        user.Access.RemoveAll(a => !ids.Contains(a.OrganisationId));
        foreach (var grant in grants)
        {
            var current = user.Access.SingleOrDefault(a => a.OrganisationId == grant.OrganisationId);
            if (current is null) user.Access.Add(current = new OrganisationAccess { UserId = userId, OrganisationId = grant.OrganisationId });
            (current.IncludePrivate, current.SelectedOnly) = (grant.IncludePrivate, grant.Projects is not null);
            var chosen = grant.Projects ?? [];
            current.Projects.RemoveAll(p => !chosen.Contains(p.ProjectId));
            foreach (var id in chosen.Except(current.Projects.Select(p => p.ProjectId)).ToList())
                current.Projects.Add(new ProjectAccess { UserId = userId, OrganisationId = grant.OrganisationId, ProjectId = id });
        }
        // Project names can be private and every administrator can read the audit log, so it holds only their numbers.
        Audit(actorId, "user.access", user.Login, old, View(user).Access);
        await db.SaveChangesAsync(ct);
        return View(user);
    }

    public async Task<AccessScope> ScopeAsync(long userId, CancellationToken ct) =>
        AccessScope.From(await db.OrganisationAccess.AsNoTracking().Include(a => a.Projects).Where(a => a.UserId == userId).ToListAsync(ct));

    private void Audit(long? actor, string action, string subject, object? before, object? after) =>
        db.AuditEntries.Add(AuditFactory.Create(clock, actor, action, subject, before, after));

    private static UserView View(AppUser u) =>
        new(u.Id, u.Login, u.Role, u.IsActive, u.LastSignInAt, [.. u.Access.OrderBy(a => a.OrganisationId).Select(a => new AccessGrant(a.OrganisationId, a.IncludePrivate, a.SelectedOnly ? [.. a.Projects.Select(p => p.ProjectId).Order()] : null))]);
}

internal static class AuditFactory
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public static AuditEntry Create(TimeProvider clock, long? actor, string action, string subject, object? before, object? after) => new()
    {
        UserId = actor, Action = action, Subject = subject, OccurredAt = clock.GetUtcNow(),
        OldValue = before is null ? null : JsonSerializer.Serialize(before, Json),
        NewValue = after is null ? null : JsonSerializer.Serialize(after, Json),
    };
}
