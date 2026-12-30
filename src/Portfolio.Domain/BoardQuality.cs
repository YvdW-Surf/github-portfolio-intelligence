namespace Portfolio.Domain;

/// <summary>Why a card makes figures less reliable, or needs a clean-up on GitHub.</summary>
public enum QualityProblem
{
    LongDelivered,
    LongInDevelopment,
    /// <summary>Closed on GitHub, and on the board still in the backlog or in development. Closed in a delivered column is fine: it waits for its release.</summary>
    ClosedNotDone,
    OpenInDone,
    NoStatus,
    /// <summary>It is, or was, in a status without a meaning. The figures leave it out.</summary>
    UnknownStatus,
    /// <summary>Still in development, in an iteration that is over.</summary>
    EndedSprint,
}

public static class BoardQuality
{
    /// <param name="issue">With only its card on this board, which must be open.</param>
    /// <param name="item">The same card for the sprint report. Empty when it does not count there.</param>
    /// <param name="longDays">More days than this in development or delivered is too long.</param>
    public static IReadOnlyList<QualityProblem> Check(FlowIssue issue, SprintItem? item, Func<string, Mapping?> resolve, int longDays, bool excludeNotPlanned, bool inEndedSprint, DateTimeOffset now)
    {
        if (excludeNotPlanned && FlowMetrics.IsClosedAsExcluded(issue)) return [];
        var periods = issue.Cards[0].Periods;
        var current = StatusKeys.Name(periods.OrderBy(p => p.StartedAt ?? DateTimeOffset.MinValue).ThenBy(p => p.EndedAt ?? DateTimeOffset.MaxValue).LastOrDefault()?.Status);
        if (current is not null && resolve(current)?.Category == StatusCategory.Excluded) return [];
        if (UnknownStatuses(issue, resolve).Count > 0) return [QualityProblem.UnknownStatus];
        if (current is null) return [QualityProblem.NoStatus];
        if (item is null) return [];

        var closed = issue.State == WorkItemState.Closed;
        bool TooLong(DateTimeOffset? since) => (now - since)?.TotalDays > longDays;
        var problems = new List<QualityProblem>();
        if (item.Stage == SprintStage.Delivered && TooLong(item.WaitingSince)) problems.Add(QualityProblem.LongDelivered);
        if (closed && item.Stage < SprintStage.Delivered) problems.Add(QualityProblem.ClosedNotDone);
        if (!closed && item.Stage == SprintStage.Development)
        {
            if (TooLong(item.StartedAt)) problems.Add(QualityProblem.LongInDevelopment);
            if (inEndedSprint) problems.Add(QualityProblem.EndedSprint);
        }
        if (!closed && item.Stage == SprintStage.Done) problems.Add(QualityProblem.OpenInDone);
        return problems;
    }

    public static IReadOnlyList<string> UnknownStatuses(FlowIssue issue, Func<string, Mapping?> resolve) =>
        [.. issue.Cards[0].Periods.Select(p => StatusKeys.Name(p.Status)).OfType<string>().Where(s => resolve(s) is null).Distinct()];

    /// <summary>
    /// The last day of the newest iteration, when it is over and cards still moved after it. A board without iterations in use, or one where
    /// nothing moves any more, is no problem.
    /// </summary>
    public static DateOnly? SprintsEnded(IReadOnlyList<SprintPeriod> iterations, IEnumerable<FlowIssue> issues, DateTimeOffset now)
    {
        if (iterations.Count == 0 || iterations.MaxBy(i => i.To)! is not { } newest || newest.To > now) return null;
        return issues.SelectMany(i => i.Cards).SelectMany(c => c.Periods).Any(p => FlowMetrics.KnownStart(p) >= newest.To) ? newest.LastDay : null;
    }
}
