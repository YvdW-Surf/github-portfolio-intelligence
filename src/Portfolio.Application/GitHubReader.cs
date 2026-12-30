using Portfolio.Domain;

namespace Portfolio.Application;

/// <summary>The only part that differs between a personal access token and a GitHub App.</summary>
public interface IGitHubTokenSource
{
    bool IsConfigured { get; }
    /// <param name="organisation">Lets a GitHub App pick the right installation. Null for calls about the token itself.</param>
    ValueTask<string> GetAsync(string? organisation, CancellationToken ct);
}

public sealed record GitHubOrganisation(string GitHubId, string Login);
public sealed record GitHubAccess(string Login, IReadOnlyList<string> MissingScopes, DateTimeOffset? ExpiresAt, IReadOnlyList<GitHubOrganisation> Organisations);

/// <summary>Everything from one listing. Only a listing without problems proves that something is gone.</summary>
public sealed record Listing<T>(IReadOnlyList<T> Items, IReadOnlyList<string> Problems)
{
    public bool IsComplete => Problems.Count == 0;
}

public sealed record RepositoryRef(string GitHubId, string FullName, bool IsPrivate);

public sealed record RepositoryData(
    string GitHubId, string Name, string FullName, string? Description, string Url, bool IsPrivate, string? PrimaryLanguage, IReadOnlyList<string> Topics,
    string? DefaultBranch, bool IsFork, bool IsEmpty, bool IsArchived, DateTimeOffset CreatedAt, DateTimeOffset? LastCommitAt, DateTimeOffset? LastHumanCommitAt,
    int OpenIssues, int TotalIssues, int OpenPullRequests, int TotalPullRequests, int Releases, int Tags, string? LatestTag);

/// <param name="ReferencedFrom">Null when the query did not ask for references.</param>
public sealed record WorkItemData(
    string GitHubId, WorkItemKind Kind, RepositoryRef? Repository, int? Number, string Title, string? Url, WorkItemState State, string? CloseReason, string? IssueType,
    IReadOnlyList<string> Labels, DateTimeOffset CreatedAt, DateTimeOffset? ClosedAt, DateTimeOffset UpdatedAt, IReadOnlyList<string>? ReferencedFrom);

public sealed record ProjectData(
    string GitHubId, int Number, string Title, string? Description, string Url, bool IsPrivate, bool IsClosed, DateTimeOffset UpdatedAt,
    IReadOnlyList<string> Statuses, IReadOnlyList<string> LinkedRepositories, int LinkedTotal, IterationFieldData? Iterations = null);
/// <param name="Name">People choose the name of the field, such as Sprint.</param>
public sealed record IterationFieldData(string Name, IReadOnlyList<IterationData> Iterations);
public sealed record IterationData(string GitHubId, string Title, DateOnly StartDate, int Days);

/// <param name="Content">Null when the content may not be read.</param>
public sealed record ProjectItemData(string GitHubId, string? Status, bool IsArchived, DateTimeOffset AddedAt, DateTimeOffset UpdatedAt, WorkItemData? Content, string? IterationId = null);
/// <summary>A status change of an issue or pull request on a project, as GitHub recorded it.</summary>
public sealed record StatusEventData(string GitHubId, string WorkItemId, string ProjectId, string? PreviousStatus, string? Status, bool WasAutomated, DateTimeOffset OccurredAt);
/// <summary>The parent of an issue and the issues it waits for.</summary>
/// <param name="Checklist">Issues named in its checklists, see <see cref="Domain.Checklists"/>. Null when not asked for.</param>
/// <param name="MentionedIn">Issues that mention it. Null when not asked for.</param>
/// <param name="DueOn">Of its milestone. Only asked for together with the mentions.</param>
public sealed record IssueLinksData(string GitHubId, string? ParentId, IReadOnlyList<string> BlockedBy, IReadOnlyList<string>? Checklist, IReadOnlyList<string>? MentionedIn, DateOnly? DueOn);
public sealed record WorkflowData(long GitHubId, string Name, string Path, string Url, bool IsActive);
public sealed record WorkflowRunData(long GitHubId, string Status, string? Conclusion, string? Branch, string Event, string Url, DateTimeOffset StartedAt, int? DurationSeconds);
public sealed record ReleaseData(string GitHubId, string? Name, string Tag, string Url, bool IsPrerelease, bool IsDraft, DateTimeOffset? PublishedAt);

/// <summary>Reads GitHub without changing anything. Throws <see cref="GitHubException"/> when a listing cannot be read at all.</summary>
public interface IGitHubReader
{
    /// <summary>Number of requests sent since the application started.</summary>
    int Requests { get; }
    /// <summary>Set while requests wait for the hourly limit.</summary>
    DateTimeOffset? WaitingUntil { get; }
    Task<GitHubAccess> AccessAsync(CancellationToken ct);
    Task<Listing<RepositoryData>> RepositoriesAsync(string organisation, CancellationToken ct);
    /// <param name="since">Only issues updated at or after this time. Null for all.</param>
    Task<Listing<WorkItemData>> IssuesAsync(string repository, DateTimeOffset? since, CancellationToken ct);
    /// <param name="since">Only pull requests updated at or after this time. Null for all.</param>
    Task<Listing<WorkItemData>> PullRequestsAsync(string repository, DateTimeOffset? since, CancellationToken ct);
    Task<Listing<ReleaseData>> ReleasesAsync(string repository, CancellationToken ct);
    Task<Listing<WorkflowData>> WorkflowsAsync(string repository, CancellationToken ct);
    /// <summary>The latest runs on one branch, newest first.</summary>
    Task<IReadOnlyList<WorkflowRunData>> RunsAsync(string repository, long workflow, string branch, CancellationToken ct);
    Task<Listing<ProjectData>> ProjectsAsync(string organisation, CancellationToken ct);
    /// <param name="iterationField">The name of the iteration field, when the board has one.</param>
    Task<Listing<ProjectItemData>> ProjectItemsAsync(string organisation, string projectId, string? iterationField, CancellationToken ct);
    /// <summary>All project status changes of these issues and pull requests, on any project. At most <see cref="HistoryBatch"/> at a time.</summary>
    Task<Listing<StatusEventData>> StatusHistoryAsync(string organisation, IReadOnlyList<string> workItemIds, CancellationToken ct);
    public const int HistoryBatch = 40;
    /// <summary>Issues that cannot be read are left out. At most <see cref="LinksBatch"/> at a time.</summary>
    /// <param name="withMentions">Also read the checklists, mentions and due dates.</param>
    Task<Listing<IssueLinksData>> IssueLinksAsync(string organisation, IReadOnlyList<string> issueIds, bool withMentions, CancellationToken ct);
    public const int LinksBatch = 100;
}

/// <summary>The message is safe to show and store: it never contains tokens or complete response bodies.</summary>
public class GitHubException(string message) : Exception(message);
