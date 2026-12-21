using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

public partial class Discovery
{
    private const int HistoryChunk = 200;

    private sealed record HistoryCandidate(long OrganisationId, string Login, bool IsPrivate, string? WorkItemGitHubId);

    /// <summary>
    /// Brings the status history of changed cards up to date. A card has changed when its update time differs from the one
    /// its history was last processed for, or when its status is not the one its periods end in. A full run processes every
    /// card again, which also finds changes GitHub missed.
    /// History is read per issue or pull request. A card whose history could not be read keeps its checkpoint, so it is tried again.
    /// </summary>
    private async Task HistoryAsync(Run run, IReadOnlyList<Organisation> organisations, CancellationToken ct)
    {
        var connected = organisations.Select(o => o.Id).ToArray();
        var lastSync = organisations.ToDictionary(o => o.Id, o => o.LastSuccessfulSync);
        List<(long Id, HistoryCandidate Candidate)> candidates;
        await using (var db = databases.Create())
            candidates = [.. (await (from i in db.ProjectItems
                                     join p in db.Projects on i.ProjectId equals p.Id
                                     join o in db.Organisations on p.OrganisationId equals o.Id
                                     join w in db.WorkItems on i.WorkItemId equals (long?)w.Id into content
                                     from w in content.DefaultIfEmpty()
                                     where connected.Contains(p.OrganisationId) && i.MissingSince == null && p.MissingSince == null
                                         && (run.IsFull || i.HistoryReadFor == null || i.HistoryReadFor != i.UpdatedAt
                                             // Also when GitHub did not change the card's update time for a move: 5 of 2,283 cards in Phase 1.
                                             || (i.CurrentStatus == null
                                                 ? db.StatusPeriods.Any(x => x.ProjectItemId == i.Id && x.EndedAt == null)
                                                 : !db.StatusPeriods.Any(x => x.ProjectItemId == i.Id && x.EndedAt == null && x.Status == i.CurrentStatus)))
                                     select new { i.Id, p.OrganisationId, o.Login, p.IsPrivate, WorkItem = w == null || w.Kind == WorkItemKind.Draft ? null : w.GitHubId })
                    .ToListAsync(ct)).Select(x => (x.Id, new HistoryCandidate(x.OrganisationId, x.Login, x.IsPrivate, x.WorkItem)))];

        // Drafts and unreadable cards have no history on GitHub. Their changes can only be observed.
        var batches = candidates.Where(c => c.Candidate.WorkItemGitHubId is null).Chunk(HistoryChunk)
            .Select(chunk => new HistoryBatch(null, [new(null, [.. chunk.Select(c => c.Id)])]))
            // Per organisation and visibility, so that a problem is reported to the right people and counts against the right organisation.
            .Concat(candidates.Where(c => c.Candidate.WorkItemGitHubId is not null)
                .GroupBy(c => (c.Candidate.OrganisationId, c.Candidate.IsPrivate))
                .SelectMany(scope => scope.GroupBy(c => c.Candidate.WorkItemGitHubId!).Chunk(IGitHubReader.HistoryBatch)
                    .Select(chunk => new HistoryBatch(scope.First().Candidate, [.. chunk.Select(g => new HistoryCards(g.Key, [.. g.Select(c => c.Id)]))]))))
            .ToList();

        await ParallelAsync(batches, async batch =>
        {
            var (events, cards) = batch.Read is { } read ? await ReadHistoryAsync(run, read, batch.Cards, ct) : ([], batch.Cards);
            return async () =>
            {
                if (cards.Count == 0) return;
                await using var db = databases.Create();
                await StoreEventsAsync(db, events, ct);
                // Periods are replaced in one transaction, so a failure leaves the old ones and the checkpoint in place.
                await db.ExclusiveAsync("history", () => ProcessCardsAsync(db, run, [.. cards.SelectMany(c => c.Cards)], lastSync, ct), ct);
            };
        }, ct);
    }

    private sealed record HistoryCards(string? WorkItemGitHubId, long[] Cards);

    /// <param name="Read">Where the history is read, or empty for cards without history on GitHub.</param>
    private sealed record HistoryBatch(HistoryCandidate? Read, IReadOnlyList<HistoryCards> Cards);

    /// <summary>
    /// Reads the history of several items at once. When GitHub leaves out some of them, each is read again on its own, so that
    /// one unreadable item does not hold back the others.
    /// </summary>
    /// <returns>The events, and the cards whose history is complete. Without the complete history, comparing with the current status would invent changes.</returns>
    private async Task<(IReadOnlyList<StatusEventData> Events, IReadOnlyList<HistoryCards> Cards)> ReadHistoryAsync(Run run, HistoryCandidate read, IReadOnlyList<HistoryCards> cards, CancellationToken ct)
    {
        var subject = $"{read.Login}: status history";
        Task<Listing<StatusEventData>> Read(IReadOnlyList<HistoryCards> some) => gitHub.StatusHistoryAsync(read.Login, [.. some.Select(c => c.WorkItemGitHubId!)], ct);
        var problems = new List<string>();
        async Task<Listing<StatusEventData>?> TryRead(IReadOnlyList<HistoryCards> some)
        {
            try
            {
                var listing = await Read(some);
                problems.AddRange(listing.Problems);
                return listing;
            }
            catch (Exception e) when (e is GitHubException or JsonException or InvalidOperationException or KeyNotFoundException)
            {
                problems.Add(e is GitHubException ? e.Message : "GitHub answered in an unexpected form.");
                return null;
            }
        }
        var events = new List<StatusEventData>();
        var complete = new List<HistoryCards>();
        var together = await TryRead(cards);
        if (together is { IsComplete: true }) (events, complete) = ([.. together.Items], [.. cards]);
        // When the whole request failed, reading each item would most likely fail the same way.
        else if (together is not null && cards.Count > 1)
        {
            problems.Clear();
            foreach (var one in cards)
                if (await TryRead([one]) is { IsComplete: true } listing)
                {
                    events.AddRange(listing.Items);
                    complete.Add(one);
                }
        }
        // Once per kind of problem, not once per item.
        foreach (var problem in problems.Distinct()) await ReportAsync(run, read.OrganisationId, read.IsPrivate, subject, problem, ct);
        return (events, complete);
    }

    /// <summary>Adds events that are not known yet. Events of boards outside the portfolio are ignored.</summary>
    private async Task StoreEventsAsync(IPortfolioDb db, IReadOnlyList<StatusEventData> events, CancellationToken ct)
    {
        var ids = events.Select(e => e.GitHubId).ToArray();
        var known = (await db.EventRecords.Where(e => e.Source == EventSource.GitHub && ids.Contains(e.ExternalId)).Select(e => e.ExternalId).ToListAsync(ct)).ToHashSet();
        var projectIds = events.Select(e => e.ProjectId).Distinct().ToArray();
        var workItemIds = events.Select(e => e.WorkItemId).Distinct().ToArray();
        var projects = await db.Projects.Where(p => projectIds.Contains(p.GitHubId)).ToDictionaryAsync(p => p.GitHubId, p => p.Id, ct);
        var workItems = await db.WorkItems.Where(w => workItemIds.Contains(w.GitHubId)).ToDictionaryAsync(w => w.GitHubId, w => w.Id, ct);
        var projectValues = projects.Values.ToArray();
        var workItemValues = workItems.Values.ToArray();
        var cards = (await db.ProjectItems.Where(i => projectValues.Contains(i.ProjectId) && i.WorkItemId != null && workItemValues.Contains(i.WorkItemId.Value))
            .Select(i => new { i.Id, i.ProjectId, WorkItemId = i.WorkItemId!.Value }).ToListAsync(ct)).ToDictionary(i => (i.ProjectId, i.WorkItemId), i => i.Id);
        var now = clock.GetUtcNow();
        foreach (var e in events.Where(e => !known.Contains(e.GitHubId)))
        {
            if (!projects.TryGetValue(e.ProjectId, out var projectId) || !workItems.TryGetValue(e.WorkItemId, out var workItemId)) continue;
            db.EventRecords.Add(new EventRecord
            {
                Source = EventSource.GitHub, ExternalId = e.GitHubId, ProjectId = projectId, WorkItemId = workItemId,
                ProjectItemId = cards.TryGetValue((projectId, workItemId), out var card) ? card : null,
                PreviousStatus = e.PreviousStatus, Status = e.Status, WasAutomated = e.WasAutomated, OccurredAt = e.OccurredAt, ObservedAt = now,
            });
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Compares each card's current status with its history, records an observed change when they differ, and rebuilds its periods.
    /// </summary>
    private async Task<int> ProcessCardsAsync(IPortfolioDb db, Run run, long[] ids, Dictionary<long, DateTimeOffset?> lastSync, CancellationToken ct)
    {
        var cards = await (from i in db.ProjectItems
                           join p in db.Projects on i.ProjectId equals p.Id
                           where ids.Contains(i.Id)
                           select new { Card = i, p.OrganisationId }).ToListAsync(ct);
        var workItemIds = cards.Where(c => c.Card.WorkItemId != null).Select(c => c.Card.WorkItemId!.Value).Distinct().ToArray();
        var projectIds = cards.Select(c => c.Card.ProjectId).Distinct().ToArray();
        var events = await db.EventRecords.Where(e =>
                (e.Source == EventSource.GitHub && e.WorkItemId != null && workItemIds.Contains(e.WorkItemId.Value) && projectIds.Contains(e.ProjectId))
                || (e.Source == EventSource.Observed && e.ProjectItemId != null && ids.Contains(e.ProjectItemId.Value)))
            .ToListAsync(ct);
        var now = clock.GetUtcNow();
        await db.StatusPeriods.Where(x => ids.Contains(x.ProjectItemId)).ExecuteDeleteAsync(ct);
        foreach (var (card, organisationId) in cards.Select(c => (c.Card, c.OrganisationId)))
        {
            var own = events.Where(e => e.Source == EventSource.GitHub ? e.ProjectId == card.ProjectId && e.WorkItemId == card.WorkItemId : e.ProjectItemId == card.Id).ToList();
            var changes = own.Select(e => new StatusHistory.Change(e.Source, e.Moment, e.PreviousStatus, e.Status)).ToList();
            var processedBefore = card.HistoryReadFor is not null;
            if (!processedBefore && changes.Count == 0) card.InitialStatus = card.CurrentStatus;
            var last = StatusHistory.Last(changes, card.InitialStatus);
            if ((processedBefore || changes.Count > 0) && last != card.CurrentStatus)
            {
                // GitHub did not record this change, or it is a draft. It happened between the previous look and now.
                var observed = new EventRecord
                {
                    Source = EventSource.Observed, ExternalId = $"{card.GitHubId}|{last}|{card.CurrentStatus}|{run.Id}", ProjectId = card.ProjectId,
                    WorkItemId = card.WorkItemId, ProjectItemId = card.Id, PreviousStatus = last, Status = card.CurrentStatus, ObservedAt = now,
                    ObservedAfter = processedBefore ? lastSync.GetValueOrDefault(organisationId) : changes.Max(c => c.Moment),
                };
                if (!await db.EventRecords.AnyAsync(e => e.Source == EventSource.Observed && e.ExternalId == observed.ExternalId, ct))
                {
                    db.EventRecords.Add(observed);
                    changes.Add(new(EventSource.Observed, now, last, card.CurrentStatus));
                }
            }
            foreach (var p in StatusHistory.Periods(changes, card.InitialStatus, card.AddedAt))
                db.StatusPeriods.Add(new StatusPeriod
                {
                    ProjectItemId = card.Id, ProjectId = card.ProjectId, Status = p.Status, StartedAt = p.StartedAt, EndedAt = p.EndedAt, StartIsKnown = p.StartIsKnown, Quality = p.Quality,
                });
            card.HistoryReadFor = card.UpdatedAt;
        }
        return await db.SaveChangesAsync(ct);
    }
}
