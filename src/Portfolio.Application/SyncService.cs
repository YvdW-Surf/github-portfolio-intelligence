using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

/// <summary>Tells the worker to look for work now instead of at its next check.</summary>
public interface ISyncSignal { void Wake(); }

public sealed record SyncMessageView(string? Organisation, string Subject, string Message);
/// <param name="HiddenMessages">Messages about data this user may not see.</param>
public sealed record SyncRunView(long Id, SyncState State, SyncKind Kind, bool IsFull, DateTimeOffset CreatedAt, DateTimeOffset? FinishedAt, DateTimeOffset? WaitingUntil, int Organisations, int Requests,
    IReadOnlyList<SyncMessageView> Messages, int HiddenMessages);
/// <param name="DataFrom">The oldest complete synchronisation among the organisations this user sees that were read completely at least once.</param>
/// <param name="NeverComplete">How many of the organisations this user sees were never read completely.</param>
public sealed record SyncView(bool IsConfigured, SyncRunView? Latest, DateTimeOffset? DataFrom, int NeverComplete);

public class SyncService(IPortfolioDb db, IGitHubTokenSource token, ISyncSignal signal, TimeProvider clock)
{
    /// <summary>Counters of a run cover everything, so only those that reveal nothing about private data are returned.</summary>
    public async Task<SyncView> LatestAsync(AccessScope scope, CancellationToken ct)
    {
        var visible = scope.Organisations.ToArray();
        var syncs = await db.Organisations.AsNoTracking().Where(o => o.IsConnected && visible.Contains(o.Id)).Select(o => o.LastSuccessfulSync).ToListAsync(ct);
        var dataFrom = syncs.Where(s => s is not null).Min();
        var neverComplete = syncs.Count(s => s is null);
        if (await db.SyncRuns.AsNoTracking().OrderByDescending(r => r.Id).FirstOrDefaultAsync(ct) is not { } run) return new(token.IsConfigured, null, dataFrom, neverComplete);
        var messages = await db.SyncMessages.AsNoTracking().Where(m => m.SyncRunId == run.Id).OrderBy(m => m.Id).ToListAsync(ct);
        // With chosen projects a message is always hidden, because it can name another project or repository.
        var shown = messages.Where(m => m.OrganisationId is not { } o || (scope.Whole.Contains(o) && (!m.IsPrivate || scope.WithPrivate.Contains(o)))).ToList();
        var names = await db.Organisations.AsNoTracking().ToDictionaryAsync(o => o.Id, o => o.Login, ct);
        return new(token.IsConfigured, new(run.Id, run.State, run.Kind, run.IsFull, run.CreatedAt, run.FinishedAt, run.WaitingUntil, run.Organisations, run.Requests,
            [.. shown.Select(m => new SyncMessageView(m.OrganisationId is { } o ? names[o] : null, m.Subject, m.Message))], messages.Count - shown.Count), dataFrom, neverComplete);
    }

    /// <param name="full">Read everything, as the weekly check does, instead of only what changed.</param>
    public async Task StartAsync(long actorId, bool full, CancellationToken ct)
    {
        if (!token.IsConfigured) throw new RuleException("No GitHub token is configured. See docs/GITHUB_TOKEN_SETUP.md.", RuleError.Unavailable);
        if (!await db.Organisations.AnyAsync(o => o.IsConnected, ct)) throw new RuleException("Connect an organisation first.");
        await db.ExclusiveAsync("sync-start", async () =>
        {
            if (await db.SyncRuns.AnyAsync(r => r.State == SyncState.Queued || r.State == SyncState.Running, ct)) throw new RuleException("A synchronisation is already running.", RuleError.Conflict);
            var now = clock.GetUtcNow();
            db.SyncRuns.Add(new SyncRun { State = SyncState.Queued, Kind = SyncKind.Manual, IsFull = full, CreatedAt = now, HeartbeatAt = now });
            db.AuditEntries.Add(AuditFactory.Create(clock, actorId, full ? "sync.start-full" : "sync.start", "all connected organisations", null, null));
            return await db.SaveChangesAsync(ct);
        }, ct);
        signal.Wake();
    }
}
