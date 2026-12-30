namespace Portfolio.Domain;

/// <summary>How far a ticket is on its board, for its colour. It follows the confirmed meaning of the status, not whether the issue is closed.</summary>
public enum TicketStage
{
    ToDo,
    Development,
    /// <summary>In progress, in a column for review or testing.</summary>
    Review,
    /// <summary>In progress, but nobody works on it, such as in a column for pauses.</summary>
    Waiting,
    Blocked,
    /// <summary>Development is finished, but the ticket is not done.</summary>
    Delivered,
    Done,
    Excluded,
    /// <summary>The status has no meaning yet, or the card has no status.</summary>
    Unknown,
    NoBoard,
}

public static class TicketStages
{
    private static readonly string[] Reviewing = ["review", "test", "testing", "qa", "acceptance"];

    public static TicketStage Of(string? status, Mapping? mapping, DeliveredStatuses delivered)
    {
        if (status is null || mapping is null) return TicketStage.Unknown;
        var key = StatusKeys.Of(status);
        return mapping.Category switch
        {
            StatusCategory.Done => TicketStage.Done,
            StatusCategory.ToDo => TicketStage.ToDo,
            StatusCategory.Excluded => TicketStage.Excluded,
            _ when mapping.Activity == FlowActivity.Blocked => TicketStage.Blocked,
            _ when delivered.Contains(key, mapping) => TicketStage.Delivered,
            _ when mapping.Activity == FlowActivity.Waiting => TicketStage.Waiting,
            // Only the colour depends on these words. Figures use the confirmed meaning alone.
            _ => key.Split(' ', '/', '-').Any(Reviewing.Contains) ? TicketStage.Review : TicketStage.Development,
        };
    }
}
