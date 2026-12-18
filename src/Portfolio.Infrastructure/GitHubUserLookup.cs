using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Portfolio.Application;

namespace Portfolio.Infrastructure;

public class GitHubUserLookup(HttpClient http) : IGitHubUserLookup
{
    private sealed record User(long Id, string Login, string Type);

    public async Task<GitHubIdentity?> FindAsync(string login, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync($"users/{Uri.EscapeDataString(login)}", ct);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            response.EnsureSuccessStatusCode();
            var user = await response.Content.ReadFromJsonAsync<User>(ct);
            return user is { Type: "User" } ? new(user.Id, user.Login) : null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new RuleException("GitHub could not be reached to check this username. Try again later.", RuleError.Unavailable);
        }
    }
}
