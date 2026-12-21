using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Portfolio.Api;
using Portfolio.Infrastructure;

// Used by the container health check: the runtime image has no curl.
if (args is ["--health"])
{
    using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    try { return (await probe.GetAsync("http://localhost:8080/health/ready")).IsSuccessStatusCode ? 0 : 1; }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return 1; }
}

var builder = WebApplication.CreateBuilder(args);
// Docker secrets: the file name is the setting name, for example GitHub__ClientSecret.
builder.Configuration.AddKeyPerFile("/run/secrets", optional: true);
var appOptions = builder.Configuration.GetSection("App").Get<AppOptions>() ?? new();
var gitHub = builder.Configuration.GetSection("GitHub").Get<GitHubOptions>() ?? new();
var publicUrl = appOptions.ParsePublicUrl();
var connection = builder.Configuration.GetConnectionString("Portfolio") ?? throw new InvalidOperationException("ConnectionStrings:Portfolio is required.");

builder.WebHost.ConfigureKestrel(o => o.AddServerHeader = false);
builder.Services.AddPortfolio(connection, new Uri(gitHub.ApiUrl), gitHub.Token, builder.Configuration.GetValue("Sync:Automatic", true));
builder.Services.AddSignIn(appOptions, gitHub);
var keys = builder.Services.AddDataProtection().SetApplicationName("portfolio");
if (!string.IsNullOrEmpty(appOptions.KeyPath)) keys.PersistKeysToFileSystem(new DirectoryInfo(appOptions.KeyPath));
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = c => c.ProblemDetails.Extensions["reference"] = c.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<ErrorHandler>();
builder.Services.AddHealthChecks().AddDbContextCheck<PortfolioDb>(tags: ["ready"]);
builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
    o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
    o.SerializerOptions.RespectNullableAnnotations = true;
    o.SerializerOptions.RespectRequiredConstructorParameters = true;
});

var app = builder.Build();

// The configured address wins over request headers, so a forged Host header cannot influence sign-in links.
app.Use((context, next) =>
{
    context.Request.Scheme = publicUrl.Scheme;
    context.Request.Host = publicUrl.IsDefaultPort ? new(publicUrl.Host) : new(publicUrl.Host, publicUrl.Port);
    var headers = context.Response.Headers;
    // Mantine adds style elements at runtime, which requires inline styles. Scripts stay strict.
    headers.ContentSecurityPolicy = "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
    headers.XContentTypeOptions = "nosniff";
    headers["Referrer-Policy"] = "same-origin";
    if (publicUrl.Scheme == "https") headers.StrictTransportSecurity = "max-age=31536000";
    // Answers can hold private data. They must not stay in the browser's cache, for example on a shared computer.
    if (context.Request.Path.StartsWithSegments("/api")) headers.CacheControl = "no-store";
    return next(context);
});
app.UseExceptionHandler();
app.UseStatusCodePages();
// Before authentication, because checking a session needs the database.
app.UseHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.UseHealthChecks("/health/ready", new HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") });
// The page itself is always checked for a new version; its assets have unique names and never change.
var files = new StaticFileOptions
{
    OnPrepareResponse = c => c.Context.Response.Headers.CacheControl =
        c.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache",
};
app.UseDefaultFiles();
app.UseStaticFiles(files);
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api") && !HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context);
    await next(context);
});

app.MapOpenApi().RequireAuthorization();
app.MapPortfolio(gitHub);
app.MapFallbackToFile("index.html", files);

await app.Services.MigrateAsync();
await app.RunAsync();
return 0;

public partial class Program;
