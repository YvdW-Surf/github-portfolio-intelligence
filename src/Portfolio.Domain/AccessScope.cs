namespace Portfolio.Domain;

/// <summary>What one user may see. Roles do not widen this: administrators also need a grant.</summary>
/// <param name="Organisations">Every organisation with a grant of any kind. Says nothing yet about what is visible in it.</param>
/// <param name="Whole">Organisations of which all public data is visible.</param>
/// <param name="WithPrivate">The part of Whole of which private data is visible too.</param>
/// <param name="Selected">Organisations of which only chosen projects are visible.</param>
/// <param name="Projects">The chosen projects.</param>
public sealed record AccessScope(IReadOnlyCollection<long> Organisations, IReadOnlyCollection<long> Whole, IReadOnlyCollection<long> WithPrivate,
    IReadOnlyCollection<long> Selected, IReadOnlyCollection<long> Projects)
{
    public static AccessScope From(IEnumerable<OrganisationAccess> grants)
    {
        var all = grants.ToList();
        var whole = all.Where(g => !g.SelectedOnly).ToList();
        var selected = all.Where(g => g.SelectedOnly).ToList();
        return new([.. all.Select(g => g.OrganisationId)], [.. whole.Select(g => g.OrganisationId)], [.. whole.Where(g => g.IncludePrivate).Select(g => g.OrganisationId)],
            [.. selected.Select(g => g.OrganisationId)], [.. selected.SelectMany(g => g.Projects).Select(p => p.ProjectId)]);
    }
}
