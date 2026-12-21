using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

public partial class Discovery
{
    /// <summary>
    /// Records today's figures of every repository and board in the connected organisations. A later run on the same day
    /// replaces them, so there is one set per day. They cannot be fetched from GitHub afterwards, which makes them the
    /// only source for trends where history is missing.
    /// </summary>
    private async Task SnapshotsAsync(Run run, IReadOnlyList<Organisation> organisations, CancellationToken ct)
    {
        var connected = organisations.Select(o => o.Id).ToArray();
        await using var db = databases.Create();
        var day = await TodayAsync(db, run.StartedAt, ct);
        await db.ExclusiveAsync("snapshots", async () =>
        {
            var repositories = await db.Repositories.AsNoTracking().Where(r => connected.Contains(r.OrganisationId) && r.MissingSince == null)
                .Select(r => new { r.Id, r.OpenIssues, r.OpenPullRequests, r.IsArchived }).ToListAsync(ct);
            var repositoryIds = repositories.Select(r => r.Id).ToArray();
            var ci = (await db.Workflows.AsNoTracking().Where(w => repositoryIds.Contains(w.RepositoryId) && w.IsActive && !w.IsGitHubManaged && w.MissingSince == null)
                .Select(w => new { w.RepositoryId, w.State }).ToListAsync(ct)).ToLookup(w => w.RepositoryId, w => w.State);
            await db.RepositorySnapshots.Where(s => s.Day == day && repositoryIds.Contains(s.RepositoryId)).ExecuteDeleteAsync(ct);
            db.RepositorySnapshots.AddRange(repositories.Select(r => new RepositorySnapshot
            {
                RepositoryId = r.Id, Day = day, OpenIssues = r.OpenIssues, OpenPullRequests = r.OpenPullRequests, CiState = r.IsArchived ? null : Ci.OfRepository(ci[r.Id]),
            }));

            var projectIds = await db.Projects.Where(p => connected.Contains(p.OrganisationId) && p.MissingSince == null).Select(p => p.Id).ToArrayAsync(ct);
            var counts = await db.ProjectItems.Where(i => projectIds.Contains(i.ProjectId) && i.MissingSince == null)
                .GroupBy(i => new { i.ProjectId, i.CurrentStatus })
                .Select(g => new { g.Key.ProjectId, g.Key.CurrentStatus, Items = g.Count(), Archived = g.Count(i => i.IsArchived) }).ToListAsync(ct);
            await db.ProjectSnapshots.Where(s => s.Day == day && projectIds.Contains(s.ProjectId)).ExecuteDeleteAsync(ct);
            db.ProjectSnapshots.AddRange(counts.Select(c => new ProjectSnapshot { ProjectId = c.ProjectId, Day = day, Status = c.CurrentStatus ?? "", Items = c.Items, ArchivedItems = c.Archived }));
            return await db.SaveChangesAsync(ct);
        }, ct);
    }

    /// <summary>The calendar day in the reporting time zone.</summary>
    private static async Task<DateOnly> TodayAsync(IPortfolioDb db, DateTimeOffset moment, CancellationToken ct)
    {
        var definition = SettingCatalogue.Find(SettingCatalogue.TimeZone)!;
        var zone = SettingCatalogue.Resolve(definition, await db.Settings.AsNoTracking().Where(s => s.Key == definition.Key).ToListAsync(ct), null);
        // A zone this server does not know must not make the whole run fail at its last step.
        var known = TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var found) ? found : TimeZoneInfo.Utc;
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, known).DateTime);
    }
}
