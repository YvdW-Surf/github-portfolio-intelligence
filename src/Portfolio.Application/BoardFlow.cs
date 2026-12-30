using Portfolio.Domain;

namespace Portfolio.Application;

/// <summary>One board with its cards in stages. The sprint report, the weekly changes and the data quality page share it, so that they agree.</summary>
/// <param name="Issues">Every issue on the board, each with only its card on this board.</param>
/// <param name="Items">The ones that count: not excluded, and without a status that has no meaning.</param>
internal sealed record BoardFlow(Project Project, IReadOnlyList<ProjectStatus> Columns, DeliveredStatuses Delivered, Func<string, Mapping?> Resolve, IReadOnlyList<FlowIssue> Issues, IReadOnlyList<SprintItem> Items)
{
    /// <param name="project">With its statuses.</param>
    public static BoardFlow Of(FlowService.Loaded data, Project project) => Of(data, project, new MappingSet(data.Mappings), data.Issues);

    /// <summary>In the order of the projects.</summary>
    public static IReadOnlyList<BoardFlow> All(FlowService.Loaded data, IEnumerable<Project> projects)
    {
        var mappings = new MappingSet(data.Mappings);
        var issues = data.Issues.SelectMany(i => i.Cards.Select(c => c.ProjectId).Distinct().Select(p => (Project: p, Issue: i))).ToLookup(x => x.Project, x => x.Issue);
        return [.. projects.Select(p => Of(data, p, mappings, issues[p.Id]))];
    }

    private static BoardFlow Of(FlowService.Loaded data, Project project, MappingSet mappings, IEnumerable<FlowIssue> all)
    {
        List<ProjectStatus> columns = [.. project.Statuses.Where(s => s.IsCurrent).OrderBy(s => s.Position)];
        Mapping? Resolve(string status) => mappings.Resolve(project.Id, project.OrganisationId, status)?.Mapping;
        var delivered = new DeliveredStatuses([.. columns.Select(s => StatusKeys.Of(s.Name))]);
        List<FlowIssue> issues = [.. all.Select(i => i with { Cards = [i.Cards.Where(c => c.ProjectId == project.Id).OrderByDescending(c => c.IsOpen).First()] })];
        return new(project, columns, delivered, Resolve, issues,
            [.. issues.Select(i => SprintMetrics.Evaluate(i, Resolve, delivered, data.Rules, data.Options.ExcludeClosedAsNotPlanned, data.Bulk)).OfType<SprintItem>()]);
    }
}
