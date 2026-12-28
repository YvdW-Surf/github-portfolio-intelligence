using System.Globalization;
using System.Text;

namespace Portfolio.Domain;

public enum StatusCategory { ToDo, Wip, Done, Excluded }

/// <summary>What a WIP status says about the work. Only WIP statuses have one.</summary>
public enum FlowActivity { Active, Waiting, Blocked }

/// <summary>
/// The category of a status name on one level: the whole portfolio (no organisation, no project), one organisation, or one project.
/// Only confirmed mappings are stored. Suggestions are computed and have no effect.
/// </summary>
public class StatusMapping
{
    public long Id { get; set; }
    public long? OrganisationId { get; set; }
    public long? ProjectId { get; set; }
    /// <summary>See <see cref="StatusKeys.Of"/>.</summary>
    public required string StatusKey { get; set; }
    public StatusCategory Category { get; set; }
    public FlowActivity? Activity { get; set; }
    /// <summary>Development is finished in this WIP status. Empty lets <see cref="DeliveredStatuses"/> decide.</summary>
    public bool? AfterDevelopment { get; set; }
    public Mapping ToMapping() => new(Category, Activity, AfterDevelopment);
    public long ConfirmedBy { get; set; }
    public DateTimeOffset ConfirmedAt { get; set; }
}

public enum RulePurpose { WorkType, Blocked }
public enum RuleMatch { IssueType, Label }

/// <summary>Decides an item's work type, or that it is blocked, from its issue type or labels. Lower priority numbers win.</summary>
public class ClassificationRule
{
    public long Id { get; set; }
    public long? OrganisationId { get; set; }
    public long? ProjectId { get; set; }
    public RulePurpose Purpose { get; set; }
    public RuleMatch MatchOn { get; set; }
    public required string MatchValue { get; set; }
    /// <summary>The work type. Empty for blocked rules.</summary>
    public string? Result { get; set; }
    public int Priority { get; set; }
}

public enum MappingLevel { Portfolio, Organisation, Project }

public sealed record Mapping(StatusCategory Category, FlowActivity? Activity, bool? AfterDevelopment = null);

public static class StatusKeys
{
    /// <summary>
    /// Status history holds names only, and names change. "Done", "✅ Done" and " done " therefore share one key:
    /// lower case, without leading symbols or emoji, with single spaces.
    /// </summary>
    /// <summary>
    /// GitHub reports a card without a status as an empty name in its status history. That is no status, not a status
    /// called "": it cannot be mapped, so it would leave every item that ever had it out of the figures.
    /// </summary>
    public static string? Name(string? name) => string.IsNullOrWhiteSpace(name) ? null : name;

    public static string Of(string name)
    {
        var start = 0;
        while (start < name.Length && !char.IsLetterOrDigit(name, start)) start += char.IsSurrogatePair(name, start) ? 2 : 1;
        // A name of only symbols or emoji keeps them, so that it can still be mapped.
        if (start == name.Length) start = 0;
        var text = new StringBuilder();
        foreach (var part in name[start..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            text.Append(text.Length == 0 ? "" : " ").Append(part);
        return text.ToString().ToLower(CultureInfo.InvariantCulture);
    }

    /// <summary>A starting point for people to confirm. "Delivered" is WIP, as decided on 2026-12-21.</summary>
    public static Mapping? Suggest(string key)
    {
        bool Has(params string[] words) => words.Any(w => key == w || key.StartsWith(w + " ", StringComparison.Ordinal) || key.Contains(" " + w, StringComparison.Ordinal));
        if (Has("blocked", "impediment")) return new(StatusCategory.Wip, FlowActivity.Blocked);
        if (Has("won't do", "wont do", "wontfix", "cancelled", "canceled", "rejected", "duplicate", "obsolete", "not planned")) return new(StatusCategory.Excluded, null);
        if (Has("delivered", "waiting", "on hold", "ready for release", "ready to release", "ready for deploy", "awaiting")) return new(StatusCategory.Wip, FlowActivity.Waiting);
        if (Has("done", "closed", "finished", "released", "complete", "completed", "merged", "shipped")) return new(StatusCategory.Done, null);
        if (Has("in progress", "doing", "in review", "review", "testing", "test", "qa", "development", "in development", "acceptance")) return new(StatusCategory.Wip, FlowActivity.Active);
        if (Has("todo", "to do", "backlog", "new", "triage", "ready", "icebox", "inbox", "planned", "next")) return new(StatusCategory.ToDo, null);
        return null;
    }
}

/// <summary>Finds the mapping of a status: project first, then organisation, then the whole portfolio.</summary>
public sealed class MappingSet(IEnumerable<StatusMapping> mappings)
{
    private readonly Dictionary<(long? Organisation, long? Project, string Key), StatusMapping> all =
        mappings.ToDictionary(m => (m.ProjectId is null ? m.OrganisationId : null, m.ProjectId, m.StatusKey));

    public (Mapping Mapping, MappingLevel Level)? Resolve(long projectId, long organisationId, string status)
    {
        var key = StatusKeys.Of(status);
        if (all.TryGetValue((null, projectId, key), out var m)) return (m.ToMapping(), MappingLevel.Project);
        if (all.TryGetValue((organisationId, null, key), out m)) return (m.ToMapping(), MappingLevel.Organisation);
        if (all.TryGetValue((null, null, key), out m)) return (m.ToMapping(), MappingLevel.Portfolio);
        return null;
    }

    /// <summary>The mapping a level would inherit from the levels above it.</summary>
    public (Mapping Mapping, MappingLevel Level)? Inherited(long? organisationId, long? projectId, long? projectOrganisationId, string key)
    {
        if (projectId is not null && all.TryGetValue((projectOrganisationId, null, key), out var m)) return (m.ToMapping(), MappingLevel.Organisation);
        if ((projectId is not null || organisationId is not null) && all.TryGetValue((null, null, key), out m)) return (m.ToMapping(), MappingLevel.Portfolio);
        return null;
    }
}
