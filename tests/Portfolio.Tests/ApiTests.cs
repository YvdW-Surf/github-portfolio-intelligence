using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Portfolio.Api;
using Portfolio.Application;
using Portfolio.Domain;
using Portfolio.Infrastructure;

namespace Portfolio.Tests;

public abstract class ApiTest : IAsyncLifetime
{
    private readonly PostgresServer postgres;
    protected readonly App app;
    private readonly string database;
    /// <summary>Whether the application starts runs by itself. Off, so that tests decide when runs happen.</summary>
    protected virtual bool AutomaticSync => false;

    protected ApiTest(PostgresServer postgres)
    {
        this.postgres = postgres;
        var connection = postgres.NewDatabase();
        database = new Npgsql.NpgsqlConnectionStringBuilder(connection).Database!;
        app = new(connection) { AutomaticSync = AutomaticSync };
    }

    /// <summary>Runs a PostgreSQL tool, such as pg_dump, against this test's database inside the database container.</summary>
    protected Task<string> DatabaseToolAsync(string tool, params string[] arguments) => postgres.ExecAsync([tool, "-U", "postgres", "-d", database, .. arguments]);

    protected App NewApp(bool verboseLogs) => new(postgres.NewDatabase()) { VerboseLogs = verboseLogs };
    protected async Task DropDatabaseAsync()
    {
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PortfolioDb>().Database.EnsureDeletedAsync(Ct);
    }
    protected static CancellationToken Ct => TestContext.Current.CancellationToken;
    public ValueTask InitializeAsync() => ValueTask.CompletedTask;
    public ValueTask DisposeAsync() => app.DisposeAsync();

    protected static Task<HttpResponseMessage> Put<T>(HttpClient c, string url, T body) => c.PutAsJsonAsync(url, body, App.Json, Ct);
    protected static Task<HttpResponseMessage> Post<T>(HttpClient c, string url, T body) => c.PostAsJsonAsync(url, body, App.Json, Ct);
    protected static async Task<T> Get<T>(HttpClient c, string url) => (await c.GetFromJsonAsync<T>(url, App.Json, Ct))!;
    protected static async Task<string> Title(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("title").GetString()!;
}

public sealed class SignInTests(PostgresServer postgres) : ApiTest(postgres)
{
    [Fact]
    public async Task First_administrator_is_created_once_and_strangers_are_refused()
    {
        var stranger = app.Anonymous();
        Assert.Equal("/?signin=denied", await App.SignInAsync(stranger, "stranger"));
        Assert.Null((await Get<SessionView>(stranger, "/api/session")).User);

        var admin = await app.AdministratorAsync();
        Assert.Equal(Role.Administrator, (await Get<SessionView>(admin, "/api/session")).User!.Role);
        Assert.Single(await Get<List<UserView>>(admin, "/api/admin/users"));
        Assert.Contains(await Get<List<AuditView>>(admin, "/api/admin/audit"), a => a is { Action: "user.bootstrap", User: null });
    }

    [Fact]
    public async Task Forged_sign_in_callback_is_refused()
    {
        var client = app.Anonymous();
        var response = await client.GetAsync($"/auth/callback?code={App.Admin}&state=forged", Ct);
        Assert.Equal("/?signin=failed", response.Headers.Location!.OriginalString);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/organisations", Ct)).StatusCode);
    }

    [Fact]
    public async Task Sign_in_address_ignores_the_host_header()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/auth/login");
        request.Headers.Host = "evil.example";
        var location = (await app.Anonymous().SendAsync(request, Ct)).Headers.Location!.ToString();
        Assert.Contains(Uri.EscapeDataString("http://localhost:5080/auth/callback"), location);
        Assert.DoesNotContain("evil", location);
        Assert.Contains("scope=&", location + "&");
    }

    [Fact]
    public async Task Session_cookie_is_not_readable_by_scripts()
    {
        var client = app.Anonymous();
        var challenge = await client.GetAsync("/auth/login", Ct);
        var state = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(challenge.Headers.Location!.Query)["state"].ToString();
        var callback = await client.GetAsync($"/auth/callback?code={App.Admin}&state={Uri.EscapeDataString(state)}", Ct);
        var cookie = Assert.Single(callback.Headers.GetValues("Set-Cookie"), c => c.StartsWith("portfolio.session="));
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=lax", cookie);
    }

    [Fact]
    public async Task Ending_the_session_signs_out()
    {
        var client = await app.AdministratorAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/session/end", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/organisations", Ct)).StatusCode);
    }
}

public sealed class RoleTests(PostgresServer postgres) : ApiTest(postgres)
{
    // These look at every registered endpoint, so new ones are covered automatically.

    private IEnumerable<(HttpRequestMessage Request, IReadOnlyList<string> Policies)> ApiEndpoints() =>
        app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api") && !e.RoutePattern.RawText.Contains("**") && e.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .Select(e => (
                new HttpRequestMessage(new(e.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods[0]),
                    string.Join('/', e.RoutePattern.PathSegments.Select(s => s.Parts[0] is RoutePatternLiteralPart l ? l.Content : "1")).Insert(0, "/")) { Content = e.Metadata.GetMetadata<IAcceptsMetadata>() is null ? null : new StringContent("{}", System.Text.Encoding.UTF8, "application/json") },
                (IReadOnlyList<string>)[.. e.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy).OfType<string>()]));

    [Fact]
    public async Task Every_endpoint_needs_a_session()
    {
        var client = app.Anonymous();
        await App.UseCsrfAsync(client);
        var endpoints = ApiEndpoints().ToList();
        Assert.True(endpoints.Count >= 10);
        foreach (var (request, _) in endpoints)
            Assert.True((await client.SendAsync(request, Ct)).StatusCode == HttpStatusCode.Unauthorized, $"{request.Method} {request.RequestUri}");
    }

    [Theory]
    [InlineData(Role.Viewer)]
    [InlineData(Role.Editor)]
    public async Task Roles_limit_every_endpoint(Role role)
    {
        var (_, client) = await app.UserAsync(await app.AdministratorAsync(), "colleague", role);
        var allowed = role == Role.Editor ? [Authentication.EditorPolicy] : Array.Empty<string>();
        foreach (var (request, policies) in ApiEndpoints().Where(e => e.Policies.Any()))
        {
            var forbidden = (await client.SendAsync(request, Ct)).StatusCode == HttpStatusCode.Forbidden;
            Assert.True(forbidden == policies.Except(allowed).Any(), $"{request.Method} {request.RequestUri}");
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/admin/users", Ct)).StatusCode);
    }

    [Fact]
    public async Task Changes_need_an_anti_forgery_token()
    {
        var admin = await app.AdministratorAsync();
        admin.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        Assert.Equal(HttpStatusCode.BadRequest, (await Post(admin, "/api/admin/users", new AddUser("someone", Role.Viewer))).StatusCode);
        await App.UseCsrfAsync(admin);
        Assert.Single(await Get<List<UserView>>(admin, "/api/admin/users"));
    }
}

public sealed class UserTests(PostgresServer postgres) : ApiTest(postgres)
{
    [Fact]
    public async Task Removing_access_ends_a_running_session()
    {
        var admin = await app.AdministratorAsync();
        var (user, client) = await app.UserAsync(admin, "leaver", Role.Viewer);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/organisations", Ct)).StatusCode);
        await Put(admin, $"/api/admin/users/{user.Id}", new UpdateUser(Role.Viewer, false));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/organisations", Ct)).StatusCode);
        Assert.Equal("/?signin=denied", await App.SignInAsync(app.Anonymous(), "leaver"));
    }

    [Fact]
    public async Task Role_change_applies_to_a_running_session()
    {
        var admin = await app.AdministratorAsync();
        var (user, client) = await app.UserAsync(admin, "promoted", Role.Viewer);
        await Put(admin, $"/api/admin/users/{user.Id}", new UpdateUser(Role.Administrator, true));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/admin/users", Ct)).StatusCode);
    }

    [Fact]
    public async Task One_administrator_always_remains_even_with_simultaneous_changes()
    {
        var admin = await app.AdministratorAsync();
        var me = (await Get<SessionView>(admin, "/api/session")).User!;
        Assert.Equal(HttpStatusCode.Conflict, (await Put(admin, $"/api/admin/users/{me.Id}", new UpdateUser(Role.Viewer, true))).StatusCode);

        var (second, secondClient) = await app.UserAsync(admin, "second-admin", Role.Administrator);
        var results = await Task.WhenAll(
            Put(admin, $"/api/admin/users/{second.Id}", new UpdateUser(Role.Administrator, false)),
            Put(secondClient, $"/api/admin/users/{me.Id}", new UpdateUser(Role.Administrator, false)));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("nobody", HttpStatusCode.BadRequest)]
    [InlineData("offline", HttpStatusCode.ServiceUnavailable)]
    [InlineData("../admin", HttpStatusCode.BadRequest)]
    [InlineData(App.Admin, HttpStatusCode.Conflict)]
    public async Task Adding_a_user_reports_problems(string login, HttpStatusCode expected) =>
        Assert.Equal(expected, (await Post(await app.AdministratorAsync(), "/api/admin/users", new AddUser(login, Role.Viewer))).StatusCode);

    [Fact]
    public async Task Incomplete_or_unknown_input_is_refused()
    {
        var admin = await app.AdministratorAsync();
        foreach (var body in new[] { """{"login":"x"}""", """{"login":null,"role":"Viewer"}""", """{"login":"x","role":"Owner"}""", """{"login":"x","role":2}""", "{" })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync("/api/admin/users", new StringContent(body, System.Text.Encoding.UTF8, "application/json"), Ct)).StatusCode);
    }
}

public sealed class OrganisationAccessTests(PostgresServer postgres) : ApiTest(postgres)
{
    [Fact]
    public async Task Users_see_only_organisations_granted_to_them_administrators_included()
    {
        var admin = await app.AdministratorAsync();
        var (user, client) = await app.UserAsync(admin, "viewer", Role.Viewer);
        long one = await app.OrganisationAsync("one"), two = await app.OrganisationAsync("two");
        Assert.Empty(await Get<List<OrganisationView>>(client, "/api/organisations"));
        Assert.Empty(await Get<List<OrganisationView>>(admin, "/api/organisations"));
        Assert.Equal(2, (await Get<List<OrganisationView>>(admin, "/api/admin/organisations")).Count);

        (await Put(admin, $"/api/admin/users/{user.Id}/access", new SetAccess([new(one, true), new(two, false)]))).EnsureSuccessStatusCode();
        (await Put(admin, $"/api/admin/users/{user.Id}/access", new SetAccess([new(one, false)]))).EnsureSuccessStatusCode();
        Assert.Equal("one", Assert.Single(await Get<List<OrganisationView>>(client, "/api/organisations")).Login);
        Assert.Equal([new AccessGrant(one, false)], (await Get<List<UserView>>(admin, "/api/admin/users")).Single(u => u.Login == "viewer").Access);

        Assert.Equal(HttpStatusCode.BadRequest, (await Put(admin, $"/api/admin/users/{user.Id}/access", new SetAccess([new(999, false)]))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(admin, $"/api/admin/users/{user.Id}/access", new SetAccess([new(one, false), new(one, true)]))).StatusCode);
    }
}

public sealed class SettingTests(PostgresServer postgres) : ApiTest(postgres)
{
    [Fact]
    public async Task Settings_inherit_can_be_overridden_and_restored()
    {
        var admin = await app.AdministratorAsync();
        var organisation = await app.OrganisationAsync("one");
        string global = $"/api/settings/{SettingCatalogue.StaleCriticalMonths}", own = $"{global}?organisationId={organisation}";
        async Task<SettingView> Own() => (await Get<List<SettingView>>(admin, $"/api/settings?organisationId={organisation}")).Single(s => s.Key == SettingCatalogue.StaleCriticalMonths);

        Assert.Equal(("7", false), ((await Own()).Value, (await Own()).IsOverridden));
        (await Put(admin, own, new SetSetting("12"))).EnsureSuccessStatusCode();
        (await Put(admin, global, new SetSetting("9"))).EnsureSuccessStatusCode();
        Assert.Equal(("12", "9", true), ((await Own()).Value, (await Own()).Inherited, (await Own()).IsOverridden));
        (await Put(admin, own, new SetSetting(null))).EnsureSuccessStatusCode();
        Assert.Equal(("9", false), ((await Own()).Value, (await Own()).IsOverridden));

        var audit = await Get<List<AuditView>>(admin, "/api/admin/audit");
        Assert.Contains(audit, a => a is { Action: "setting.update", OldValue: "\"12\"", NewValue: null, User: App.Admin } && a.Subject.Contains("(one)"));
    }

    [Fact]
    public async Task Audit_filters_search_the_whole_log_and_work_together()
    {
        var admin = await app.AdministratorAsync();
        // The change to find is older than the first page.
        (await Put(admin, $"/api/settings/{SettingCatalogue.StaleCriticalMonths}", new SetSetting("11"))).EnsureSuccessStatusCode();
        for (var i = 0; i < AuditQueries.PageSize + 5; i++)
            (await Put(admin, $"/api/settings/{SettingCatalogue.StaleWarningMonths}", new SetSetting((i % 2 + 3).ToString()))).EnsureSuccessStatusCode();
        Task<List<AuditView>> Find(string query) => Get<List<AuditView>>(admin, $"/api/admin/audit?{query}");

        Assert.DoesNotContain(await Find(""), a => a.Subject == SettingCatalogue.StaleCriticalMonths);
        // The label on the page, the subject and the new value: every word must match, in any part of the entry.
        var found = Assert.Single(await Find($"search=setting%20CHANGED%20{SettingCatalogue.StaleCriticalMonths}%2011"));
        Assert.Equal("\"11\"", found.NewValue);
        Assert.Empty(await Find($"search={SettingCatalogue.StaleCriticalMonths}&action=user.add"));
        Assert.All(await Find("user=0"), a => Assert.Null(a.User));
        Assert.Contains(await Find("user=0&action=user.bootstrap&action=user.add"), a => a.Action == "user.bootstrap");
        Assert.Empty(await Find($"until={Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(-1).ToString("O"))}"));
        Assert.Single(await Find($"search={SettingCatalogue.StaleCriticalMonths}&from={Uri.EscapeDataString(DateTimeOffset.Now.AddHours(-1).ToOffset(TimeSpan.FromHours(2)).ToString("O"))}"));

        // The next page continues under the same filters.
        var first = await Find("action=setting.update");
        var next = await Find($"action=setting.update&before={first[^1].Id}");
        Assert.Equal((AuditQueries.PageSize, 6), (first.Count, next.Count));
    }

    [Fact]
    public async Task Conflicting_thresholds_are_refused_and_nothing_is_saved()
    {
        var admin = await app.AdministratorAsync();
        var organisation = await app.OrganisationAsync("one");
        (await Put(admin, $"/api/settings/{SettingCatalogue.StaleCriticalMonths}?organisationId={organisation}", new SetSetting("6"))).EnsureSuccessStatusCode();
        var response = await Put(admin, $"/api/settings/{SettingCatalogue.StaleWarningMonths}", new SetSetting("7"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("5", (await Get<List<SettingView>>(admin, "/api/settings")).Single(s => s.Key == SettingCatalogue.StaleWarningMonths).Value);
        Assert.DoesNotContain(await Get<List<AuditView>>(admin, "/api/admin/audit"), a => a.Subject == SettingCatalogue.StaleWarningMonths);
    }

    [Theory]
    [InlineData("unknown.key", "1", HttpStatusCode.NotFound)]
    [InlineData(SettingCatalogue.TimeZone, "Mars/Base", HttpStatusCode.BadRequest)]
    public async Task Invalid_settings_are_refused(string key, string value, HttpStatusCode expected) =>
        Assert.Equal(expected, (await Put(await app.AdministratorAsync(), $"/api/settings/{key}", new SetSetting(value))).StatusCode);
}

public sealed class OperationsTests(PostgresServer postgres) : ApiTest(postgres)
{
    [Fact]
    public async Task Unexpected_errors_show_only_a_reference()
    {
        var response = await Post(await app.AdministratorAsync(), "/api/admin/users", new AddUser("explode", Role.Viewer));
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("internal detail", body);
        Assert.Contains("reference", body);
        Assert.Contains(app.Logs.Lines, l => l.Contains("internal detail"));
    }

    [Fact]
    public async Task Secrets_never_reach_the_log_even_with_detailed_logging()
    {
        await using var verbose = NewApp(verboseLogs: true);
        await verbose.AdministratorAsync();
        Assert.NotEmpty(verbose.Logs.Lines);
        Assert.DoesNotContain(verbose.Logs.Lines, l => l.Contains(FakeGitHub.TokenPrefix) || l.Contains(App.ClientSecret));
    }

    [Fact]
    public async Task Health_and_unknown_addresses()
    {
        var client = app.Anonymous();
        Assert.Equal("Healthy", await client.GetStringAsync("/health/live", Ct));
        var ready = await client.GetAsync("/health/ready", Ct);
        Assert.Equal("Healthy", await ready.Content.ReadAsStringAsync(Ct));
        Assert.Contains("frame-ancestors 'none'", ready.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("Not found.", await Title(await client.GetAsync("/api/nothing", Ct)));
        var admin = await app.AdministratorAsync();
        Assert.Equal("no-store", (await admin.GetAsync("/api/repositories", Ct)).Headers.CacheControl!.ToString());
    }

    [Fact]
    public async Task Process_stays_alive_for_signed_in_users_when_the_database_is_gone()
    {
        var admin = await app.AdministratorAsync();
        await DropDatabaseAsync();
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/health/live", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await admin.GetAsync("/health/ready", Ct)).StatusCode);
    }

    /// <summary>The frontend types come from this file. Set UPDATE_CONTRACT=1 to write it after changing the API.</summary>
    [Fact]
    public async Task Api_contract_file_is_current()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        var path = Environment.GetEnvironmentVariable("CONTRACT_PATH");
        while (path is null && root is not null) { if (File.Exists(Path.Combine(root.FullName, "Portfolio.slnx"))) path = Path.Combine(root.FullName, "web", "openapi.json"); root = root.Parent; }
        var actual = (await (await app.AdministratorAsync()).GetStringAsync("/openapi/v1.json", Ct)).ReplaceLineEndings("\n") + "\n";
        if (Environment.GetEnvironmentVariable("UPDATE_CONTRACT") == "1") await File.WriteAllTextAsync(path!, actual, Ct);
        Assert.Equal((await File.ReadAllTextAsync(path!, Ct)).ReplaceLineEndings("\n"), actual);
    }
}
