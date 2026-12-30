namespace Portfolio.Domain;

/// <summary>Code unless GitHub shows otherwise; an Editor can set it. Decides which health indicators apply. Infrastructure is only set by hand.</summary>
public enum RepositoryRole { Code, Planning, Fork, Infrastructure }

public class Repository
{
    public long Id { get; set; }
    public required string GitHubId { get; set; }
    public long OrganisationId { get; set; }
    public string Name { get; set; } = "";
    public string FullName { get; set; } = "";
    public string? Description { get; set; }
    public string Url { get; set; } = "";
    public bool IsPrivate { get; set; }
    public string? PrimaryLanguage { get; set; }
    public List<string> Topics { get; set; } = [];
    public string? DefaultBranch { get; set; }
    public bool IsFork { get; set; }
    public bool IsEmpty { get; set; }
    public bool IsArchived { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    /// <summary>On the default branch only. Empty for repositories without commits.</summary>
    public DateTimeOffset? LastCommitAt { get; set; }
    /// <summary>Within the last 30 commits; empty when those were all made by bots.</summary>
    public DateTimeOffset? LastHumanCommitAt { get; set; }
    public int OpenIssues { get; set; }
    public int OpenPullRequests { get; set; }
    public int TagCount { get; set; }
    public string? LatestTag { get; set; }
    public RepositoryRole Role { get; set; }
    /// <summary>Set when an Editor chose the role. The synchronisation then leaves it alone.</summary>
    public long? RoleSetBy { get; set; }
    public DateTimeOffset? RoleSetAt { get; set; }
    public DateTimeOffset? MissingSince { get; set; }
    /// <summary>Checkpoint: start of the last run that read its issues without problems. Later runs read only what changed since.</summary>
    public DateTimeOffset? IssuesReadAt { get; set; }
    /// <summary>Start of the last run that read its workflows. Empty until then, so missing workflows are unknown rather than absent.</summary>
    public DateTimeOffset? WorkflowsReadAt { get; set; }
    /// <summary>Checkpoint for pull requests, as for issues.</summary>
    public DateTimeOffset? PullRequestsReadAt { get; set; }

    public static RepositoryRole SuggestRole(bool isFork, bool isEmpty, string? language, int totalIssues) =>
        isFork ? RepositoryRole.Fork : totalIssues > 0 && (isEmpty || language is null) ? RepositoryRole.Planning : RepositoryRole.Code;
}

public class Project
{
    public long Id { get; set; }
    public required string GitHubId { get; set; }
    public long OrganisationId { get; set; }
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public string Url { get; set; } = "";
    public bool IsPrivate { get; set; }
    public bool IsClosed { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? MissingSince { get; set; }
    /// <summary>Checkpoint: the project's update time when its cards were last read without problems. Moving a card changes it.</summary>
    public DateTimeOffset? ItemsReadFor { get; set; }
    public List<ProjectStatus> Statuses { get; } = [];
    public List<ProjectIteration> Iterations { get; } = [];
}

/// <summary>A sprint, from the iteration field of a board.</summary>
public class ProjectIteration
{
    public long Id { get; set; }
    public long ProjectId { get; set; }
    /// <summary>Unique within the board only.</summary>
    public required string GitHubId { get; set; }
    public string Title { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public int Days { get; set; }
    public DateTimeOffset? MissingSince { get; set; }
    /// <summary>The first synchronisation after the first day. What was in the sprint then is its scope at the start.</summary>
    public DateTimeOffset? ScopeFixedAt { get; set; }
}

/// <summary>
/// One stay of a card in an iteration. GitHub keeps only the present value, so a card that moves on to the next sprint would seem never to
/// have been planned in this one. A row therefore stays, with the moment the change was noticed.
/// A card that comes back gets a new row, so at most one row per card and iteration has no end.
/// </summary>
public class PlannedItem
{
    public long Id { get; set; }
    public long IterationId { get; set; }
    public long ProjectItemId { get; set; }
    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset? RemovedAt { get; set; }
}

/// <summary>Names stay after removal from the board, because history refers to them.</summary>
public class ProjectStatus
{
    public long Id { get; set; }
    public long ProjectId { get; set; }
    public required string Name { get; set; }
    public int Position { get; set; }
    public bool IsCurrent { get; set; }
    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset LastSeen { get; set; }
}

public enum RelationshipDecision { None, Confirmed, Rejected, Added }
public enum RelationshipState { Confirmed, Inferred, Rejected }

public class ProjectRepository
{
    public long Id { get; set; }
    public long ProjectId { get; set; }
    public long RepositoryId { get; set; }
    /// <summary>The repository is linked on the GitHub project.</summary>
    public bool IsLinked { get; set; }
    /// <summary>Issues and pull requests of the repository on the board.</summary>
    public int ItemCount { get; set; }
    /// <summary>References from the repository to issues on the board. Never confirms a relationship by itself.</summary>
    public int InferredReferences { get; set; }
    /// <summary>Only changed by people. Synchronisation never writes it.</summary>
    public RelationshipDecision Decision { get; set; }

    /// <returns>Null when nothing supports the relationship any more.</returns>
    public static RelationshipState? StateOf(bool isLinked, int itemCount, int inferredReferences, RelationshipDecision decision) => decision switch
    {
        RelationshipDecision.Rejected => RelationshipState.Rejected,
        RelationshipDecision.Confirmed or RelationshipDecision.Added => RelationshipState.Confirmed,
        _ when isLinked || itemCount > 0 => RelationshipState.Confirmed,
        _ when inferredReferences > 0 => RelationshipState.Inferred,
        _ => null,
    };
}

/// <summary>Two tickets of which a person decided that they need no link. Which one names the other does not matter.</summary>
public class DismissedLink
{
    public long Id { get; set; }
    /// <summary>The lower of the two work item IDs.</summary>
    public long FirstId { get; set; }
    public long SecondId { get; set; }

    public static (long First, long Second) Pair(long one, long other) => (Math.Min(one, other), Math.Max(one, other));
}

public enum WorkItemKind { Issue, PullRequest, Draft }
public enum WorkItemState { Open, Closed, Merged }

public class WorkItem
{
    public long Id { get; set; }
    public required string GitHubId { get; set; }
    public WorkItemKind Kind { get; set; }
    /// <summary>Empty for drafts and for repositories outside the connected organisations.</summary>
    public long? RepositoryId { get; set; }
    public string? RepositoryName { get; set; }
    public bool IsPrivate { get; set; }
    public int? Number { get; set; }
    public string Title { get; set; } = "";
    public string? Url { get; set; }
    public WorkItemState State { get; set; }
    public string? CloseReason { get; set; }
    public string? IssueType { get; set; }
    public List<string> Labels { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    /// <summary>The issue was imported, so its creation date is the import date.</summary>
    public bool CreatedAtUnreliable { get; set; }
    /// <summary>GitHub IDs of other repositories that refer to this issue, one entry per reference.</summary>
    public List<string> ReferencedFrom { get; set; } = [];
    /// <summary>GitHub ID of the parent issue. It can be one that this application does not know.</summary>
    public string? ParentGitHubId { get; set; }
    /// <summary>GitHub IDs of the issues that this one waits for, open or closed.</summary>
    public List<string> BlockedBy { get; set; } = [];
    /// <summary>Issues named in the checklists of its text, such as "acme/api#12" in lower case. Read while the issue is open.</summary>
    public List<string> Checklist { get; set; } = [];
    /// <summary>GitHub IDs of the issues that mention this one. Read while the issue is open.</summary>
    public List<string> MentionedIn { get; set; } = [];
    /// <summary>The due date of its milestone. Read while the issue is open.</summary>
    public DateOnly? DueOn { get; set; }
    public DateTimeOffset? MissingSince { get; set; }
}

public class ProjectItem
{
    public long Id { get; set; }
    public required string GitHubId { get; set; }
    public long ProjectId { get; set; }
    /// <summary>Empty when the token may not read the content.</summary>
    public long? WorkItemId { get; set; }
    public string? CurrentStatus { get; set; }
    public bool IsArchived { get; set; }
    /// <summary>When the card was added to the board.</summary>
    public DateTimeOffset? AddedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? MissingSince { get; set; }
    /// <summary>Checkpoint: the card's update time when its history was last processed. Empty until the first time.</summary>
    public DateTimeOffset? HistoryReadFor { get; set; }
    /// <summary>Status when first processed, for cards without any recorded change.</summary>
    public string? InitialStatus { get; set; }
}

public class Workflow
{
    public long Id { get; set; }
    public required long GitHubId { get; set; }
    public long RepositoryId { get; set; }
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Url { get; set; } = "";
    public bool IsActive { get; set; }
    /// <summary>Such as "Dependabot Updates". Shown, but not counted as the repository's own CI.</summary>
    public bool IsGitHubManaged { get; set; }
    public CiState State { get; set; }
    public DateTimeOffset? MissingSince { get; set; }
}

public class WorkflowRun
{
    public long Id { get; set; }
    public required long GitHubId { get; set; }
    public long WorkflowId { get; set; }
    public string Status { get; set; } = "";
    public string? Conclusion { get; set; }
    public string? Branch { get; set; }
    public string Event { get; set; } = "";
    public string Url { get; set; } = "";
    public DateTimeOffset StartedAt { get; set; }
    public int? DurationSeconds { get; set; }
}

public class Release
{
    public long Id { get; set; }
    public required string GitHubId { get; set; }
    public long RepositoryId { get; set; }
    public string? Name { get; set; }
    public string Tag { get; set; } = "";
    public string Url { get; set; } = "";
    public bool IsPrerelease { get; set; }
    public bool IsDraft { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public DateTimeOffset? MissingSince { get; set; }
}
