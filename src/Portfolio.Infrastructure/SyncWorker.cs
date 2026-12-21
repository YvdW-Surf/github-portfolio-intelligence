using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Portfolio.Application;
using Portfolio.Domain;

namespace Portfolio.Infrastructure;

/// <param name="Automatic">Starts runs at startup and every day. Switched off in tests that start runs themselves.</param>
public sealed record SyncOptions(bool Automatic);

/// <summary>Starts runs when they are due and carries them out one at a time, outside web requests.</summary>
public sealed class SyncWorker(IPortfolioDbFactory databases, Discovery discovery, IGitHubReader gitHub, IGitHubTokenSource token, SyncOptions options, TimeProvider clock,
    ILogger<SyncWorker> logger) : BackgroundService, ISyncSignal
{
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Dead = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim wake = new(0);
    public void Wake() => wake.Release();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var atStartup = true;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await MarkInterruptedAsync(ct);
                if (options.Automatic && await TryScheduleAsync(atStartup, ct)) atStartup = false;
                if (await ClaimAsync(ct) is { } id) await RunAsync(id, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception e) { logger.LogError(e, "The synchronisation worker could not continue. It tries again shortly"); }
            try { await wake.WaitAsync(TimeSpan.FromSeconds(30), ct); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>A run without a heartbeat belongs to a process that stopped.</summary>
    private async Task MarkInterruptedAsync(CancellationToken ct)
    {
        await using var db = databases.Create();
        var now = clock.GetUtcNow();
        await db.SyncRuns.Where(r => r.State == SyncState.Running && r.HeartbeatAt < now - Dead)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.State, SyncState.Interrupted).SetProperty(r => r.WaitingUntil, (DateTimeOffset?)null).SetProperty(r => r.FinishedAt, now), ct);
    }

    /// <summary>Adds a startup or daily run when one is due. Interrupted runs need nothing special: the checkpoints make the next run continue.</summary>
    /// <summary>A problem here, such as a time zone this server does not know, must not stop runs that someone started by hand.</summary>
    /// <returns>Whether the schedule could be checked.</returns>
    private async Task<bool> TryScheduleAsync(bool atStartup, CancellationToken ct)
    {
        try
        {
            await ScheduleAsync(atStartup, ct);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(e, "Automatic synchronisation could not be planned. Check the daily time and time zone under Settings");
            return false;
        }
    }

    private async Task ScheduleAsync(bool atStartup, CancellationToken ct)
    {
        await using var db = databases.Create();
        if (!token.IsConfigured || !await db.Organisations.AnyAsync(o => o.IsConnected, ct)) return;
        var settings = await db.Settings.AsNoTracking().Where(s => s.OrganisationId == null).ToListAsync(ct);
        string Setting(string key) => SettingCatalogue.Resolve(SettingCatalogue.Find(key)!, settings, null);
        var now = clock.GetUtcNow();
        var daily = SyncPlan.LastDailyTime(now, TimeOnly.ParseExact(Setting(SettingCatalogue.DailySyncTime), "HH:mm", CultureInfo.InvariantCulture),
            TimeZoneInfo.FindSystemTimeZoneById(Setting(SettingCatalogue.TimeZone)));
        await db.ExclusiveAsync("sync-start", async () =>
        {
            if (await db.SyncRuns.AnyAsync(r => r.State == SyncState.Queued || r.State == SyncState.Running, ct)) return 0;
            var last = await db.SyncRuns.MaxAsync(r => (DateTimeOffset?)r.CreatedAt, ct);
            if (SyncPlan.Due(atStartup, now, last, daily) is not { } kind) return 0;
            logger.LogInformation("Starting a {Kind} synchronisation", kind);
            db.SyncRuns.Add(new SyncRun { State = SyncState.Queued, Kind = kind, CreatedAt = now, HeartbeatAt = now });
            return await db.SaveChangesAsync(ct);
        }, ct);
    }

    /// <summary>Whether the run reads everything is decided here, unless it was requested, so a run queued long ago still gets the right kind.</summary>
    private async Task<long?> ClaimAsync(CancellationToken ct)
    {
        await using var db = databases.Create();
        var now = clock.GetUtcNow();
        var id = await db.SyncRuns.Where(r => r.State == SyncState.Queued).OrderBy(r => r.Id).Select(r => (long?)r.Id).FirstOrDefaultAsync(ct);
        if (id is null) return null;
        var full = SyncPlan.NeedsFullRun(await db.Organisations.Where(o => o.IsConnected).Select(o => o.LastFullSync).ToListAsync(ct), now);
        return await db.SyncRuns.Where(r => r.Id == id && r.State == SyncState.Queued).ExecuteUpdateAsync(s => s
            .SetProperty(r => r.State, SyncState.Running).SetProperty(r => r.StartedAt, now).SetProperty(r => r.HeartbeatAt, now).SetProperty(r => r.IsFull, r => r.IsFull || full), ct) == 1 ? id : null;
    }

    private async Task RunAsync(long id, CancellationToken ct)
    {
        var progress = new SyncProgress();
        var requestsBefore = gitHub.Requests;
        using var finished = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var heartbeat = BeatAsync(id, progress, requestsBefore, finished.Token);
        SyncState state;
        try { state = await discovery.RunAsync(id, progress, ct) ? SyncState.Succeeded : SyncState.CompletedWithErrors; }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { state = SyncState.Interrupted; }
        catch (Exception e)
        {
            logger.LogError(e, "Synchronisation run {Run} failed", id);
            state = SyncState.Failed;
        }
        await finished.CancelAsync();
        await heartbeat;
        // Also recorded while the application is stopping.
        await SaveAsync(id, progress, requestsBefore, state, CancellationToken.None);
        logger.LogInformation("Synchronisation run {Run} ended: {State}", id, state);
    }

    private async Task BeatAsync(long id, SyncProgress progress, int requestsBefore, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                await Task.Delay(Heartbeat, clock, ct);
                await SaveAsync(id, progress, requestsBefore, null, ct);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) { logger.LogWarning(e, "Could not save the progress of run {Run}", id); }
        }
    }

    private async Task SaveAsync(long id, SyncProgress p, int requestsBefore, SyncState? final, CancellationToken ct)
    {
        await using var db = databases.Create();
        var run = await db.SyncRuns.SingleAsync(r => r.Id == id, ct);
        run.HeartbeatAt = clock.GetUtcNow();
        run.WaitingUntil = final is null ? gitHub.WaitingUntil : null;
        run.Requests = gitHub.Requests - requestsBefore;
        (run.Organisations, run.Repositories, run.Projects, run.WorkItems, run.ProjectItems) = (p.Organisations, p.Repositories, p.Projects, p.WorkItems, p.ProjectItems);
        if (final is { } state) (run.State, run.FinishedAt) = (state, run.HeartbeatAt);
        await db.SaveChangesAsync(ct);
    }
}
