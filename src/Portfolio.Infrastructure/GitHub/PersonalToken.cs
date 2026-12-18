using Portfolio.Application;

namespace Portfolio.Infrastructure.GitHub;

/// <summary>One personal access token for all organisations. Comes from configuration and is never stored or logged.</summary>
public sealed class PersonalToken(string? token) : IGitHubTokenSource
{
    private readonly string? token = string.IsNullOrWhiteSpace(token) ? null : token.Trim();
    public bool IsConfigured => token is not null;
    public ValueTask<string> GetAsync(string? organisation, CancellationToken ct) =>
        token is null ? throw new GitHubException("No GitHub token is configured. See docs/GITHUB_TOKEN_SETUP.md.") : new(token);
}
