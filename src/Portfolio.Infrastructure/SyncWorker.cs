using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Portfolio.Application;
using Portfolio.Domain;

namespace Portfolio.Infrastructure;

/// <summary>Carries out requested runs one at a time, outside web requests.</summary>
public sealed class SyncWorker(IPortfolioDbFactory databases, Discovery discovery, IGitHubReader gitHub, TimeProvider clock, ILogger<SyncWorker> logger) : BackgroundService, ISyncSignal
{
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Dead = TimeSpan.FromSeconds(30);
    private readonly SemaphoreSlim wake = new(0);
    public void Wake() => wake.Release();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await MarkInterruptedAsync(ct);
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

    private async Task<long?> ClaimAsync(CancellationToken ct)
    {
        await using var db = databases.Create();
        var now = clock.GetUtcNow();
        var id = await db.SyncRuns.Where(r => r.State == SyncState.Queued).OrderBy(r => r.Id).Select(r => (long?)r.Id).FirstOrDefaultAsync(ct);
        return id is not null && await db.SyncRuns.Where(r => r.Id == id && r.State == SyncState.Queued)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.State, SyncState.Running).SetProperty(r => r.StartedAt, now).SetProperty(r => r.HeartbeatAt, now), ct) == 1 ? id : null;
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
