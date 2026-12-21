namespace Portfolio.Domain;

/// <summary>Ordered by importance for a repository: the highest state of its workflows wins.</summary>
public enum CiState { NoWorkflow, NoRuns, Passing, Cancelled, Unknown, InProgress, Failing }

public static class Ci
{
    private static readonly HashSet<string> Failures = ["failure", "timed_out", "startup_failure", "action_required"];

    /// <summary>State of one workflow from its default-branch runs, newest first. Skipped runs say nothing and are passed over.</summary>
    public static CiState OfWorkflow(IReadOnlyList<(string Status, string? Conclusion)> runs)
    {
        if (runs.Count == 0) return CiState.NoRuns;
        if (runs[0].Status != "completed") return CiState.InProgress;
        var conclusion = runs.FirstOrDefault(r => r.Status == "completed" && r.Conclusion is not ("skipped" or "neutral")).Conclusion;
        return conclusion switch { "success" => CiState.Passing, "cancelled" => CiState.Cancelled, not null when Failures.Contains(conclusion) => CiState.Failing, _ => CiState.Unknown };
    }

    public static CiState OfRepository(IEnumerable<CiState> ownActiveWorkflows) => ownActiveWorkflows.DefaultIfEmpty(CiState.NoWorkflow).Max();
}
