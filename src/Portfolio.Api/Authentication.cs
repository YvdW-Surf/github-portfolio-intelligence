using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Portfolio.Application;
using Portfolio.Domain;

namespace Portfolio.Api;

public static class Authentication
{
    public const string GitHub = "GitHub";
    public const string EditorPolicy = "Editor";
    public const string AdministratorPolicy = "Administrator";
    private static readonly TimeSpan SessionLength = TimeSpan.FromHours(12);

    public static void AddSignIn(this IServiceCollection services, AppOptions app, GitHubOptions gitHub)
    {
        var secure = app.ParsePublicUrl().Scheme == "https" ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
        var authentication = services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
        {
            o.Cookie.Name = "portfolio.session";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.Cookie.SecurePolicy = secure;
            o.ExpireTimeSpan = SessionLength;
            o.SlidingExpiration = true;
            o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
            o.Events.OnValidatePrincipal = RefreshAsync;
        });
        if (gitHub.SignInConfigured)
            authentication.AddOAuth(GitHub, o =>
            {
                o.ClientId = gitHub.ClientId;
                o.ClientSecret = gitHub.ClientSecret;
                o.AuthorizationEndpoint = new Uri(new Uri(gitHub.WebUrl), "login/oauth/authorize").ToString();
                o.TokenEndpoint = new Uri(new Uri(gitHub.TokenUrl ?? gitHub.WebUrl), "login/oauth/access_token").ToString();
                o.UserInformationEndpoint = new Uri(new Uri(gitHub.ApiUrl), "user").ToString();
                o.CallbackPath = "/auth/callback";
                o.UsePkce = true;
                o.SaveTokens = false; // The token only proves who the user is and is dropped after sign-in.
                o.CorrelationCookie.SameSite = SameSiteMode.Lax;
                o.CorrelationCookie.SecurePolicy = secure;
                o.Events.OnCreatingTicket = ReadIdentityAsync;
                o.Events.OnTicketReceived = c => AdmitAsync(c, app.FirstAdministrator);
                o.Events.OnRemoteFailure = c =>
                {
                    c.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("SignIn").LogWarning("GitHub sign-in failed: {Reason}", c.Failure?.GetType().Name);
                    c.Response.Redirect("/?signin=failed");
                    c.HandleResponse();
                    return Task.CompletedTask;
                };
            });
        services.AddAuthorizationBuilder()
            .AddPolicy(EditorPolicy, p => p.RequireRole(nameof(Role.Editor), nameof(Role.Administrator)))
            .AddPolicy(AdministratorPolicy, p => p.RequireRole(nameof(Role.Administrator)));
        services.AddAntiforgery(o =>
        {
            o.HeaderName = "X-CSRF-TOKEN";
            o.Cookie.Name = "portfolio.csrf";
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = secure;
        });
    }

    public static long UserId(this ClaimsPrincipal user) => long.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private static ClaimsPrincipal Principal(AppUser user) => new(new ClaimsIdentity(
        [new(ClaimTypes.NameIdentifier, user.Id.ToString()), new(ClaimTypes.Name, user.Login), new(ClaimTypes.Role, user.Role.ToString())],
        CookieAuthenticationDefaults.AuthenticationScheme));

    private static async Task ReadIdentityAsync(Microsoft.AspNetCore.Authentication.OAuth.OAuthCreatingTicketContext context)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, context.Options.UserInformationEndpoint);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", context.AccessToken);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await context.Backchannel.SendAsync(request, context.HttpContext.RequestAborted);
        response.EnsureSuccessStatusCode();
        using var user = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(context.HttpContext.RequestAborted));
        context.Identity!.AddClaim(new(ClaimTypes.NameIdentifier, user.RootElement.GetProperty("id").GetInt64().ToString()));
        context.Identity.AddClaim(new(ClaimTypes.Name, user.RootElement.GetProperty("login").GetString()!));
    }

    /// <summary>Replaces the GitHub identity by the application user, or refuses people without access.</summary>
    private static async Task AdmitAsync(TicketReceivedContext context, string? firstAdministrator)
    {
        var identity = new GitHubIdentity(context.Principal!.UserId(), context.Principal!.Identity!.Name!);
        var users = context.HttpContext.RequestServices.GetRequiredService<UserService>();
        if (await users.SignInAsync(identity, firstAdministrator, context.HttpContext.RequestAborted) is { } user)
        {
            context.Principal = Principal(user);
            return;
        }
        context.Response.Redirect("/?signin=denied");
        context.HandleResponse();
    }

    /// <summary>Runs on every request, so a changed role or removed access works immediately.</summary>
    private static async Task RefreshAsync(CookieValidatePrincipalContext context)
    {
        var db = context.HttpContext.RequestServices.GetRequiredService<IPortfolioDb>();
        var id = context.Principal!.UserId();
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id && u.IsActive, context.HttpContext.RequestAborted);
        if (user is not null) { context.ReplacePrincipal(Principal(user)); return; }
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }
}
