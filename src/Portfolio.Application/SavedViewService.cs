using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Portfolio.Domain;

namespace Portfolio.Application;

/// <param name="Page">The address of the page, such as /flow.</param>
/// <param name="Query">Its filters, as in the address after the question mark, without it.</param>
public sealed record ViewView(long Id, string Name, string Page, string Query);

public sealed record NewView(string Name, string Page, string Query);

/// <param name="Key">The widget, such as "attention" or "ci".</param>
public sealed record WidgetPlacement(string Key, bool Hidden);

/// <param name="Widgets">In the order they are shown. Widgets that are not named follow at the end, so new ones appear by themselves.</param>
public sealed record DashboardLayout(IReadOnlyList<WidgetPlacement> Widgets);

/// <summary>Personal views and the personal layout of the portfolio page. Nobody else sees them, so they are not audited.</summary>
public class SavedViewService(IPortfolioDb db, TimeProvider clock)
{
    private const string LayoutName = "portfolio";
    private const int MaxViews = 50;
    private sealed record FilterContent(string Page, string Query);

    public async Task<IReadOnlyList<ViewView>> ListAsync(long userId, CancellationToken ct) =>
        [.. (await db.SavedViews.AsNoTracking().Where(v => v.UserId == userId && v.Kind == ViewKind.Filter).OrderBy(v => v.Name).ToListAsync(ct))
            .Select(v => (v, c: JsonSerializer.Deserialize<FilterContent>(v.Content)!)).Select(x => new ViewView(x.v.Id, x.v.Name, x.c.Page, x.c.Query))];

    public Task<IReadOnlyList<ViewView>> AddAsync(long userId, NewView body, CancellationToken ct) =>
        db.ExclusiveAsync($"views-{userId}", async () =>
        {
            var name = body.Name?.Trim() ?? "";
            var query = (body.Query ?? "").TrimStart('?');
            if (name.Length is 0 or > 80) throw new RuleException("Give the view a name of at most 80 characters.");
            // Only pages of this application, so that a view can never send someone elsewhere.
            if (body.Page is not { Length: > 0 and <= 200 } page || !page.StartsWith('/') || page.StartsWith("//") || page.Contains('?') || page.Contains('#') || page.Contains('\\'))
                throw new RuleException("A view must be a page of this application.");
            if (query.Length > 2000) throw new RuleException("The filters of this view are too long.");
            var views = await db.SavedViews.Where(v => v.UserId == userId && v.Kind == ViewKind.Filter).ToListAsync(ct);
            if (views.Any(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new RuleException($"You already have a view named {name}.");
            if (views.Count >= MaxViews) throw new RuleException($"You can keep at most {MaxViews} views. Remove one first.");
            db.SavedViews.Add(new SavedView { UserId = userId, Kind = ViewKind.Filter, Name = name, Content = JsonSerializer.Serialize(new FilterContent(page, query)), CreatedAt = clock.GetUtcNow() });
            await db.SaveChangesAsync(ct);
            return await ListAsync(userId, ct);
        }, ct);

    public async Task<IReadOnlyList<ViewView>> DeleteAsync(long userId, long id, CancellationToken ct)
    {
        // Someone else's view is not found, rather than forbidden: its existence is personal too.
        var view = await db.SavedViews.SingleOrDefaultAsync(v => v.Id == id && v.UserId == userId && v.Kind == ViewKind.Filter, ct) ?? throw new RuleException("View not found.", RuleError.NotFound);
        db.SavedViews.Remove(view);
        await db.SaveChangesAsync(ct);
        return await ListAsync(userId, ct);
    }

    public async Task<DashboardLayout> LayoutAsync(long userId, CancellationToken ct)
    {
        var stored = await db.SavedViews.AsNoTracking().Where(v => v.UserId == userId && v.Kind == ViewKind.Dashboard && v.Name == LayoutName).Select(v => v.Content).SingleOrDefaultAsync(ct);
        return stored is null ? new([]) : JsonSerializer.Deserialize<DashboardLayout>(stored) ?? new([]);
    }

    /// <summary>Stores the layout; an empty list restores the standard one.</summary>
    public Task<DashboardLayout> SaveLayoutAsync(long userId, DashboardLayout body, CancellationToken ct) =>
        db.ExclusiveAsync($"views-{userId}", async () =>
        {
            var widgets = body.Widgets ?? [];
            if (widgets.Count > 50 || widgets.Any(w => w.Key is not { Length: > 0 and <= 40 }) || widgets.Select(w => w.Key).Distinct().Count() != widgets.Count)
                throw new RuleException("The layout is not valid.");
            var current = await db.SavedViews.SingleOrDefaultAsync(v => v.UserId == userId && v.Kind == ViewKind.Dashboard && v.Name == LayoutName, ct);
            if (widgets.Count == 0) { if (current is not null) db.SavedViews.Remove(current); }
            else
            {
                if (current is null) db.SavedViews.Add(current = new SavedView { UserId = userId, Kind = ViewKind.Dashboard, Name = LayoutName, CreatedAt = clock.GetUtcNow() });
                current.Content = JsonSerializer.Serialize(new DashboardLayout(widgets));
            }
            await db.SaveChangesAsync(ct);
            return new DashboardLayout(widgets);
        }, ct);
}
