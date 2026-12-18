using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Portfolio.Application;
using Portfolio.Domain;

namespace Portfolio.Api;

public sealed record SessionUser(long Id, string Login, Role Role);
public sealed record SessionView(bool SignInConfigured, SessionUser? User, string CsrfToken);
public sealed record OrganisationView(long Id, string Login, DateTimeOffset? LastSuccessfulSync);
public sealed record AddUser(string Login, Role Role);
public sealed record UpdateUser(Role Role, bool IsActive);
public sealed record SetAccess(IReadOnlyList<AccessGrant> Access);
/// <param name="Value">Null restores the inherited value.</param>
public sealed record SetSetting(string? Value);
public sealed record AuditView(long Id, string? User, string Action, string Subject, string? OldValue, string? NewValue, DateTimeOffset OccurredAt);

public static class Endpoints
{
    public static void MapPortfolio(this WebApplication app, GitHubOptions gitHub)
    {
        app.MapGet("/auth/login", IResult () => gitHub.SignInConfigured
            ? Results.Challenge(new AuthenticationProperties { RedirectUri = "/" }, [Authentication.GitHub])
            : Results.Redirect("/?signin=unconfigured")).ExcludeFromDescription();

        var api = app.MapGroup("/api").RequireAuthorization();

        api.MapGet("/session", (HttpContext http, IAntiforgery antiforgery) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var user = http.User.Identity?.IsAuthenticated == true
                ? new SessionUser(http.User.UserId(), http.User.Identity.Name!, Enum.Parse<Role>(http.User.FindFirst(System.Security.Claims.ClaimTypes.Role)!.Value)) : null;
            return new SessionView(gitHub.SignInConfigured, user, antiforgery.GetAndStoreTokens(http).RequestToken!);
        }).AllowAnonymous().WithName("getSession");

        api.MapPost("/session/end", async Task<NoContent> (HttpContext http) =>
        {
            await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return TypedResults.NoContent();
        }).WithName("endSession");

        api.MapGet("/organisations", async (HttpContext http, IPortfolioDb db, UserService users, CancellationToken ct) =>
        {
            var visible = (await users.ScopeAsync(http.User.UserId(), ct)).Organisations.ToArray();
            return await Organisations(db.Organisations.Where(o => visible.Contains(o.Id)), ct);
        }).WithName("listOrganisations");

        api.MapGet("/settings", (long? organisationId, SettingService settings, CancellationToken ct) => settings.ListAsync(organisationId, ct))
            .RequireAuthorization(Authentication.AdministratorPolicy).WithName("listSettings");
        api.MapPut("/settings/{key}", (string key, long? organisationId, SetSetting body, HttpContext http, SettingService settings, CancellationToken ct) =>
            settings.SetAsync(http.User.UserId(), key, organisationId, body.Value, ct))
            .RequireAuthorization(Authentication.AdministratorPolicy).WithName("setSetting");

        var admin = api.MapGroup("/admin").RequireAuthorization(Authentication.AdministratorPolicy);
        admin.MapGet("/organisations", (IPortfolioDb db, CancellationToken ct) => Organisations(db.Organisations, ct)).WithName("listAllOrganisations");
        admin.MapGet("/users", (UserService users, CancellationToken ct) => users.ListAsync(ct)).WithName("listUsers");
        admin.MapPost("/users", (AddUser body, HttpContext http, UserService users, CancellationToken ct) =>
            users.AddAsync(http.User.UserId(), body.Login, body.Role, ct)).WithName("addUser");
        admin.MapPut("/users/{id:long}", (long id, UpdateUser body, HttpContext http, UserService users, CancellationToken ct) =>
            users.UpdateAsync(http.User.UserId(), id, body.Role, body.IsActive, ct)).WithName("updateUser");
        admin.MapPut("/users/{id:long}/access", (long id, SetAccess body, HttpContext http, UserService users, CancellationToken ct) =>
            users.SetAccessAsync(http.User.UserId(), id, body.Access, ct)).WithName("setUserAccess");
        admin.MapGet("/audit", async (long? before, IPortfolioDb db, CancellationToken ct) =>
            await (from a in db.AuditEntries.AsNoTracking()
                   where before == null || a.Id < before
                   join u in db.Users on a.UserId equals (long?)u.Id into matches
                   from u in matches.DefaultIfEmpty()
                   orderby a.Id descending
                   select new AuditView(a.Id, u == null ? null : u.Login, a.Action, a.Subject, a.OldValue, a.NewValue, a.OccurredAt)).Take(50).ToListAsync(ct)).WithName("listAudit");

        app.MapFallback("/api/{**path}", () => Results.Problem(title: "Not found.", statusCode: 404));
    }

    private static Task<List<OrganisationView>> Organisations(IQueryable<Organisation> source, CancellationToken ct) =>
        source.AsNoTracking().OrderBy(o => o.Login).Select(o => new OrganisationView(o.Id, o.Login, o.LastSuccessfulSync)).ToListAsync(ct);
}
