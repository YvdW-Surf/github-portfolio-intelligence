namespace Portfolio.Domain;

/// <summary>Anything that belongs to an organisation and may be private on GitHub.</summary>
public interface IOrganisationData
{
    long OrganisationId { get; }
    bool IsPrivate { get; }
}

/// <summary>What one user may see. Roles do not widen this: administrators also need a grant.</summary>
public sealed record AccessScope(IReadOnlyCollection<long> Organisations, IReadOnlyCollection<long> WithPrivate)
{
    public static AccessScope From(IEnumerable<OrganisationAccess> grants)
    {
        var all = grants.ToList();
        return new([.. all.Select(g => g.OrganisationId)], [.. all.Where(g => g.IncludePrivate).Select(g => g.OrganisationId)]);
    }
}

public static class AccessScopeExtensions
{
    /// <summary>The single place where organisation data is filtered. Apply it before aggregating.</summary>
    public static IQueryable<T> VisibleTo<T>(this IQueryable<T> source, AccessScope scope) where T : IOrganisationData
    {
        var organisations = scope.Organisations.ToArray();
        var withPrivate = scope.WithPrivate.ToArray();
        return source.Where(x => organisations.Contains(x.OrganisationId) && (!x.IsPrivate || withPrivate.Contains(x.OrganisationId)));
    }
}
