using System.Globalization;

namespace Portfolio.Domain;

public class Setting
{
    public long Id { get; set; }
    public required string Key { get; set; }
    /// <summary>Empty for the global value.</summary>
    public long? OrganisationId { get; set; }
    public required string Value { get; set; }
}

public sealed record SettingDefinition(string Key, string Label, string Description, string Default, bool OrganisationCanOverride, Func<string, string?> Validate);

public static class SettingCatalogue
{
    public const string StaleWarningMonths = "stale.warningMonths";
    public const string StaleCriticalMonths = "stale.criticalMonths";
    public const string TimeZone = "reporting.timeZone";
    public const string DailySyncTime = "sync.dailyTime";
    public const string ExcludeNotPlanned = "flow.excludeNotPlanned";
    public const string BulkSize = "flow.bulkSize";
    public const string StalledDays = "sprint.stalledDays";
    public const string LongDays = "quality.longDays";

    public static readonly IReadOnlyList<SettingDefinition> All =
    [
        new(StaleWarningMonths, "Stale repository: warning", "Months without a commit on the default branch before a repository gets a warning.", "5", true, Months),
        new(StaleCriticalMonths, "Stale repository: critical", "Months without a commit on the default branch before a repository counts as stale.", "7", true, Months),
        new(TimeZone, "Reporting time zone", "Decides where days, weeks and months begin in reports.", "Europe/Amsterdam", false,
            v => TimeZoneInfo.TryFindSystemTimeZoneById(v, out _) ? null : "Enter a time zone name such as Europe/Amsterdam."),
        new(DailySyncTime, "Daily synchronisation time", "Local time in the reporting time zone, as hours and minutes.", "06:00", false,
            v => TimeOnly.TryParseExact(v, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? null : "Enter a time such as 06:00."),
        new(ExcludeNotPlanned, "Leave out issues closed as not planned", "Issues closed as \"not planned\" or \"duplicate\" count as excluded in flow figures. Enter true or false.", "true", false,
            v => v is "true" or "false" ? null : "Enter true or false."),
        new(BulkSize, "Bulk change size", "This many cards or more moved to one status on a project within ten minutes are marked as a bulk change.", "10", false,
            v => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 2 and <= 1000 ? null : "Enter a whole number from 2 to 1000."),
        new(StalledDays, "Stalled after", "Days without a status move before an item in development is listed as stalled in the sprint report.", "7", false,
            v => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 365 ? null : "Enter a whole number of days from 1 to 365."),
        new(LongDays, "Too long in one stage", "The data quality page lists a card that is in development, or delivered but not done, for more than this many days.", "90", false,
            v => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 1000 ? null : "Enter a whole number of days from 1 to 1000."),
    ];

    public static SettingDefinition? Find(string key) => All.FirstOrDefault(d => d.Key == key);

    /// <summary>Organisation value, then global value, then the built-in default.</summary>
    public static string Resolve(SettingDefinition definition, IEnumerable<Setting> stored, long? organisationId)
    {
        var values = stored.Where(s => s.Key == definition.Key).ToList();
        return (organisationId is null ? null : values.FirstOrDefault(s => s.OrganisationId == organisationId)?.Value)
            ?? values.FirstOrDefault(s => s.OrganisationId is null)?.Value
            ?? definition.Default;
    }

    private static string? Months(string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 120 ? null : "Enter a whole number of months from 1 to 120.";
}
