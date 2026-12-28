using Microsoft.EntityFrameworkCore;

namespace Portfolio.Application;

public sealed record AuditView(long Id, string? User, string Action, string Subject, string? OldValue, string? NewValue, DateTimeOffset OccurredAt);
public sealed record AuditAction(string Key, string Label);

/// <param name="Before">Only entries older than this one, for the next page.</param>
/// <param name="User">Who made the change; 0 for the system itself.</param>
/// <param name="Until">Not included.</param>
/// <param name="Search">Every word must be somewhere in the entry, as the page shows it.</param>
public sealed record AuditFilter(long? Before, long? User, IReadOnlyList<string> Actions, DateTimeOffset? From, DateTimeOffset? Until, string? Search);

public class AuditQueries(IPortfolioDb db)
{
    public const int PageSize = 50;

    public static readonly IReadOnlyList<AuditAction> Actions =
    [
        new("user.bootstrap", "First administrator created"), new("user.add", "User added"), new("user.update", "User changed"), new("user.access", "Organisation access changed"),
        new("setting.update", "Setting changed"), new("organisation.connect", "Organisation connected"), new("organisation.update", "Organisation changed"),
        new("relationship.decide", "Relationship decided"), new("repository.role", "Kind of repository changed"), new("health.weight", "Health weight changed"),
        new("status.map", "Status mapping changed"), new("rule.add", "Rule added"), new("rule.delete", "Rule removed"),
        new("sync.start", "Synchronisation started"), new("sync.start-full", "Full check started"),
    ];
    private static readonly Dictionary<string, string> Labels = Actions.ToDictionary(a => a.Key, a => a.Label);

    /// <summary>One page of the entries that match, newest first. The filters cover the whole log, not only the entries already on screen.</summary>
    public async Task<IReadOnlyList<AuditView>> ListAsync(AuditFilter filter, CancellationToken ct)
    {
        // PostgreSQL takes only times in UTC.
        DateTimeOffset? since = filter.From?.ToUniversalTime(), until = filter.Until?.ToUniversalTime();
        var actions = filter.Actions.ToArray();
        var words = (filter.Search ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var entries = from a in db.AuditEntries.AsNoTracking()
                      where (filter.Before == null || a.Id < filter.Before) && (since == null || a.OccurredAt >= since) && (until == null || a.OccurredAt < until)
                          && (actions.Length == 0 || actions.Contains(a.Action)) && (filter.User == null || (filter.User == 0 ? a.UserId == null : a.UserId == filter.User))
                      join u in db.Users on a.UserId equals (long?)u.Id into matches
                      from u in matches.DefaultIfEmpty()
                      orderby a.Id descending
                      select new AuditView(a.Id, u == null ? null : u.Login, a.Action, a.Subject, a.OldValue, a.NewValue, a.OccurredAt);
        if (words.Length == 0) return await entries.Take(PageSize).ToListAsync(ct);
        // Read here rather than in the database, because the page shows labels that the database does not know. Stops at a full page.
        var page = new List<AuditView>();
        await foreach (var entry in entries.AsAsyncEnumerable().WithCancellation(ct))
        {
            var text = string.Join('\n', entry.User ?? "System", entry.Action, Labels.GetValueOrDefault(entry.Action), entry.Subject, entry.OldValue, entry.NewValue);
            if (!words.All(w => text.Contains(w, StringComparison.OrdinalIgnoreCase))) continue;
            page.Add(entry);
            if (page.Count == PageSize) break;
        }
        return page;
    }
}
