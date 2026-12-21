using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

/// <param name="Problem">Why GitHub could not be read. Null when it could.</param>
/// <param name="Available">Organisations the token can read that are not connected yet.</param>
public sealed record GitHubConnectionView(bool IsConfigured, string? Problem, string? Login, IReadOnlyList<string> MissingScopes, DateTimeOffset? ExpiresAt, IReadOnlyList<GitHubOrganisation> Available);

/// <summary>Administrators choose which organisations are read. Being able to read one is not enough.</summary>
public class OrganisationService(IPortfolioDb db, IGitHubReader gitHub, IGitHubTokenSource token, TimeProvider clock)
{
    public async Task<GitHubConnectionView> ConnectionAsync(CancellationToken ct)
    {
        if (!token.IsConfigured) return new(false, null, null, [], null, []);
        try
        {
            var access = await gitHub.AccessAsync(ct);
            var connected = await db.Organisations.Where(o => o.IsConnected).Select(o => o.GitHubId).ToListAsync(ct);
            return new(true, null, access.Login, access.MissingScopes, access.ExpiresAt, [.. access.Organisations.Where(o => !connected.Contains(o.GitHubId))]);
        }
        catch (GitHubException e) { return new(true, e.Message, null, [], null, []); }
    }

    public async Task ConnectAsync(long actorId, string gitHubId, CancellationToken ct)
    {
        GitHubAccess access;
        try { access = await gitHub.AccessAsync(ct); }
        catch (GitHubException e) { throw new RuleException(e.Message, RuleError.Unavailable); }
        var found = access.Organisations.SingleOrDefault(o => o.GitHubId == gitHubId) ?? throw new RuleException("The GitHub token has no access to this organisation.", RuleError.NotFound);
        await db.ExclusiveAsync("organisations", async () =>
        {
            var organisation = await db.Organisations.SingleOrDefaultAsync(o => o.GitHubId == gitHubId, ct);
            if (organisation is null) db.Organisations.Add(organisation = new Organisation { GitHubId = gitHubId, Login = found.Login });
            (organisation.Login, organisation.IsConnected) = (found.Login, true);
            db.AuditEntries.Add(AuditFactory.Create(clock, actorId, "organisation.connect", found.Login, null, null));
            return await db.SaveChangesAsync(ct);
        }, ct);
    }

    /// <summary>Disconnecting stops synchronisation and keeps everything that was collected.</summary>
    public async Task UpdateAsync(long actorId, long id, bool isConnected, bool countsInTotals, CancellationToken ct)
    {
        var organisation = await db.Organisations.SingleOrDefaultAsync(o => o.Id == id, ct) ?? throw new RuleException("Organisation not found.", RuleError.NotFound);
        var old = new { organisation.IsConnected, organisation.CountsInTotals };
        (organisation.IsConnected, organisation.CountsInTotals) = (isConnected, countsInTotals);
        db.AuditEntries.Add(AuditFactory.Create(clock, actorId, "organisation.update", organisation.Login, old, new { organisation.IsConnected, organisation.CountsInTotals }));
        await db.SaveChangesAsync(ct);
    }
}
