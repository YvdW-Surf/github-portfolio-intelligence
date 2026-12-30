using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

public partial class Discovery
{
    /// <summary>
    /// Reads the parent of every known issue and what it waits for, in every run: GitHub does not change the update time of an issue
    /// when a link is added (61 of 312 checked on 2026-12-30), so reading only changed issues would miss links. It takes one request per 100 issues.
    /// For open issues it also reads what may become a link: checklists and mentions, and the due date of the milestone.
    /// </summary>
    private async Task LinksAsync(Run run, IReadOnlyList<Organisation> organisations, CancellationToken ct)
    {
        var connected = organisations.Select(o => o.Id).ToArray();
        List<(string Id, bool IsOpen, long? Organisation)> issues;
        await using (var db = databases.Create())
            issues = [.. (await (from w in db.WorkItems
                                 join r in db.Repositories on w.RepositoryId equals (long?)r.Id into own
                                 from r in own.DefaultIfEmpty()
                                 where w.Kind == WorkItemKind.Issue && w.MissingSince == null && (r == null || (connected.Contains(r.OrganisationId) && r.MissingSince == null))
                                 orderby w.Id
                                 select new { w.GitHubId, IsOpen = w.State == WorkItemState.Open, Organisation = r == null ? (long?)null : r.OrganisationId }).ToListAsync(ct)).Select(x => (x.GitHubId, x.IsOpen, x.Organisation))];
        // An issue from outside the connected organisations is known from a board, so any connected organisation will do.
        var batches = issues.GroupBy(i => (Organisation: i.Organisation ?? organisations[0].Id, i.IsOpen))
            .SelectMany(g => g.Select(i => i.Id).Chunk(IGitHubReader.LinksBatch).Select(ids => (Organisation: organisations.Single(o => o.Id == g.Key.Organisation), g.Key.IsOpen, Ids: ids)));
        var unreadable = new HashSet<long>();
        await ParallelAsync(batches, async batch =>
        {
            var subject = $"{batch.Organisation.Login}: links between issues";
            var read = new List<(IssueLinksData Links, bool IsComplete)>();
            async Task Read(string[] ids)
            {
                var listing = await gitHub.IssueLinksAsync(batch.Organisation.Login, ids, batch.IsOpen, ct);
                if (listing.IsComplete || ids.Length == 1)
                {
                    read.AddRange(listing.Items.Select(i => (i, listing.IsComplete)));
                    if (!listing.IsComplete) lock (unreadable) unreadable.Add(batch.Organisation.Id);
                    return;
                }
                // Halves, until the issue that cannot be read is alone and holds back no other.
                await Read(ids[..(ids.Length / 2)]);
                await Read(ids[(ids.Length / 2)..]);
            }
            try { await Read(batch.Ids); }
            catch (Exception e) when (e is GitHubException or JsonException or InvalidOperationException or KeyNotFoundException)
            {
                await ReportAsync(run, batch.Organisation.Id, false, subject, e is GitHubException ? e.Message : "GitHub answered in an unexpected form.", ct);
            }
            return async () =>
            {
                await using var db = databases.Create();
                var links = read.ToDictionary(r => r.Links.GitHubId);
                var ids = links.Keys.ToArray();
                foreach (var w in await db.WorkItems.Where(w => ids.Contains(w.GitHubId)).ToListAsync(ct))
                {
                    var (found, isComplete) = links[w.GitHubId];
                    // After an incomplete answer, a link that is not there may only be one this token cannot read.
                    if (isComplete || found.ParentId is not null) w.ParentGitHubId = found.ParentId;
                    w.BlockedBy = Newest(w.BlockedBy, found.BlockedBy);
                    w.Checklist = Newest(w.Checklist, found.Checklist);
                    w.MentionedIn = Newest(w.MentionedIn, found.MentionedIn);
                    if (batch.IsOpen && (isComplete || found.DueOn is not null)) w.DueOn = found.DueOn;
                    List<string> Newest(List<string> known, IReadOnlyList<string>? now) => now is null || (!isComplete && now.Count == 0) || known.SequenceEqual(now) ? known : [.. now];
                }
                await db.SaveChangesAsync(ct);
            };
        }, ct);
        foreach (var o in unreadable) await ReportAsync(run, o, false, $"{organisations.Single(x => x.Id == o).Login}: links between issues", "Some links between issues could not be read; the known ones are kept.", ct, troubles: false);
    }
}
