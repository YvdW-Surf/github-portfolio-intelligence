namespace Portfolio.Domain;

public enum HealthIndicator { RecentCommit, CiPassing, RecentSuccessfulRun, RelatedToProject, ReleaseAvailable }

/// <summary>Partly gives half the weight. Unknown, Off and NotApplicable leave the indicator out of the calculation.</summary>
public enum IndicatorResult { Met, Partly, NotMet, Unknown, Off, NotApplicable }

/// <summary>
/// Overrides the starting weight of one indicator for one repository role: for the whole portfolio when
/// <see cref="OrganisationId"/> is empty, otherwise for one organisation.
/// </summary>
public class HealthRule
{
    public long Id { get; set; }
    public long? OrganisationId { get; set; }
    public RepositoryRole Role { get; set; }
    public HealthIndicator Indicator { get; set; }
    public int Weight { get; set; }
    public bool IsEnabled { get; set; }
    public long ChangedBy { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
}

public sealed record IndicatorWeight(int Weight, bool IsEnabled);

/// <summary>What is known about a repository. Empty values are unknown.</summary>
/// <param name="LastCommitAt">Any commit on the default branch, also by bots.</param>
/// <param name="LastHumanCommitAt">Within the last 30 commits; empty when those were all made by bots.</param>
/// <param name="Ci">Empty when the workflows have never been read.</param>
public sealed record HealthFacts(
    RepositoryRole Role, bool IsArchived, bool IsEmpty, DateTimeOffset? LastCommitAt, DateTimeOffset? LastHumanCommitAt,
    CiState? Ci, bool HasOwnWorkflows, DateTimeOffset? LastSuccessfulRunAt,
    int RelatedProjects, bool HasRelease);

public sealed record HealthThresholds(int WarningMonths, int CriticalMonths);

/// <param name="Points">Points earned: the weight, half of it, or none. Empty when the indicator does not count.</param>
/// <param name="Explanation">Why the indicator has this result, in words for the reader.</param>
public sealed record HealthLine(HealthIndicator Indicator, int Weight, IndicatorResult Result, double? Points, string Explanation);

/// <param name="Score">0 to 100, or empty when there is nothing to score.</param>
/// <param name="IsIncomplete">At least one indicator that applies has no data, so it was left out.</param>
/// <param name="NoScore">Why there is no score, such as a planning repository.</param>
public sealed record HealthScore(int? Score, bool IsIncomplete, string? NoScore, double Earned, int Possible, IReadOnlyList<HealthLine> Lines);

public static class Health
{
    public static readonly IReadOnlyList<HealthIndicator> Indicators = Enum.GetValues<HealthIndicator>();
    public static readonly IReadOnlyList<RepositoryRole> ScoredRoles = [RepositoryRole.Code, RepositoryRole.Fork, RepositoryRole.Infrastructure];

    /// <summary>Starting weights from METRICS.md. Null means the indicator does not apply to the role; planning repositories get no score.</summary>
    public static IndicatorWeight? Default(RepositoryRole role, HealthIndicator indicator) => (role, indicator) switch
    {
        (RepositoryRole.Planning, _) => null,
        (RepositoryRole.Fork, HealthIndicator.RecentCommit) => new(40, true),
        (RepositoryRole.Fork, _) => null,
        (_, HealthIndicator.RecentCommit) => new(40, true),
        (_, HealthIndicator.CiPassing) => new(30, true),
        (_, HealthIndicator.RecentSuccessfulRun) => new(20, true),
        (_, HealthIndicator.RelatedToProject) => new(10, true),
        (_, HealthIndicator.ReleaseAvailable) => new(10, false),
        _ => null,
    };

    /// <summary>The organisation's rule, then the portfolio's, then the starting weight.</summary>
    public static IndicatorWeight? Resolve(IEnumerable<HealthRule> rules, long? organisationId, RepositoryRole role, HealthIndicator indicator)
    {
        if (Default(role, indicator) is not { } start) return null;
        var matching = rules.Where(r => r.Role == role && r.Indicator == indicator).ToList();
        var rule = (organisationId is null ? null : matching.FirstOrDefault(r => r.OrganisationId == organisationId)) ?? matching.FirstOrDefault(r => r.OrganisationId is null);
        return rule is null ? start : new(rule.Weight, rule.IsEnabled);
    }

    /// <summary>100 × (weights of indicators met) ÷ (weights of indicators that apply). Unknown is not a failure: it is left out.</summary>
    public static HealthScore Score(HealthFacts facts, Func<HealthIndicator, IndicatorWeight?> weights, HealthThresholds thresholds, DateTimeOffset now)
    {
        if (facts.IsArchived) return new(null, false, "Archived repositories get no score.", 0, 0, []);
        if (facts.Role == RepositoryRole.Planning) return new(null, false, "Planning repositories get no score. Their activity shows in their tickets.", 0, 0, []);

        var lines = new List<HealthLine>();
        foreach (var indicator in Indicators)
        {
            if (weights(indicator) is not { } w) { lines.Add(new(indicator, 0, IndicatorResult.NotApplicable, null, "Does not apply to this kind of repository.")); continue; }
            if (!w.IsEnabled || w.Weight <= 0) { lines.Add(new(indicator, w.Weight, IndicatorResult.Off, null, "Switched off.")); continue; }
            var (result, explanation) = Judge(indicator, facts, thresholds, now);
            double? points = result switch { IndicatorResult.Met => w.Weight, IndicatorResult.Partly => w.Weight / 2.0, IndicatorResult.NotMet => 0, _ => null };
            lines.Add(new(indicator, w.Weight, result, points, explanation));
        }

        var counted = lines.Where(l => l.Points is not null).ToList();
        var possible = counted.Sum(l => l.Weight);
        var earned = counted.Sum(l => l.Points!.Value);
        var incomplete = lines.Any(l => l.Result == IndicatorResult.Unknown);
        if (possible == 0) return new(null, incomplete, incomplete ? "No data yet for the indicators that apply." : "No indicators are switched on.", 0, 0, lines);
        return new((int)Math.Round(100 * earned / possible, MidpointRounding.AwayFromZero), incomplete, null, earned, possible, lines);
    }

    private static (IndicatorResult, string) Judge(HealthIndicator indicator, HealthFacts f, HealthThresholds t, DateTimeOffset now) => indicator switch
    {
        // Commits by bots, such as Renovate, keep an abandoned repository busy; only people count.
        HealthIndicator.RecentCommit => f.IsEmpty ? (IndicatorResult.NotMet, "The repository has no commits.")
            : f.LastHumanCommitAt is { } commit ? Age(commit, t, now, "Last commit by a person on the default branch")
            : f.LastCommitAt is not null ? (IndicatorResult.NotMet, "The last 30 commits on the default branch were all made by bots, such as Renovate.")
            : (IndicatorResult.Unknown, "The last commit could not be read."),
        HealthIndicator.CiPassing => f.Ci switch
        {
            null => (IndicatorResult.Unknown, "Workflows have not been read."),
            CiState.NoWorkflow => (IndicatorResult.NotMet, "The repository has no workflows of its own."),
            CiState.NoRuns => (IndicatorResult.NotMet, "Its workflows never ran on the default branch."),
            CiState.Passing => (IndicatorResult.Met, "The latest runs of its own workflows passed."),
            CiState.Failing => (IndicatorResult.NotMet, "The latest run of at least one of its own workflows failed."),
            CiState.InProgress => (IndicatorResult.Unknown, "A run is in progress, so the result is not known yet."),
            CiState.Cancelled => (IndicatorResult.Unknown, "The latest run was cancelled, so it says nothing about the code."),
            _ => (IndicatorResult.Unknown, "The latest result could not be read."),
        },
        HealthIndicator.RecentSuccessfulRun => f.Ci is null ? (IndicatorResult.Unknown, "Workflows have not been read.")
            : !f.HasOwnWorkflows ? (IndicatorResult.NotMet, "The repository has no workflows of its own.")
            : f.LastSuccessfulRunAt is { } run ? Age(run, t, now, "Last successful run on the default branch")
            : f.Ci == CiState.Unknown ? (IndicatorResult.Unknown, "The runs could not be read.")
            : (IndicatorResult.NotMet, "No successful run on the default branch has been seen."),
        HealthIndicator.RelatedToProject => f.RelatedProjects > 0
            ? (IndicatorResult.Met, f.RelatedProjects == 1 ? "Belongs to 1 project." : $"Belongs to {f.RelatedProjects} projects.")
            : (IndicatorResult.NotMet, "No confirmed relationship with a project you can see."),
        HealthIndicator.ReleaseAvailable => f.HasRelease ? (IndicatorResult.Met, "Has a published release.") : (IndicatorResult.NotMet, "Has no published release."),
        _ => (IndicatorResult.Unknown, ""),
    };

    /// <summary>Full points before the warning age, half until the critical age, none after that.</summary>
    private static (IndicatorResult, string) Age(DateTimeOffset at, HealthThresholds t, DateTimeOffset now, string what)
    {
        var text = $"{what}: {at:yyyy-MM-dd}.";
        if (at > now.AddMonths(-t.WarningMonths)) return (IndicatorResult.Met, $"{text} Within {t.WarningMonths} months.");
        if (at > now.AddMonths(-t.CriticalMonths)) return (IndicatorResult.Partly, $"{text} Older than {t.WarningMonths} months, so half the points.");
        return (IndicatorResult.NotMet, $"{text} Older than {t.CriticalMonths} months.");
    }
}
