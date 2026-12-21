using Portfolio.Domain;

namespace Portfolio.Application;

public static class Visibility
{
    /// <summary>Items on visible boards. A public board can hold work from a private repository; that needs access to the repository too.</summary>
    public static IQueryable<ProjectItem> BoardItems(this IPortfolioDb db, AccessScope scope)
    {
        var projects = db.Projects.VisibleTo(scope).Select(p => p.Id);
        var repositories = db.Repositories.VisibleTo(scope).Select(r => r.Id);
        return db.ProjectItems.Where(i => i.MissingSince == null && projects.Contains(i.ProjectId)
            && (i.WorkItemId == null || db.WorkItems.Any(w => w.Id == i.WorkItemId && (w.RepositoryId == null ? !w.IsPrivate : repositories.Contains(w.RepositoryId.Value)))));
    }
}
