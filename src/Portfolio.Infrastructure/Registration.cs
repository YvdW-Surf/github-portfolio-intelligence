using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Portfolio.Application;
using Portfolio.Infrastructure.GitHub;

namespace Portfolio.Infrastructure;

internal sealed class DbFactory(IDbContextFactory<PortfolioDb> factory) : IPortfolioDbFactory
{
    public IPortfolioDb Create() => factory.CreateDbContext();
}

public static class Registration
{
    public static IServiceCollection AddPortfolio(this IServiceCollection services, string connection, Uri gitHubApi, string? gitHubToken, bool automaticSync = true)
    {
        services.AddDbContextFactory<PortfolioDb>(o => PortfolioDb.Configure(o, connection));
        services.AddSingleton<IPortfolioDbFactory, DbFactory>();
        services.AddScoped<IPortfolioDb>(p => p.GetRequiredService<PortfolioDb>());
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<UserService>();
        services.AddScoped<SettingService>();
        services.AddHttpClient<IGitHubUserLookup, GitHubUserLookup>(c =>
        {
            c.BaseAddress = gitHubApi;
            c.Timeout = TimeSpan.FromSeconds(10);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("github-flow-portfolio");
            c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        });
        services.AddSingleton<IGitHubTokenSource>(new PersonalToken(gitHubToken));
        services.AddHttpClient(nameof(GitHubTransport), c =>
        {
            c.BaseAddress = gitHubApi;
            c.Timeout = TimeSpan.FromSeconds(60);
            c.DefaultRequestHeaders.UserAgent.ParseAdd("github-flow-portfolio");
            c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            c.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        });
        // One transport for the whole application, because the request limits apply to the token.
        services.AddSingleton(p => new GitHubTransport(p.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(GitHubTransport)),
            p.GetRequiredService<IGitHubTokenSource>(), p.GetRequiredService<TimeProvider>(), p.GetRequiredService<ILogger<GitHubTransport>>()));
        services.AddSingleton<IGitHubReader, GitHubReader>();
        services.AddSingleton<Discovery>();
        services.AddSingleton(new SyncOptions(automaticSync));
        services.AddSingleton<SyncWorker>();
        services.AddSingleton<ISyncSignal>(p => p.GetRequiredService<SyncWorker>());
        services.AddHostedService(p => p.GetRequiredService<SyncWorker>());
        services.AddScoped<SyncService>();
        services.AddScoped<OrganisationService>();
        services.AddScoped<RelationshipService>();
        services.AddScoped<TicketService>();
        services.AddScoped<PortfolioQueries>();
        services.AddScoped<AuditQueries>();
        services.AddScoped<SprintService>();
        services.AddScoped<ChangeService>();
        services.AddScoped<QualityService>();
        services.AddScoped<FlowService>();
        services.AddScoped<FlowConfigurationService>();
        services.AddScoped<HealthService>();
        services.AddScoped<SavedViewService>();
        return services;
    }

    /// <summary>EF Core takes a database lock, so two instances starting together do not collide.</summary>
    public static async Task MigrateAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PortfolioDb>().Database.MigrateAsync();
    }
}
