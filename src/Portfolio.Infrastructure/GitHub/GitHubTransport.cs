using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Portfolio.Application;

namespace Portfolio.Infrastructure.GitHub;

/// <summary>Sends requests: limits how many run at once, retries, and waits when the hourly quota runs low.</summary>
public sealed class GitHubTransport(HttpClient http, IGitHubTokenSource tokens, TimeProvider clock, ILogger<GitHubTransport> logger)
{
    private const int Attempts = 5;
    private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(61);
    private readonly SemaphoreSlim slots = new(16);
    // REST and GraphQL have separate quotas.
    private readonly long[] pausedUntil = new long[2];
    private int requests;
    public int Requests => requests;
    public DateTimeOffset? WaitingUntil
    {
        get
        {
            var until = new DateTimeOffset(Math.Max(Interlocked.Read(ref pausedUntil[0]), Interlocked.Read(ref pausedUntil[1])), TimeSpan.Zero);
            return until > clock.GetUtcNow() ? until : null;
        }
    }

    public async Task<(JsonElement Body, HttpResponseHeaders Headers)> GetAsync(string? organisation, string path, CancellationToken ct) =>
        await SendAsync(0, organisation, path, () => new(HttpMethod.Get, path), ct);

    /// <returns>The data, possibly incomplete, and the errors GitHub reported with it.</returns>
    public async Task<(JsonElement Data, IReadOnlyList<string> Errors)> QueryAsync(string organisation, string query, object variables, string subject, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var (body, _) = await SendAsync(1, organisation, subject, () => new(HttpMethod.Post, "graphql") { Content = JsonContent.Create(new { query, variables }) }, ct);
            var errors = body.TryGetProperty("errors", out var list)
                ? list.EnumerateArray().Select(e => (Type: Text(e, "type"), Message: Text(e, "message") ?? "Unknown error")).Distinct().ToList() : [];
            var hasData = body.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object;
            // GitHub reports its own timeouts as errors without a type; another attempt usually works.
            if (errors.Any(e => e.Type is "RATE_LIMITED" or null) && attempt < Attempts)
            {
                await Task.Delay(errors.Any(e => e.Type == "RATE_LIMITED") ? LimitBackoff(attempt) : Backoff(attempt), clock, ct);
                continue;
            }
            var messages = errors.Select(e => Shorten(e.Message)).ToList();
            return hasData ? (data, messages) : throw new GitHubException(messages.FirstOrDefault() ?? "GitHub returned no data.");
        }
    }

    private async Task<(JsonElement, HttpResponseHeaders)> SendAsync(int quota, string? organisation, string subject, Func<HttpRequestMessage> create, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var pause = new DateTimeOffset(Interlocked.Read(ref pausedUntil[quota]), TimeSpan.Zero) - clock.GetUtcNow();
            if (pause > TimeSpan.Zero) await Task.Delay(pause, clock, ct);
            TimeSpan wait;
            string problem;
            await slots.WaitAsync(ct);
            try
            {
                using var request = create();
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await tokens.GetAsync(organisation, ct));
                Interlocked.Increment(ref requests);
                using var response = await http.SendAsync(request, ct);
                SlowDown(quota, response.Headers);
                if (response.IsSuccessStatusCode) return (await response.Content.ReadFromJsonAsync<JsonElement>(ct), response.Headers);
                var message = await MessageAsync(response, ct);
                problem = $"GitHub answered {(int)response.StatusCode}: {message}";
                var limited = response.StatusCode == HttpStatusCode.TooManyRequests
                    || (response.StatusCode == HttpStatusCode.Forbidden && (response.Headers.RetryAfter is not null || message.Contains("rate limit", StringComparison.OrdinalIgnoreCase)));
                if (!limited && (int)response.StatusCode < 500) throw new GitHubException(problem);
                wait = response.Headers.RetryAfter is { } after ? after.Delta ?? (after.Date - clock.GetUtcNow() ?? TimeSpan.Zero)
                    // The hourly quota is used up: SlowDown has already paused this quota until it resets.
                    : limited && Number(response.Headers, "x-ratelimit-remaining") == 0 ? TimeSpan.Zero
                    : limited ? LimitBackoff(attempt) : Backoff(attempt);
            }
            catch (Exception e) when (e is HttpRequestException or JsonException or IOException || (e is TaskCanceledException && !ct.IsCancellationRequested))
            {
                (problem, wait) = ("GitHub could not be reached or did not answer completely.", Backoff(attempt));
            }
            finally { slots.Release(); }
            if (attempt == Attempts || wait > LongestWait) throw new GitHubException(problem);
            logger.LogWarning("Attempt {Attempt} for {Subject} failed, next in {Seconds} s: {Problem}", attempt, subject, (int)wait.TotalSeconds, problem);
            if (wait > TimeSpan.Zero) await Task.Delay(wait, clock, ct);
        }
    }

    /// <summary>Keeps a tenth of the hourly quota free, because the token's owner also uses it elsewhere.</summary>
    private void SlowDown(int quota, HttpResponseHeaders headers)
    {
        if (Number(headers, "x-ratelimit-remaining") is not { } remaining || Number(headers, "x-ratelimit-limit") is not { } limit || Number(headers, "x-ratelimit-reset") is not { } reset) return;
        if (remaining >= limit / 10) return;
        var until = DateTimeOffset.FromUnixTimeSeconds(reset).AddSeconds(1);
        if (Interlocked.Exchange(ref pausedUntil[quota], until.UtcTicks) < clock.GetUtcNow().UtcTicks) logger.LogWarning("GitHub quota is low ({Remaining} left). Waiting until {Until:u}", remaining, until);
    }

    private static TimeSpan Backoff(int attempt) => TimeSpan.FromSeconds(Math.Pow(2, attempt - 1) + Random.Shared.NextDouble());
    /// <summary>GitHub asks for at least a minute after a secondary rate limit without Retry-After.</summary>
    private static TimeSpan LimitBackoff(int attempt) => TimeSpan.FromMinutes(1) + Backoff(attempt);
    private static long? Number(HttpResponseHeaders headers, string name) =>
        headers.TryGetValues(name, out var values) && long.TryParse(values.First(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;

    private static async Task<string> MessageAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try { return Shorten(Text(await response.Content.ReadFromJsonAsync<JsonElement>(ct), "message") ?? "no explanation"); }
        catch (JsonException) { return "no explanation"; }
    }

    private static string Shorten(string text) => text.Length <= 300 ? text : text[..300] + "...";
    private static string? Text(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
