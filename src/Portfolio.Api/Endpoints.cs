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
public sealed record OrganisationView(long Id, string Login, DateTimeOffset? LastSuccessfulSync, bool IsConnected, bool CountsInTotals);
public sealed record ConnectOrganisation(string GitHubId);
public sealed record UpdateOrganisation(bool IsConnected, bool CountsInTotals);
public sealed record DismissLink(bool IsDismissed);
public sealed record DecideRelationship(RelationshipDecision Decision);
public sealed record AddUser(string Login, Role Role);
public sealed record UpdateUser(Role Role, bool IsActive);
public sealed record SetAccess(IReadOnlyList<AccessGrant> Access);
/// <param name="Value">Null restores the inherited value.</param>
public sealed record SetSetting(string? Value);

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

        api.MapGet("/overview", async (HttpContext http, UserService users, PortfolioQueries data, CancellationToken ct) => await data.OverviewAsync(await users.ScopeAsync(http.User.UserId(), ct), ct)).WithName("getOverview");
        api.MapGet("/projects", async (HttpContext http, UserService users, PortfolioQueries data, CancellationToken ct) => await data.ProjectsAsync(await users.ScopeAsync(http.User.UserId(), ct), ct)).WithName("listProjects");
        api.MapGet("/repositories", async (HttpContext http, UserService users, PortfolioQueries data, CancellationToken ct) => await data.RepositoriesAsync(await users.ScopeAsync(http.User.UserId(), ct), ct)).WithName("listRepositories");
        api.MapGet("/report", async (HttpContext http, UserService users, PortfolioQueries data, CancellationToken ct) => await data.ReportAsync(await users.ScopeAsync(http.User.UserId(), ct), ct)).WithName("getDiscoveryReport");
        api.MapGet("/relationships", async (HttpContext http, UserService users, RelationshipService data, CancellationToken ct) => await data.ListAsync(await users.ScopeAsync(http.User.UserId(), ct), ct)).WithName("listRelationships");
        api.MapGet("/relationships/shared-cards", async (HttpContext http, UserService users, RelationshipService data, CancellationToken ct) => await data.SharedAsync(await users.ScopeAsync(http.User.UserId(), ct), ct)).WithName("listSharedCards");
        api.MapGet("/tickets", async (HttpContext http, UserService users, TicketService data, CancellationToken ct) => await data.LinkedAsync(await users.ScopeAsync(http.User.UserId(), ct), ct)).WithName("listLinkedTickets");
        api.MapGet("/tickets/timeline", async (long[]? add, HttpContext http, UserService users, TicketService data, CancellationToken ct) => await data.TimelineAsync(await users.ScopeAsync(http.User.UserId(), ct), add ?? [], ct)).WithName("ticketTimeline");
        api.MapGet("/tickets/find", async (string? q, HttpContext http, UserService users, TicketService data, CancellationToken ct) => await data.FindAsync(await users.ScopeAsync(http.User.UserId(), ct), q, ct)).WithName("findTickets");
        api.MapGet("/tickets/missing-links", async (HttpContext http, UserService users, TicketService data, CancellationToken ct) => await data.MissingAsync(await users.ScopeAsync(http.User.UserId(), ct), ct)).WithName("listMissingLinks");
        api.MapPut("/tickets/missing-links/{one:long}/{other:long}", async Task<NoContent> (long one, long other, DismissLink body, HttpContext http, UserService users, TicketService tickets, CancellationToken ct) =>
        {
            await tickets.DismissAsync(http.User.UserId(), await users.ScopeAsync(http.User.UserId(), ct), one, other, body.IsDismissed, ct);
            return TypedResults.NoContent();
        }).RequireAuthorization(Authentication.EditorPolicy).WithName("dismissMissingLink");
        api.MapGet("/sync", async (HttpContext http, UserService users, SyncService data, CancellationToken ct) => await data.LatestAsync(await users.ScopeAsync(http.User.UserId(), ct), ct)).WithName("getSync");
        api.MapPut("/relationships/{projectId:long}/{repositoryId:long}", async Task<NoContent> (long projectId, long repositoryId, DecideRelationship body, HttpContext http, UserService users, RelationshipService relationships, CancellationToken ct) =>
        {
            await relationships.DecideAsync(http.User.UserId(), await users.ScopeAsync(http.User.UserId(), ct), projectId, repositoryId, body.Decision, ct);
            return TypedResults.NoContent();
        }).RequireAuthorization(Authentication.EditorPolicy).WithName("decideRelationship");
        api.MapPost("/sync", async Task<NoContent> (bool? full, HttpContext http, SyncService sync, CancellationToken ct) =>
        {
            await sync.StartAsync(http.User.UserId(), full ?? false, ct);
            return TypedResults.NoContent();
        }).RequireAuthorization(Authentication.EditorPolicy).WithName("startSync");

        // Flow figures and the items behind them. Status mapping and rules: Editors, the whole portfolio level only Administrators.
        api.MapGet("/flow", async (long? organisation, long? project, DateOnly? from, DateOnly? to, HttpContext http, UserService users, FlowService flow, CancellationToken ct) =>
            await flow.ReportAsync(await users.ScopeAsync(http.User.UserId(), ct), new FlowFilter(organisation, project, from, to), ct)).WithName("getFlow");
        api.MapGet("/flow/items", async (FlowMetric metric, long? organisation, long? project, DateOnly? from, DateOnly? to, HttpContext http, UserService users, FlowService flow, CancellationToken ct) =>
            await flow.ItemsAsync(await users.ScopeAsync(http.User.UserId(), ct), new FlowFilter(organisation, project, from, to), metric, ct)).WithName("listFlowItems");
        api.MapGet("/sprints", async (long project, HttpContext http, UserService users, SprintService sprints, CancellationToken ct) =>
            await sprints.ReportAsync(await users.ScopeAsync(http.User.UserId(), ct), project, ct)).WithName("getSprints");
        api.MapGet("/changes", async (DateOnly? week, long? organisation, long? project, HttpContext http, UserService users, ChangeService changes, CancellationToken ct) =>
            await changes.WeekAsync(await users.ScopeAsync(http.User.UserId(), ct), week, organisation, project, ct)).WithName("getChanges");
        api.MapGet("/data-quality", async (HttpContext http, UserService users, QualityService quality, CancellationToken ct) =>
            await quality.ReportAsync(await users.ScopeAsync(http.User.UserId(), ct), ct)).WithName("getDataQuality");
        api.MapGet("/statuses", async (long? organisationId, long? projectId, HttpContext http, UserService users, FlowConfigurationService config, CancellationToken ct) =>
            await config.StatusesAsync(await users.ScopeAsync(http.User.UserId(), ct), http.User.IsInRole(nameof(Role.Administrator)), organisationId, projectId, ct)).WithName("listStatuses");
        api.MapPut("/statuses", async (SaveStatuses body, HttpContext http, UserService users, FlowConfigurationService config, CancellationToken ct) =>
            await config.SaveStatusesAsync(http.User.UserId(), await users.ScopeAsync(http.User.UserId(), ct), http.User.IsInRole(nameof(Role.Administrator)), body, ct))
            .RequireAuthorization(Authentication.EditorPolicy).WithName("saveStatuses");
        api.MapPost("/statuses/preview", async (SaveStatuses body, HttpContext http, UserService users, FlowConfigurationService config, CancellationToken ct) =>
            await config.PreviewAsync(await users.ScopeAsync(http.User.UserId(), ct), http.User.IsInRole(nameof(Role.Administrator)), body, ct))
            .RequireAuthorization(Authentication.EditorPolicy).WithName("previewStatuses");
        api.MapGet("/rules", async (HttpContext http, UserService users, FlowConfigurationService config, CancellationToken ct) =>
            await config.RulesAsync(await users.ScopeAsync(http.User.UserId(), ct), ct)).WithName("listRules");
        api.MapPost("/rules", async (NewRule body, HttpContext http, UserService users, FlowConfigurationService config, CancellationToken ct) =>
            await config.AddRuleAsync(http.User.UserId(), await users.ScopeAsync(http.User.UserId(), ct), http.User.IsInRole(nameof(Role.Administrator)), body, ct))
            .RequireAuthorization(Authentication.EditorPolicy).WithName("addRule");
        api.MapDelete("/rules/{id:long}", async (long id, HttpContext http, UserService users, FlowConfigurationService config, CancellationToken ct) =>
            await config.DeleteRuleAsync(http.User.UserId(), await users.ScopeAsync(http.User.UserId(), ct), http.User.IsInRole(nameof(Role.Administrator)), id, ct))
            .RequireAuthorization(Authentication.EditorPolicy).WithName("deleteRule");

        // Repository health: everyone sees the explained score. Roles and weights: Editors, the whole portfolio level only Administrators.
        api.MapGet("/repositories/{id:long}", async (long id, HttpContext http, UserService users, PortfolioQueries queries, CancellationToken ct) =>
            await queries.RepositoryAsync(await users.ScopeAsync(http.User.UserId(), ct), id, ct)).WithName("getRepository");
        api.MapGet("/work-items/{id:long}", async (long id, HttpContext http, UserService users, FlowService flow, CancellationToken ct) =>
            await flow.HistoryAsync(await users.ScopeAsync(http.User.UserId(), ct), id, ct)).WithName("getWorkItem");

        // Personal views and the personal layout of the portfolio page.
        api.MapGet("/views", (HttpContext http, SavedViewService views, CancellationToken ct) => views.ListAsync(http.User.UserId(), ct)).WithName("listViews");
        api.MapPost("/views", (NewView body, HttpContext http, SavedViewService views, CancellationToken ct) => views.AddAsync(http.User.UserId(), body, ct)).WithName("addView");
        api.MapDelete("/views/{id:long}", (long id, HttpContext http, SavedViewService views, CancellationToken ct) => views.DeleteAsync(http.User.UserId(), id, ct)).WithName("deleteView");
        api.MapGet("/layout", (HttpContext http, SavedViewService views, CancellationToken ct) => views.LayoutAsync(http.User.UserId(), ct)).WithName("getLayout");
        api.MapPut("/layout", (DashboardLayout body, HttpContext http, SavedViewService views, CancellationToken ct) => views.SaveLayoutAsync(http.User.UserId(), body, ct)).WithName("saveLayout");

        api.MapGet("/repository-health", async (HttpContext http, UserService users, HealthService health, CancellationToken ct) =>
            await health.ListAsync(await users.ScopeAsync(http.User.UserId(), ct), ct)).WithName("listHealth");
        api.MapPut("/repositories/{id:long}/role", async (long id, SetRepositoryRole body, HttpContext http, UserService users, HealthService health, CancellationToken ct) =>
            await health.SetRoleAsync(http.User.UserId(), await users.ScopeAsync(http.User.UserId(), ct), id, body, ct))
            .RequireAuthorization(Authentication.EditorPolicy).WithName("setRepositoryRole");
        api.MapGet("/repository-health/weights", async (long? organisationId, HttpContext http, UserService users, HealthService health, CancellationToken ct) =>
            await health.RulesAsync(await users.ScopeAsync(http.User.UserId(), ct), http.User.IsInRole(nameof(Role.Administrator)), organisationId, ct)).WithName("listHealthWeights");
        api.MapPut("/repository-health/weights", async (SetHealthWeight body, HttpContext http, UserService users, HealthService health, CancellationToken ct) =>
            await health.SetWeightAsync(http.User.UserId(), await users.ScopeAsync(http.User.UserId(), ct), http.User.IsInRole(nameof(Role.Administrator)), body, ct))
            .RequireAuthorization(Authentication.EditorPolicy).WithName("setHealthWeight");

        api.MapGet("/settings", (long? organisationId, SettingService settings, CancellationToken ct) => settings.ListAsync(organisationId, ct))
            .RequireAuthorization(Authentication.AdministratorPolicy).WithName("listSettings");
        api.MapPut("/settings/{key}", (string key, long? organisationId, SetSetting body, HttpContext http, SettingService settings, CancellationToken ct) =>
            settings.SetAsync(http.User.UserId(), key, organisationId, body.Value, ct))
            .RequireAuthorization(Authentication.AdministratorPolicy).WithName("setSetting");

        var admin = api.MapGroup("/admin").RequireAuthorization(Authentication.AdministratorPolicy);
        admin.MapGet("/organisations", (IPortfolioDb db, CancellationToken ct) => Organisations(db.Organisations, ct)).WithName("listAllOrganisations");
        admin.MapGet("/users", (UserService users, CancellationToken ct) => users.ListAsync(ct)).WithName("listUsers");
        admin.MapGet("/projects", (UserService users, CancellationToken ct) => users.ProjectChoicesAsync(ct)).WithName("listProjectChoices");
        admin.MapPost("/users", (AddUser body, HttpContext http, UserService users, CancellationToken ct) =>
            users.AddAsync(http.User.UserId(), body.Login, body.Role, ct)).WithName("addUser");
        admin.MapPut("/users/{id:long}", (long id, UpdateUser body, HttpContext http, UserService users, CancellationToken ct) =>
            users.UpdateAsync(http.User.UserId(), id, body.Role, body.IsActive, ct)).WithName("updateUser");
        admin.MapPut("/users/{id:long}/access", (long id, SetAccess body, HttpContext http, UserService users, CancellationToken ct) =>
            users.SetAccessAsync(http.User.UserId(), id, body.Access, ct)).WithName("setUserAccess");
        admin.MapGet("/audit", (long? before, long? user, string[]? action, DateTimeOffset? from, DateTimeOffset? until, string? search, AuditQueries audit, CancellationToken ct) =>
            audit.ListAsync(new(before, user, action ?? [], from, until, search), ct)).WithName("listAudit");
        admin.MapGet("/audit/actions", () => AuditQueries.Actions).WithName("listAuditActions");

        admin.MapGet("/github", (OrganisationService organisations, CancellationToken ct) => organisations.ConnectionAsync(ct)).WithName("getGitHubConnection");
        admin.MapPost("/organisations", async Task<NoContent> (ConnectOrganisation body, HttpContext http, OrganisationService organisations, CancellationToken ct) =>
        {
            await organisations.ConnectAsync(http.User.UserId(), body.GitHubId, ct);
            return TypedResults.NoContent();
        }).WithName("connectOrganisation");
        admin.MapPut("/organisations/{id:long}", async Task<NoContent> (long id, UpdateOrganisation body, HttpContext http, OrganisationService organisations, CancellationToken ct) =>
        {
            await organisations.UpdateAsync(http.User.UserId(), id, body.IsConnected, body.CountsInTotals, ct);
            return TypedResults.NoContent();
        }).WithName("updateOrganisation");

        app.MapFallback("/api/{**path}", () => Results.Problem(title: "Not found.", statusCode: 404));
    }

    private static Task<List<OrganisationView>> Organisations(IQueryable<Organisation> source, CancellationToken ct) =>
        source.AsNoTracking().OrderBy(o => o.Login).Select(o => new OrganisationView(o.Id, o.Login, o.LastSuccessfulSync, o.IsConnected, o.CountsInTotals)).ToListAsync(ct);
}
