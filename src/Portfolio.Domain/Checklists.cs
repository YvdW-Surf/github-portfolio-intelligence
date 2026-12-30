using System.Text.RegularExpressions;

namespace Portfolio.Domain;

/// <summary>Finds the issues that the checklists of a text name. Only the names are kept, never the text.</summary>
public static partial class Checklists
{
    [GeneratedRegex(@"^\s*(?:[-*+]|\d+[.)])\s+\[[ xX]\]\s(.*)$", RegexOptions.Multiline)]
    private static partial Regex Lines();

    [GeneratedRegex(@"(?<![\w/&.-])(?:(?<repo>[\w.-]+/[\w.-]+)?#(?<number>\d{1,9})\b|https://github\.com/(?<repo>[\w.-]+/[\w.-]+)/issues/(?<number>\d{1,9})\b)", RegexOptions.IgnoreCase)]
    private static partial Regex Issue();

    /// <param name="repository">Of the issue with this text, with its owner: "#12" means an issue in the same repository.</param>
    /// <returns>The first issue of each line, such as "acme/api#12", in lower case. What comes later on a line is mostly an explanation.</returns>
    public static List<string> Of(string? text, string repository) => [.. Lines().Matches(text ?? "").Select(l => Issue().Match(l.Groups[1].Value)).Where(m => m.Success)
        .Select(m => Key(m.Groups["repo"] is { Success: true } r ? r.Value : repository, int.Parse(m.Groups["number"].Value))).Distinct()];

    public static string Key(string repository, int number) => $"{repository.ToLowerInvariant()}#{number}";
}
