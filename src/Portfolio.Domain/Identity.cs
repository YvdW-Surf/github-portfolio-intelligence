namespace Portfolio.Domain;

/// <summary>Ordered: a higher role includes everything the lower roles may do.</summary>
public enum Role { Viewer, Editor, Administrator }

public class AppUser
{
    public long Id { get; set; }
    public required long GitHubUserId { get; set; }
    public required string Login { get; set; }
    public required Role Role { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastSignInAt { get; set; }
    public List<OrganisationAccess> Access { get; } = [];
}

/// <summary>No row means no access to the organisation.</summary>
public class OrganisationAccess
{
    public long UserId { get; set; }
    public long OrganisationId { get; set; }
    public bool IncludePrivate { get; set; }
    /// <summary>Only the projects in the list. Its own field, so that an empty list never opens the whole organisation.</summary>
    public bool SelectedOnly { get; set; }
    public List<ProjectAccess> Projects { get; } = [];
}

/// <summary>A project chosen for a user. Part of the grant for its organisation, and removed with it.</summary>
public class ProjectAccess
{
    public long UserId { get; set; }
    public long OrganisationId { get; set; }
    public long ProjectId { get; set; }
}

public class Organisation
{
    public long Id { get; set; }
    public required string GitHubId { get; set; }
    public required string Login { get; set; }
    /// <summary>For a GitHub App later. Not used with a personal access token.</summary>
    public long? InstallationId { get; set; }
    /// <summary>Set by an administrator. Only connected organisations are synchronised.</summary>
    public bool IsConnected { get; set; }
    /// <summary>False for example for a test organisation: shown everywhere, but not part of portfolio totals.</summary>
    public bool CountsInTotals { get; set; } = true;
    public DateTimeOffset? LastSuccessfulSync { get; set; }
    /// <summary>Start of the last full run that read everything of this organisation without problems.</summary>
    public DateTimeOffset? LastFullSync { get; set; }
}

public class AuditEntry
{
    public long Id { get; set; }
    /// <summary>Empty when the system itself made the change, such as creating the first administrator.</summary>
    public long? UserId { get; set; }
    public required string Action { get; set; }
    public required string Subject { get; set; }
    public string? OldValue { get; set; }
    public string? NewValue { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
}
