namespace Portfolio.Domain;

public enum ChangeKind
{
    /// <summary>New on the board.</summary>
    Added,
    Started,
    Delivered,
    Done,
    /// <summary>Ended the week in an earlier stage than it began in.</summary>
    MovedBack,
    /// <summary>Changed stage, and ended the week in the stage it began in.</summary>
    BackAndForth,
    /// <summary>In development for longer than the suggested SLE since this week.</summary>
    PastTarget,
}

/// <param name="InBulk">Part of a bulk change: a clean-up or a release rather than separate work.</param>
public sealed record CardChange(ChangeKind Kind, DateTimeOffset At, bool InBulk);

/// <summary>What happened to a card in a period, by comparing where it was at the start with where it was at the end. Every kind occurs once at most.</summary>
public static class WeeklyChanges
{
    /// <summary>
    /// Whether a move that GitHub gave no date was made in a period that starts here. The application noticed it at a synchronisation, and
    /// it was made after the one before, but not after GitHub's own date of the last change of the card.
    /// </summary>
    public static bool IsSince(DateTimeOffset from, DateTimeOffset? observedAfter, DateTimeOffset cardUpdatedAt) => observedAfter >= from && cardUpdatedAt >= from;

    /// <param name="to">Not included. A period that still runs counts until now.</param>
    /// <param name="targetDays">The suggested SLE for development, as it is today.</param>
    /// <param name="bulk">See <see cref="FlowMetrics.BulkChanges"/>.</param>
    /// <param name="undated">Moves that were noticed at this moment, but may have been made before the period. They do not count.</param>
    public static IReadOnlyList<CardChange> Of(SprintItem item, DateTimeOffset from, DateTimeOffset to, int? targetDays, DateTimeOffset now, ISet<(long Project, DateTimeOffset Moment)> bulk, IReadOnlySet<DateTimeOffset>? undated = null)
    {
        var end = to < now ? to : now;
        var stages = item.Stages;
        var project = item.Issue.Cards[0].ProjectId;
        var first = stages.TakeWhile(s => s.Start < from).Count();
        var until = stages.TakeWhile(s => s.Start < end).Count();
        // A card that came in with a move, such as straight into "In progress", was nowhere before. One that was first seen there may have been there for long.
        SprintStage Previous(int i) => i > 0 ? stages[i - 1].Stage : item.Visits[0].Start is null ? stages[0].Stage : SprintStage.Backlog;
        var moves = Enumerable.Range(first, Math.Max(0, until - first)).Where(i => item.Visits[i].Start is { } at && undated?.Contains(at) != true && stages[i].Stage != Previous(i)).ToList();

        var changes = new List<CardChange>();
        void Add(ChangeKind kind, IEnumerable<int> at)
        {
            if (at.Select(i => (int?)i).FirstOrDefault() is { } i) changes.Add(new(kind, item.Visits[i].Start!.Value, bulk.Contains((project, item.Visits[i].Start!.Value))));
        }
        if (moves.Count > 0)
        {
            var (before, after) = (Previous(first), stages[until - 1].Stage);
            var latest = Enumerable.Reverse(moves).ToList();
            // The last time it crossed the line is the one that held.
            IEnumerable<int> Into(SprintStage stage) => latest.Where(i => Previous(i) < stage && stages[i].Stage >= stage);
            if (before == SprintStage.Backlog && after > before) Add(ChangeKind.Started, moves.Where(i => stages[i].Stage == SprintStage.Development));
            if (before < SprintStage.Delivered && after >= SprintStage.Delivered) Add(ChangeKind.Delivered, Into(SprintStage.Delivered));
            if (before < SprintStage.Done && after == SprintStage.Done) Add(ChangeKind.Done, Into(SprintStage.Done));
            if (after < before) Add(ChangeKind.MovedBack, latest.Where(i => stages[i].Stage < Previous(i)));
            if (after == before) Add(ChangeKind.BackAndForth, latest);
        }
        // Without a known start, the day it passed the SLE is not known either.
        if (targetDays is { } days && item is { StartIsMinimum: false, StartedAt: { } started, IsOnBoard: true } && started.AddDays(days) is var passed && passed >= from && passed < end && item.InProgressAt(passed))
            changes.Add(new(ChangeKind.PastTarget, passed, false));
        return changes;
    }
}
