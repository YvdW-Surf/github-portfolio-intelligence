namespace Portfolio.Domain;

public enum SyncState { Queued, Running, Succeeded, CompletedWithErrors, Failed, Interrupted }

public class SyncRun
{
    public long Id { get; set; }
    public SyncState State { get; set; }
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
