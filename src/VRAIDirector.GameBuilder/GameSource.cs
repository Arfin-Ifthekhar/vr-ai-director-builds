using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VRAIDirector.GameBuilder;

public sealed record UnityVersion(string Version, string? Changeset);

/// <summary>A checked GitHub project: licence, exact commit and the Unity editor version it needs.</summary>
public sealed record SourceInfo(string Repository, string Commit, string License, UnityVersion Unity, bool UsesLfs, string DefaultBranch);

public static partial class GameSource
{
    // Licences that allow building, modifying and redistributing a game. Anything else is refused.
    public static readonly HashSet<string> AllowedLicenses = new(StringComparer.OrdinalIgnoreCase)
    {
        "MIT", "Apache-2.0", "BSD-2-Clause", "BSD-3-Clause", "ISC", "Zlib", "Unlicense", "CC0-1.0", "MPL-2.0",
        "GPL-2.0", "GPL-2.0-only", "GPL-2.0-or-later", "GPL-3.0", "GPL-3.0-only", "GPL-3.0-or-later", "LGPL-2.1", "LGPL-3.0", "AGPL-3.0",
    };

    [GeneratedRegex(@"\A[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})/[A-Za-z0-9._-]{1,100}\z")] private static partial Regex RepositoryPattern();
    [GeneratedRegex(@"\A[A-Za-z0-9][A-Za-z0-9._/-]{0,99}\z")] public static partial Regex RefPattern();
    [GeneratedRegex(@"\A\d{4}\.\d+\.\d+[abfp]\d+\z")] private static partial Regex UnityVersionPattern();
    [GeneratedRegex(@"\A[0-9a-f]{12}\z")] private static partial Regex ChangesetPattern();
    [GeneratedRegex(@"\A[a-z0-9][a-z0-9-]{0,79}\z")] public static partial Regex GameIdPattern();

    /// <summary>Accepts "owner/name" or a github.com link (with optional .git or /tree/&lt;ref&gt;).</summary>
    public static (string Repository, string Ref) ParseRepository(string input)
    {
        var text = (input ?? "").Trim();
        if (text.Length is 0 or > 300) throw new BuildException("Enter a GitHub repository such as owner/name or its github.com link.");
        text = Regex.Replace(text, @"\.git$|/+$", "", RegexOptions.IgnoreCase);
        var reference = "";
        var url = Regex.Match(text, @"\Ahttps://github\.com/([^/?#]+/[^/?#]+)(?:/tree/([^?#]+))?(?:[?#].*)?\z", RegexOptions.IgnoreCase);
        if (url.Success)
        {
            text = Regex.Replace(url.Groups[1].Value, @"\.git$", "", RegexOptions.IgnoreCase);
            reference = url.Groups[2].Success ? Uri.UnescapeDataString(url.Groups[2].Value) : "";
        }
        if (!RepositoryPattern().IsMatch(text)) throw new BuildException("Enter a public GitHub repository as owner/name or its github.com link.");
        if (reference.Length > 0 && !RefPattern().IsMatch(reference)) throw new BuildException("That branch or tag name is not valid.");
        return (text, reference);
    }

    /// <summary>"oculus-samples/Unity-FirstHand" → id "firsthand", title "First Hand".</summary>
    public static (string GameId, string Title) DeriveGame(string repository, string? title = null, string? gameId = null)
    {
        var raw = repository.Split('/')[1];
        var name = Regex.Replace(raw, @"^unity[-_ ]?", "", RegexOptions.IgnoreCase);
        if (name.Length == 0) name = raw;
        var id = gameId ?? Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (id.Length == 0) id = "game";
        if (id.Length > 80) id = id[..80].TrimEnd('-');
        if (!char.IsAsciiLetterOrDigit(id[0])) id = "game-" + id;
        if (!GameIdPattern().IsMatch(id)) throw new BuildException("Game id must be 1–80 lowercase letters, digits or hyphens.");
        var derived = Regex.Replace(Regex.Replace(Regex.Replace(name, @"[-_.]+", " "), "([a-z0-9])([A-Z])", "$1 $2"), @"\s+", " ").Trim();
        if (!derived.Any(char.IsUpper)) // "open-brush" → "Open Brush"
            derived = string.Join(' ', derived.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
        var chosen = string.IsNullOrWhiteSpace(title) ? derived : title.Trim();
        if (chosen.Length is 0 or > 120 || chosen.Any(c => char.IsControl(c) || c is '<' or '>'))
            throw new BuildException("Title must be 1–120 characters without < or >.");
        return (id, chosen);
    }

    /// <summary>Reads m_EditorVersion and the changeset from ProjectSettings/ProjectVersion.txt.</summary>
    public static UnityVersion ParseProjectVersion(string text)
    {
        string? version = null, changeset = null;
        foreach (var line in text.Split('\n'))
        {
            if (line.StartsWith("m_EditorVersion:", StringComparison.Ordinal)) version = line[16..].Trim();
            if (line.StartsWith("m_EditorVersionWithRevision:", StringComparison.Ordinal))
            {
                var match = Regex.Match(line, @"\(([0-9a-f]{12})\)");
                if (match.Success) changeset = match.Groups[1].Value;
            }
        }
        if (version is null || !UnityVersionPattern().IsMatch(version))
            throw new BuildException("This is not a Unity project, or its Unity version could not be read (ProjectSettings/ProjectVersion.txt).");
        return new UnityVersion(version, changeset is not null && ChangesetPattern().IsMatch(changeset) ? changeset : null);
    }

    public static async Task<SourceInfo> InspectAsync(HttpClient http, string repository, string reference, CancellationToken ct)
    {
        using var repo = await GetJsonAsync(http, $"https://api.github.com/repos/{repository}", ct, $"Repository {repository} was not found or is private.");
        var root = repo.RootElement;
        if (root.TryGetProperty("private", out var isPrivate) && isPrivate.GetBoolean()) throw new BuildException("Only public repositories can be built and shared.");
        var license = root.TryGetProperty("license", out var l) && l.ValueKind == JsonValueKind.Object && l.TryGetProperty("spdx_id", out var spdx) ? spdx.GetString() ?? "NOASSERTION" : "NOASSERTION";
        if (!AllowedLicenses.Contains(license))
            throw new BuildException($"Licence {license} does not clearly allow redistributing builds. Allowed: open-source licences such as MIT, Apache-2.0, BSD or GPL.");
        var defaultBranch = root.TryGetProperty("default_branch", out var b) ? b.GetString() ?? "main" : "main";
        var target = reference.Length > 0 ? reference : defaultBranch;
        using var commitJson = await GetJsonAsync(http, $"https://api.github.com/repos/{repository}/commits/{Uri.EscapeDataString(target)}", ct, $"Branch, tag or commit '{target}' was not found.");
        var commit = commitJson.RootElement.GetProperty("sha").GetString() ?? throw new BuildException("GitHub did not return a commit.");
        if (!Regex.IsMatch(commit, "^[0-9a-f]{40}$")) throw new BuildException("GitHub returned an invalid commit id.");
        var unity = ParseProjectVersion(await GetTextAsync(http, $"https://raw.githubusercontent.com/{repository}/{commit}/ProjectSettings/ProjectVersion.txt", ct,
            "This repository is not a Unity project (ProjectSettings/ProjectVersion.txt is missing at its root)."));
        string attributes;
        try { attributes = await GetTextAsync(http, $"https://raw.githubusercontent.com/{repository}/{commit}/.gitattributes", ct, ""); }
        catch (BuildException) { attributes = ""; }
        return new SourceInfo(repository, commit, license, unity, attributes.Contains("filter=lfs", StringComparison.Ordinal), defaultBranch);
    }

    private static async Task<JsonDocument> GetJsonAsync(HttpClient http, string url, CancellationToken ct, string notFound)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        if (Environment.GetEnvironmentVariable("GITHUB_TOKEN") is { Length: > 0 } token) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) throw new BuildException(notFound);
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new BuildException("GitHub's request limit was reached. Wait an hour, or set GITHUB_TOKEN to a GitHub token, and try again.");
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStreamAsync(ct));
    }

    private static async Task<string> GetTextAsync(HttpClient http, string url, CancellationToken ct, string notFound)
    {
        using var response = await http.GetAsync(url, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) throw new BuildException(notFound);
        response.EnsureSuccessStatusCode();
        var text = await response.Content.ReadAsStringAsync(ct);
        return text.Length > 256 * 1024 ? text[..(256 * 1024)] : text;
    }
}

public sealed class BuildException(string message) : Exception(message);
