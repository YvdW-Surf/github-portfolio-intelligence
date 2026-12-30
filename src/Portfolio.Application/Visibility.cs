using Portfolio.Domain;

namespace Portfolio.Application;

/// <summary>The single place where organisation data is filtered. Apply it before aggregating.</summary>
public static class Visibility
{
    public static IQueryable<Project> VisibleProjects(this IPortfolioDb db, AccessScope scope)
    {
        var (whole, withPrivate, chosen) = (scope.Whole.ToArray(), scope.WithPrivate.ToArray(), scope.Projects.ToArray());
        return db.Projects.Where(p => (whole.Contains(p.OrganisationId) && (!p.IsPrivate || withPrivate.Contains(p.OrganisationId))) || chosen.Contains(p.Id));
    }

    /// <summary>
    /// With chosen projects, the public repositories that belong to one of them. Private ones stay hidden: a single card on a board must not
    /// open a whole private repository.
    /// </summary>
    public static IQueryable<Repository> VisibleRepositories(this IPortfolioDb db, AccessScope scope)
    {
        var (whole, withPrivate, selected, chosen) = (scope.Whole.ToArray(), scope.WithPrivate.ToArray(), scope.Selected.ToArray(), scope.Projects.ToArray());
        // The same rule for a confirmed relationship as ProjectRepository.StateOf.
        return db.Repositories.Where(r => (whole.Contains(r.OrganisationId) && (!r.IsPrivate || withPrivate.Contains(r.OrganisationId)))
            || (selected.Contains(r.OrganisationId) && !r.IsPrivate && db.ProjectRepositories.Any(x => x.RepositoryId == r.Id && chosen.Contains(x.ProjectId)
                && (x.Decision == RelationshipDecision.Confirmed || x.Decision == RelationshipDecision.Added
                    || (x.Decision == RelationshipDecision.None && (x.IsLinked || x.ItemCount > 0))))));
    }

    /// <summary>
    /// Items on visible boards. A public board can hold work from a private repository; that needs access to the repository too. On a chosen
    /// board every card of its own organisation counts, so that everyone who sees the board sees the same figures.
    /// </summary>
    public static IQueryable<ProjectItem> BoardItems(this IPortfolioDb db, AccessScope scope)
    {
        var chosen = scope.Projects.ToArray();
        var projects = db.VisibleProjects(scope).Select(p => p.Id);
        var repositories = db.VisibleRepositories(scope).Select(r => r.Id);
        return db.ProjectItems.Where(i => i.MissingSince == null && projects.Contains(i.ProjectId)
            && (i.WorkItemId == null || db.WorkItems.Any(w => w.Id == i.WorkItemId && (w.RepositoryId == null ? !w.IsPrivate : repositories.Contains(w.RepositoryId.Value)
                || (chosen.Contains(i.ProjectId) && db.Repositories.Any(r => r.Id == w.RepositoryId && db.Projects.Any(p => p.Id == i.ProjectId && p.OrganisationId == r.OrganisationId)))))));
    }

    /// <summary>Issues of visible repositories, and those that are visible as a card.</summary>
    public static IQueryable<WorkItem> VisibleIssues(this IPortfolioDb db, AccessScope scope)
    {
        var repositories = db.VisibleRepositories(scope).Select(r => r.Id);
        var cards = db.BoardItems(scope).Select(i => i.WorkItemId);
        return db.WorkItems.Where(w => w.Kind == WorkItemKind.Issue && w.MissingSince == null
            && ((w.RepositoryId != null && repositories.Contains(w.RepositoryId.Value)) || cards.Contains(w.Id)));
    }
}
