namespace Portfolio.Domain;

public enum SyncState { Queued, Running, Succeeded, CompletedWithErrors, Failed, Interrupted }

/// <summary>What started a run.</summary>
public enum SyncKind { Manual, Startup, Daily }

public class SyncRun
{
    public long Id { get; set; }
    public SyncState State { get; set; }
    public SyncKind Kind { get; set; }
    /// <summary>Reads everything instead of only what changed, and may mark items as missing. Decided when the run starts.</summary>
    public bool IsFull { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    /// <summary>Refreshed while the run is alive, so a crashed run can be recognised.</summary>
    public DateTimeOffset HeartbeatAt { get; set; }
    /// <summary>Set while the run waits for the hourly request limit of GitHub.</summary>
    public DateTimeOffset? WaitingUntil { get; set; }
    public int Organisations { get; set; }
    public int Repositories { get; set; }
    public int Projects { get; set; }
    public int WorkItems { get; set; }
    public int ProjectItems { get; set; }
    public int Requests { get; set; }
}

public class SyncMessage
{
    public long Id { get; set; }
    public long SyncRunId { get; set; }
    /// <summary>Empty for problems that concern the whole run.</summary>
    public long? OrganisationId { get; set; }
    /// <summary>The message names something private.</summary>
    public bool IsPrivate { get; set; }
    public required string Subject { get; set; }
    public required string Message { get; set; }
}

/// <summary>When automatic runs are due, and when a run must read everything.</summary>
public static class SyncPlan
{
    /// <summary>A restart within this time does not start another run.</summary>
    public static readonly TimeSpan StartupPause = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan FullCheckInterval = TimeSpan.FromDays(7);

    /// <summary>The latest moment at or before <paramref name="now"/> at which the daily run was due.</summary>
    public static DateTimeOffset LastDailyTime(DateTimeOffset now, TimeOnly time, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone);
        for (var day = DateOnly.FromDateTime(local.DateTime); ; day = day.AddDays(-1))
        {
            var wanted = day.ToDateTime(time);
            // A time that does not exist on a daylight saving day moves to the first moment after the gap.
            while (zone.IsInvalidTime(wanted)) wanted = wanted.AddMinutes(1);
            var moment = new DateTimeOffset(wanted, zone.GetUtcOffset(wanted));
            if (moment <= now) return moment;
        }
    }

    /// <param name="atStartup">The application has just started.</param>
    /// <param name="lastRunCreated">When the latest run of any kind was requested. Empty if there never was one.</param>
    public static SyncKind? Due(bool atStartup, DateTimeOffset now, DateTimeOffset? lastRunCreated, DateTimeOffset lastDailyTime)
    {
        if (atStartup && (lastRunCreated is null || now - lastRunCreated >= StartupPause)) return SyncKind.Startup;
        // A missed daily run also happens late, for example when the server was off at that time.
        if (lastRunCreated is null || lastRunCreated < lastDailyTime) return SyncKind.Daily;
        return null;
    }

    /// <summary>Full when any connected organisation has not been read completely for a week, or never.</summary>
    public static bool NeedsFullRun(IEnumerable<DateTimeOffset?> lastFullSyncs, DateTimeOffset now) =>
        lastFullSyncs.Any(f => f is null || now - f >= FullCheckInterval);
}
