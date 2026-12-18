namespace Portfolio.Api;

public sealed class AppOptions
{
    /// <summary>The address users type in the browser. Sign-in links and cookie security follow from it.</summary>
    public string PublicUrl { get; set; } = "";
    /// <summary>GitHub login that becomes administrator at first sign-in, while there is no administrator.</summary>
    public string? FirstAdministrator { get; set; }
    public string? KeyPath { get; set; }

    public Uri ParsePublicUrl()
    {
        if (!Uri.TryCreate(PublicUrl, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https") || url.AbsolutePath != "/")
            throw new InvalidOperationException("App:PublicUrl must be a full address without a path, such as https://portfolio.example.org.");
        if (url.Scheme == "http" && !url.IsLoopback)
            throw new InvalidOperationException("App:PublicUrl must use https, except on localhost.");
        return url;
    }
}

public sealed class GitHubOptions
{
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    /// <summary>Personal access token for reading organisation data. Separate from sign-in.</summary>
    public string? Token { get; set; }
    public string WebUrl { get; set; } = "https://github.com/";
    public string ApiUrl { get; set; } = "https://api.github.com/";
    /// <summary>Only differs from WebUrl when the server reaches GitHub through another address, as in end-to-end tests.</summary>
    public string? TokenUrl { get; set; }
    public bool SignInConfigured => ClientId != "" && ClientSecret != "";
}
