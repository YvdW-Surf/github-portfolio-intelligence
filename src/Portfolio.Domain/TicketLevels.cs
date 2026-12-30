namespace Portfolio.Domain;

/// <summary>Issue types on GitHub for work above a normal ticket.</summary>
public static class TicketLevels
{
    private static readonly string[] Higher = ["objective", "initiative", "epic"];
    public static bool IsEpic(string? type) => string.Equals(type, "epic", StringComparison.OrdinalIgnoreCase);
    public static bool IsHigher(string? type) => type is not null && Higher.Contains(type.ToLowerInvariant());
}
