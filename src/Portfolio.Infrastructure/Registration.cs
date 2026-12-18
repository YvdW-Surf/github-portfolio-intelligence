using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Portfolio.Application;

namespace Portfolio.Infrastructure;

public static class Registration
{
    public static IServiceCollection AddPortfolio(this IServiceCollection services, string connection, Uri gitHubApi)
    {
        services.AddDbContext<PortfolioDb>(o => PortfolioDb.Configure(o, connection));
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
        return services;
    }

    /// <summary>EF Core takes a database lock, so two instances starting together do not collide.</summary>
    public static async Task MigrateAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PortfolioDb>().Database.MigrateAsync();
    }
}
