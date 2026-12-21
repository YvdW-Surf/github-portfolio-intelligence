using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Portfolio.Application;
using Portfolio.Domain;
using Portfolio.Infrastructure.GitHub;

namespace Portfolio.Tests;

public sealed class TransportTests
{
    /// <summary>Waiting takes no time, but is remembered.</summary>
    private sealed class FastClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        public List<TimeSpan> Waits { get; } = [];
        public override DateTimeOffset GetUtcNow() => now;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Waits.Add(dueTime);
            now += dueTime;
            return TimeProvider.System.CreateTimer(callback, state, TimeSpan.FromMilliseconds(1), Timeout.InfiniteTimeSpan);
        }
    }

    private sealed class Replies(params Func<HttpResponseMessage>[] replies) : HttpMessageHandler
    {
        public int Sent { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(replies[Math.Min(Sent++, replies.Length - 1)]());
    }

    private readonly FastClock clock = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private GitHubTransport Transport(Replies replies) =>
        new(new HttpClient(replies) { BaseAddress = new("https://api.github.test/") }, new PersonalToken("ghp_secret"), clock, NullLogger<GitHubTransport>.Instance);
    private static Func<HttpResponseMessage> Reply(HttpStatusCode status, object body, params (string, string)[] headers) => () =>
    {
        var r = new HttpResponseMessage(status) { Content = JsonContent.Create(body) };
        foreach (var (name, value) in headers) r.Headers.Add(name, value);
        return r;
    };
    private static readonly Func<HttpResponseMessage> Good = Reply(HttpStatusCode.OK, new { data = new { ok = true } });

    [Fact]
    public async Task Temporary_failures_are_retried_with_longer_waits()
    {
        var replies = new Replies(() => throw new HttpRequestException("refused"), Reply(HttpStatusCode.BadGateway, new { }), Good);
        await Transport(replies).GetAsync(null, "user", Ct);
        Assert.Equal(3, replies.Sent);
        Assert.True(clock.Waits[0] >= TimeSpan.FromSeconds(1) && clock.Waits[1] >= TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task Retry_after_is_respected()
    {
        await Transport(new(Reply(HttpStatusCode.Forbidden, new { message = "You have exceeded a secondary rate limit" }, ("Retry-After", "90")), Good)).GetAsync(null, "user", Ct);
        Assert.Equal(TimeSpan.FromSeconds(90), Assert.Single(clock.Waits));
    }

    [Fact]
    public async Task Secondary_limits_without_retry_after_wait_at_least_a_minute()
    {
        await Transport(new(Reply(HttpStatusCode.Forbidden, new { message = "You have exceeded a secondary rate limit" }), Good)).GetAsync(null, "user", Ct);
        Assert.True(Assert.Single(clock.Waits) >= TimeSpan.FromMinutes(1));
        clock.Waits.Clear();
        var limited = Reply(HttpStatusCode.OK, new { errors = new[] { new { type = "RATE_LIMITED", message = "Slow down" } } });
        Assert.Empty((await Transport(new(limited, Good)).QueryAsync("acme", "query", new { }, "test", Ct)).Errors);
        Assert.True(Assert.Single(clock.Waits) >= TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task A_used_up_quota_waits_until_it_resets()
    {
        var reset = clock.GetUtcNow().AddMinutes(30).ToUnixTimeSeconds().ToString();
        var empty = Reply(HttpStatusCode.Forbidden, new { message = "API rate limit exceeded" }, ("X-RateLimit-Limit", "5000"), ("X-RateLimit-Remaining", "0"), ("X-RateLimit-Reset", reset));
        await Transport(new(empty, Good)).GetAsync(null, "user", Ct);
        Assert.Equal(TimeSpan.FromSeconds(30 * 60 + 1), Assert.Single(clock.Waits));
    }

    [Fact]
    public async Task Requests_wait_for_the_next_hour_when_the_quota_is_almost_used()
    {
        var reset = clock.GetUtcNow().AddMinutes(20).ToUnixTimeSeconds().ToString();
        var transport = Transport(new(Reply(HttpStatusCode.OK, new { }, ("X-RateLimit-Limit", "5000"), ("X-RateLimit-Remaining", "499"), ("X-RateLimit-Reset", reset)), Good));
        await transport.GetAsync(null, "user", Ct);
        Assert.NotNull(transport.WaitingUntil);
        await transport.GetAsync(null, "user", Ct);
        Assert.Equal(TimeSpan.FromSeconds(20 * 60 + 1), Assert.Single(clock.Waits));
    }

    [Fact]
    public async Task Refusals_are_not_retried_and_never_contain_the_token()
    {
        var replies = new Replies(Reply(HttpStatusCode.Unauthorized, new { message = "Bad credentials" }));
        var error = await Assert.ThrowsAsync<GitHubException>(() => Transport(replies).GetAsync(null, "user", Ct));
        Assert.Equal((1, "GitHub answered 401: Bad credentials"), (replies.Sent, error.Message));
    }

    [Fact]
    public async Task Partial_answers_keep_both_the_data_and_the_errors()
    {
        var partial = Reply(HttpStatusCode.OK, new { data = new { ok = true }, errors = new[] { new { type = "FORBIDDEN", message = "No access" } } });
        var (data, errors) = await Transport(new(partial)).QueryAsync("acme", "query", new { }, "test", Ct);
        Assert.True(data.GetProperty("ok").GetBoolean());
        Assert.Equal("No access", Assert.Single(errors));
        var timeout = new Replies(Reply(HttpStatusCode.OK, new { errors = new[] { new { message = "Something went wrong" } } }), Good);
        Assert.Empty((await Transport(timeout).QueryAsync("acme", "query", new { }, "test", Ct)).Errors);
    }

    [Theory]
    [InlineData(CiState.NoRuns)]
    [InlineData(CiState.Passing, "skipped", "success", "failure")]
    [InlineData(CiState.Failing, "timed_out", "success")]
    [InlineData(CiState.InProgress, "running", "failure")]
    [InlineData(CiState.Cancelled, "cancelled", "success")]
    [InlineData(CiState.Unknown, "skipped", "skipped")]
    [InlineData(CiState.Unknown, "stale")]
    public void Workflow_state_comes_from_the_latest_meaningful_run(CiState expected, params string[] runs) =>
        Assert.Equal(expected, Ci.OfWorkflow([.. runs.Select(r => r == "running" ? ("in_progress", (string?)null) : ("completed", r))]));

    [Fact]
    public void Doubt_about_one_workflow_is_not_hidden_by_another_that_passes()
    {
        Assert.Equal(CiState.Unknown, Ci.OfRepository([CiState.Passing, CiState.Unknown]));
        Assert.Equal(CiState.Failing, Ci.OfRepository([CiState.Passing, CiState.Failing, CiState.InProgress]));
        Assert.Equal(CiState.NoWorkflow, Ci.OfRepository([]));
    }
}
