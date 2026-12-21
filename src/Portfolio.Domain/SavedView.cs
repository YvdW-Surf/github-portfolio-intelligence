namespace Portfolio.Domain;

/// <summary>Filter: a page with its filters, to open again. Dashboard: the order of the widgets on the portfolio page.</summary>
public enum ViewKind { Filter, Dashboard }

/// <summary>Personal: only its owner sees it, and it never changes shared settings.</summary>
public class SavedView
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public ViewKind Kind { get; set; }
    public string Name { get; set; } = "";
    /// <summary>JSON: the page and its query for a filter, the widgets for a dashboard.</summary>
    public string Content { get; set; } = "{}";
    public DateTimeOffset CreatedAt { get; set; }
}
