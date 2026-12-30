namespace Portfolio.Domain;

/// <summary>Why the work on a ticket ended.</summary>
public enum TicketEnd
{
    Done,
    /// <summary>Closed on GitHub, while the status on its board is not a done one.</summary>
    Closed,
    /// <summary>Open, but no longer in progress, such as moved back to the backlog.</summary>
    Paused,
}

/// <param name="StartedAt">First entry into a status in progress. Empty when the work did not start, or nothing shows when.</param>
/// <param name="StartIsKnown">Otherwise the work started then or earlier.</param>
/// <param name="EndedAt">Empty while the ticket is in progress or did not start.</param>
/// <param name="EndIsKnown">Otherwise the work ended then or earlier.</param>
/// <param name="DueOn">The due date of its milestone, while the ticket is open.</param>
public sealed record TicketTime(long Id, DateTimeOffset? StartedAt, bool StartIsKnown, DateTimeOffset? EndedAt, bool EndIsKnown, TicketEnd? End, DateOnly? DueOn)
{
    /// <summary>Follows the same rules as the flow metrics, so that every page names the same moments.</summary>
    /// <param name="flow">Empty for a ticket that is on no board.</param>
    public static TicketTime Of(WorkItem ticket, ItemFlow? flow)
    {
        var start = flow?.WipStart ?? flow?.WipSeen;
        // A status without a meaning may have been in progress before.
        var startIsKnown = flow is { WipStart: not null, UnmappedStatuses.Count: 0 };
        var (end, endIsKnown, reason) = flow is { IsDone: true } ? (flow.CompletedAt ?? flow.CompletionNoticedAt ?? flow.EarliestSeen, flow.CompletedAt is not null, TicketEnd.Done)
            : ticket.State != WorkItemState.Open ? (ticket.ClosedAt, ticket.ClosedAt is not null, TicketEnd.Closed)
            : flow is not null && flow.Category != StatusCategory.Wip ? (flow.WipSpans.Max(s => s.End), true, TicketEnd.Paused)
            : ((DateTimeOffset?)null, false, (TicketEnd?)null);
        // A move without a date can seem to come after the closing of the ticket.
        if (end < start) end = start;
        return new(ticket.Id, start, startIsKnown, end, endIsKnown && end is not null, end is null ? null : reason, ticket.State == WorkItemState.Open ? ticket.DueOn : null);
    }
}
