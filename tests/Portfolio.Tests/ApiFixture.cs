using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Portfolio.Api;
using Portfolio.Application;
using Portfolio.Domain;
using Portfolio.Infrastructure;
using Portfolio.Infrastructure.GitHub;
using Portfolio.Tests;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(PostgresServer))]

namespace Portfolio.Tests;

/// <summary>One PostgreSQL server for the whole run. Every application gets its own database.</summary>
public sealed class PostgresServer : IAsyncLifetime
{
    // Every test class runs its own application with its own connection pool, many at the same time.
    // The standard limit of 100 connections ran out on the smaller build machines of GitHub.
    private readonly PostgreSqlContainer container = new PostgreSqlBuilder("postgres:18-alpine").WithCommand("-c", "max_connections=500").Build();
    public async ValueTask InitializeAsync() => await container.StartAsync();
    public ValueTask DisposeAsync() => container.DisposeAsync();
    /// <summary>Runs a command in the database container, as the backup and restore procedures do. Fails on a non-zero exit code.</summary>
    public async Task<string> ExecAsync(params string[] command)
    {
        var result = await container.ExecAsync(command);
        Assert.True(result.ExitCode == 0, $"{string.Join(' ', command)} failed: {result.Stderr}");
        return result.Stdout;
    }

    public string NewDatabase()
    {
        var connection = new NpgsqlConnectionStringBuilder(container.GetConnectionString()) {
            Database = $"test_{Guid.NewGuid():N}",
            // A finished test should not hold its connections for the standard five minutes.
            MaxPoolSize = 20, ConnectionIdleLifetime = 5, ConnectionPruningInterval = 1,
        };
        // When the tests run in a container themselves. The proxy of Docker Desktop drops connections when many tests start at once.
        if (Environment.GetEnvironmentVariable("TEST_DATABASE_DIRECT") == "1") (connection.Host, connection.Port) = (container.IpAddress, 5432);
        return connection.ConnectionString;
    }
}

/// <summary>Behaves like GitHub for sign-in and user lookup. The sign-in code is the login.</summary>
public sealed class FakeGitHub : HttpMessageHandler
{
    public const string TokenPrefix = "gho_very_secret_";
    public static long IdOf(string login) => login.ToLowerInvariant().Aggregate(7L, (h, c) => h * 31 % 1_000_000_007 + c);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(Respond(request));

    private static HttpResponseMessage Respond(HttpRequestMessage request)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (path == "/login/oauth/access_token")
        {
            var form = QueryHelpers.ParseQuery(request.Content!.ReadAsStringAsync().Result);
            Assert.True(form.ContainsKey("code_verifier"));
            return Json(new { access_token = TokenPrefix + form["code"], token_type = "bearer" });
        }
        if (path == "/user") return User(request.Headers.Authorization!.Parameter![TokenPrefix.Length..]);
        var login = path["/users/".Length..];
        return login switch
        {
            "nobody" => new(HttpStatusCode.NotFound),
            "offline" => throw new HttpRequestException("connection refused"),
            "explode" => throw new InvalidOperationException("internal detail that must stay hidden"),
            _ => User(login),
        };
    }

    private static HttpResponseMessage User(string login) => Json(new { id = IdOf(login), login, type = "User" });
    private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
}

public sealed class LogCapture : ILoggerProvider, ILogger
{
    public ConcurrentQueue<string> Lines { get; } = new();
    public ILogger CreateLogger(string categoryName) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> format) => Lines.Enqueue(format(state, exception) + exception);
    public void Dispose() { }
}

public sealed class App(string connection) : WebApplicationFactory<Program>
{
    public const string Admin = "first-admin";
    public const string ClientSecret = "oauth-client-secret-value";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    public LogCapture Logs { get; } = new();
    public bool VerboseLogs { get; init; }
    /// <summary>Off by default, so that tests decide when runs start.</summary>
    public bool AutomaticSync { get; init; }
    public FakePortfolio Portfolio { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("ConnectionStrings:Portfolio", connection);
        builder.UseSetting("App:PublicUrl", "http://localhost:5080");
        builder.UseSetting("App:FirstAdministrator", Admin);
        builder.UseSetting("GitHub:ClientId", "client");
        builder.UseSetting("GitHub:ClientSecret", ClientSecret);
        builder.UseSetting("GitHub:Token", FakePortfolio.Token);
        builder.UseSetting("Sync:Automatic", AutomaticSync ? "true" : "false");
        if (VerboseLogs) foreach (var category in new[] { "Default", "Microsoft.AspNetCore", "Microsoft.EntityFrameworkCore", "System.Net.Http" }) builder.UseSetting($"Logging:LogLevel:{category}", "Trace");
        builder.ConfigureLogging(l => l.ClearProviders().AddProvider(Logs));
        builder.ConfigureServices(s =>
        {
            s.Configure<OAuthOptions>(Authentication.GitHub, o => o.BackchannelHttpHandler = new FakeGitHub());
            s.AddHttpClient(nameof(IGitHubUserLookup)).ConfigurePrimaryHttpMessageHandler(() => new FakeGitHub());
            s.AddHttpClient(nameof(GitHubTransport)).ConfigurePrimaryHttpMessageHandler(() => Portfolio);
        });
    }

    public HttpClient Anonymous() => CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new("http://localhost:5080") });

    /// <summary>Walks through the real sign-in flow and returns where the browser ends up.</summary>
    public static async Task<string> SignInAsync(HttpClient client, string login)
    {
        var challenge = await client.GetAsync("/auth/login");
        var state = QueryHelpers.ParseQuery(challenge.Headers.Location!.Query)["state"].ToString();
        var callback = await client.GetAsync($"/auth/callback?code={login}&state={Uri.EscapeDataString(state)}");
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        await UseCsrfAsync(client);
        return callback.Headers.Location!.OriginalString;
    }

    public static async Task UseCsrfAsync(HttpClient client)
    {
        var session = await client.GetFromJsonAsync<SessionView>("/api/session", Json);
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", session!.CsrfToken);
    }

    public async Task<HttpClient> AdministratorAsync() => await AsAsync(Admin);

    public async Task<HttpClient> AsAsync(string login)
    {
        var client = Anonymous();
        Assert.Equal("/", await SignInAsync(client, login));
        return client;
    }

    public async Task<(UserView User, HttpClient Client)> UserAsync(HttpClient admin, string login, Role role)
    {
        var response = await admin.PostAsJsonAsync("/api/admin/users", new AddUser(login, role), Json);
        response.EnsureSuccessStatusCode();
        return ((await response.Content.ReadFromJsonAsync<UserView>(Json))!, await AsAsync(login));
    }

    public async Task<long> OrganisationAsync(string login)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PortfolioDb>();
        var organisation = new Organisation { GitHubId = "O_" + login, Login = login };
        db.Organisations.Add(organisation);
        await db.SaveChangesAsync();
        return organisation.Id;
    }
}
