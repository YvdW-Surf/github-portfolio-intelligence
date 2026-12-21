namespace Portfolio.Domain;

public enum EventSource { GitHub, Observed }

/// <summary>How a time is known. Ordered from most to least reliable.</summary>
public enum DataQuality { GitHubHistory, Observed, Estimated }

/// <summary>
/// A status change of a board item. Only ever added. GitHub events are linked by project and work item, because GitHub
/// reports them on the issue; observed changes are linked to the board item itself, which also covers drafts.
/// </summary>
public class EventRecord
{
    public long Id { get; set; }
    public EventSource Source { get; set; }
    /// <summary>GitHub's ID, or for an observed change: board item, old status, new status and sync run.</summary>
    public required string ExternalId { get; set; }
    public long ProjectId { get; set; }
    public long? WorkItemId { get; set; }
    public long? ProjectItemId { get; set; }
    public string? PreviousStatus { get; set; }
    public string? Status { get; set; }
    public bool WasAutomated { get; set; }
    /// <summary>GitHub's time. Empty for observed changes.</summary>
    public DateTimeOffset? OccurredAt { get; set; }
    /// <summary>When this application saw it. For an observed change: the start of the sync run that noticed it.</summary>
    public DateTimeOffset ObservedAt { get; set; }
    /// <summary>For an observed change: the previous sync that saw the old status, so the change lies in between.</summary>
    public DateTimeOffset? ObservedAfter { get; set; }

    /// <summary>The moment the change is placed at on a timeline.</summary>
    public DateTimeOffset Moment => OccurredAt ?? ObservedAt;
}

/// <summary>Derived from events. Can be rebuilt at any time; stores names only, so mappings apply without a rebuild.</summary>
public class StatusPeriod
{
    public long Id { get; set; }
    public long ProjectItemId { get; set; }
    public long ProjectId { get; set; }
    public string? Status { get; set; }
    /// <summary>Empty when it is not known when the item entered this status.</summary>
    public DateTimeOffset? StartedAt { get; set; }
    /// <summary>Empty while the item is still in this status.</summary>
    public DateTimeOffset? EndedAt { get; set; }
    /// <summary>False when the period was already going on when the history begins.</summary>
    public bool StartIsKnown { get; set; }
    public DataQuality Quality { get; set; }
}

public static class StatusHistory
{
    public sealed record Change(EventSource Source, DateTimeOffset Moment, string? PreviousStatus, string? Status);
    public sealed record Period(string? Status, DateTimeOffset? StartedAt, DateTimeOffset? EndedAt, bool StartIsKnown, DataQuality Quality);

    /// <summary>The status the item had before the first change, or now when nothing changed.</summary>
    public static string? Initial(IReadOnlyList<Change> changes, string? initialWithoutChanges) =>
        Ordered(changes).FirstOrDefault() is { } first ? first.PreviousStatus : initialWithoutChanges;

    /// <summary>The last status the history knows about.</summary>
    public static string? Last(IReadOnlyList<Change> changes, string? initialWithoutChanges) =>
        Useful(changes, initialWithoutChanges).LastOrDefault() is { } last ? last.Status : Initial(changes, initialWithoutChanges);

    /// <summary>
    /// Turns changes into periods. The time before the first change counts from when the item was added to the board,
    /// but that start is not treated as known. A change that only repeats the status in force is left out: this happens
    /// when GitHub later reports a change that was already observed between two syncs.
    /// </summary>
    public static IReadOnlyList<Period> Periods(IReadOnlyList<Change> changes, string? initialWithoutChanges, DateTimeOffset? addedAt)
    {
        var useful = Useful(changes, initialWithoutChanges);
        var periods = new List<Period>();
        var initial = Initial(changes, initialWithoutChanges);
        var firstMoment = useful.FirstOrDefault()?.Moment;
        if (initial is not null) periods.Add(new(initial, addedAt is { } a && (firstMoment is null || a <= firstMoment) ? a : null, firstMoment, false, DataQuality.Estimated));
        for (var i = 0; i < useful.Count; i++)
        {
            var c = useful[i];
            if (c.Status is null) continue;
            var github = c.Source == EventSource.GitHub;
            periods.Add(new(c.Status, c.Moment, i + 1 < useful.Count ? useful[i + 1].Moment : null, github, github ? DataQuality.GitHubHistory : DataQuality.Observed));
        }
        return periods;
    }

    private static IEnumerable<Change> Ordered(IReadOnlyList<Change> changes) =>
        changes.OrderBy(c => c.Moment).ThenBy(c => c.Source);

    private static List<Change> Useful(IReadOnlyList<Change> changes, string? initialWithoutChanges)
    {
        var current = Initial(changes, initialWithoutChanges);
        var useful = new List<Change>();
        foreach (var c in Ordered(changes))
        {
            if (c.Status == current) continue;
            useful.Add(c);
            current = c.Status;
        }
        return useful;
    }
}

/// <summary>One per repository per day in the reporting time zone. A later sync on the same day replaces it.</summary>
public class RepositorySnapshot
{
    public long RepositoryId { get; set; }
    public DateOnly Day { get; set; }
    public int OpenIssues { get; set; }
    public int OpenPullRequests { get; set; }
    /// <summary>Empty for archived repositories, whose runs are not read.</summary>
    public CiState? CiState { get; set; }
}

/// <summary>Cards per status, one set per project per day. An empty status means cards without a status.</summary>
public class ProjectSnapshot
{
    public long ProjectId { get; set; }
    public DateOnly Day { get; set; }
    public string Status { get; set; } = "";
    public int Items { get; set; }
    public int ArchivedItems { get; set; }
}
