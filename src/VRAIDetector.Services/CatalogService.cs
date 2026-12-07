using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using VRAIDetector.Core;

namespace VRAIDetector.Services;

public sealed class CatalogService : ICatalogService
{
    private readonly ISettingsStore _settings;
    private readonly HttpClient _http;
    private readonly string _cachePath;
    public CatalogService(ISettingsStore settings, HttpClient? http = null, string? cacheDirectory = null)
    {
        _settings = settings;
        _http = http ?? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate }) { Timeout = TimeSpan.FromSeconds(20) };
        var directory = cacheDirectory ?? (settings as LocalSettingsStore)?.DataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VR AI Detector");
        Directory.CreateDirectory(directory);
        _cachePath = Path.Combine(directory, "catalog-cache.json");
    }

    public async Task<CatalogSnapshot> GetCatalogAsync(CancellationToken cancellationToken = default)
    {
        var prefs = await _settings.LoadAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(prefs.CatalogUrl)) return new CatalogSnapshot([], DateTimeOffset.UtcNow, false, "Connect the shared catalog in Settings. Games appear here after a developer adds their verified integration.");
        try
        {
            using var response = await _http.GetAsync(Endpoint(prefs.CatalogUrl, CatalogPath), HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            await EnsureSuccessAsync(response, cancellationToken);
            var dto = JsonSerializer.Deserialize<CatalogDto>(await ReadBoundedAsync(response, 5 * 1024 * 1024, cancellationToken), Serialization.Json) ?? throw new InvalidDataException("Catalog returned an empty response.");
            if (dto.Games is null || dto.Games.Length > 1000) throw new InvalidDataException("Catalog has too many entries or an invalid format.");
            foreach (var game in dto.Games)
                if (ManifestValidator.Validate(game).Count != 0) throw new InvalidDataException("Catalog contains an invalid game manifest.");
            if (dto.Games.Select(g => g.Id).Distinct(StringComparer.Ordinal).Count() != dto.Games.Length) throw new InvalidDataException("Catalog contains duplicate game identifiers.");
            var snapshot = new CatalogSnapshot(dto.Games, DateTimeOffset.UtcNow, false);
            await LocalSettingsStore.AtomicWriteAsync(_cachePath, JsonSerializer.SerializeToUtf8Bytes(new CacheEnvelope(prefs.CatalogUrl.TrimEnd('/'), snapshot), Serialization.Json), cancellationToken);
            return snapshot;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            var cached = await LoadCacheAsync(prefs.CatalogUrl, cancellationToken);
            if (cached is not null) return cached with { IsCached = true, Notice = "Catalog is offline. Showing the previously downloaded library." };
            throw new HttpRequestException("The catalog could not be reached. Check your connection and the catalog URL in Settings.");
        }
    }

    public async Task<CreatorSession> LoginAsync(string username, string password, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password)) throw new ArgumentException("Enter your developer username and password.");
        var prefs = await _settings.LoadAsync(cancellationToken);
        using var response = await _http.PostAsJsonAsync(Endpoint(prefs.CatalogUrl, "v1/creator/login"), new { username, password }, Serialization.Json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var session = JsonSerializer.Deserialize<CreatorSession>(await ReadBoundedAsync(response, 8192, cancellationToken), Serialization.Json);
        if (session is null || string.IsNullOrWhiteSpace(session.Token) || session.ExpiresAt <= DateTimeOffset.UtcNow) throw new InvalidDataException("The server returned an invalid developer session.");
        return session with { CatalogUrl = prefs.CatalogUrl.TrimEnd('/') };
    }

    public async Task AddGameAsync(GameManifest game, CreatorSession session, CancellationToken cancellationToken = default)
    {
        ManifestValidator.ThrowIfInvalid(game);
        if (session.ExpiresAt <= DateTimeOffset.UtcNow) throw new UnauthorizedAccessException("Your developer session has expired. Log in again.");
        var prefs = await _settings.LoadAsync(cancellationToken);
        if (session.CatalogUrl != prefs.CatalogUrl.TrimEnd('/')) throw new UnauthorizedAccessException("Sign in again after changing the catalog service.");
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint(prefs.CatalogUrl, "v1/creator/games")) { Content = JsonContent.Create(game, options: Serialization.Json) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        using var response = await _http.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<GameBuild> StartBuildAsync(string repository, string? title, CreatorSession session, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(repository) || repository.Length > 300) throw new ArgumentException("Enter a GitHub repository such as owner/name.");
        if (title?.Length > 120) throw new ArgumentException("Title must be at most 120 characters.");
        using var response = await SendAuthorizedAsync(HttpMethod.Post, "v1/creator/builds", new { repository = repository.Trim(), title = string.IsNullOrWhiteSpace(title) ? null : title.Trim() }, session, cancellationToken);
        return JsonSerializer.Deserialize<GameBuild>(await ReadBoundedAsync(response, 16384, cancellationToken), Serialization.Json)
            ?? throw new InvalidDataException("The catalog returned an invalid build.");
    }

    public async Task<IReadOnlyList<GameBuild>> GetBuildsAsync(CreatorSession session, CancellationToken cancellationToken = default)
    {
        using var response = await SendAuthorizedAsync(HttpMethod.Get, "v1/creator/builds", null, session, cancellationToken);
        var list = JsonSerializer.Deserialize<BuildListDto>(await ReadBoundedAsync(response, 256 * 1024, cancellationToken), Serialization.Json);
        if (list?.Builds is not { Length: <= 100 } builds) throw new InvalidDataException("The catalog returned an invalid build list.");
        return builds;
    }

    public async Task SetCompatibilityAsync(string gameId, CompatibilityStatus compatibility, string? notes, CreatorSession session, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(gameId) || gameId.Length > 80 || !gameId.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
            throw new ArgumentException("Invalid game ID.");
        if (!Enum.IsDefined(compatibility)) throw new ArgumentException("Unknown compatibility.");
        using var response = await SendAuthorizedAsync(HttpMethod.Post, $"v1/creator/games/{gameId}/compatibility",
            new { compatibility = compatibility.ToString().ToLowerInvariant(), notes }, session, cancellationToken);
    }

    private async Task<HttpResponseMessage> SendAuthorizedAsync(HttpMethod method, string path, object? body, CreatorSession session, CancellationToken ct)
    {
        if (session.ExpiresAt <= DateTimeOffset.UtcNow) throw new UnauthorizedAccessException("Your developer session has expired. Log in again.");
        var prefs = await _settings.LoadAsync(ct);
        if (session.CatalogUrl != prefs.CatalogUrl.TrimEnd('/')) throw new UnauthorizedAccessException("Sign in again after changing the catalog service.");
        using var request = new HttpRequestMessage(method, Endpoint(prefs.CatalogUrl, path));
        if (body is not null) request.Content = JsonContent.Create(body, options: Serialization.Json);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        try { await EnsureSuccessAsync(response, ct); return response; }
        catch { response.Dispose(); throw; }
    }

    public async Task LogoutAsync(CreatorSession session, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(session.CatalogUrl)) throw new UnauthorizedAccessException("Developer session has no trusted catalog service.");
        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint(session.CatalogUrl, "v1/creator/logout"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        using var response = await _http.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    /// <summary>Asks for Steam game entries too; the server leaves them out for app versions that cannot read them.</summary>
    internal const string CatalogPath = "v1/catalog?features=steam";

    private static Uri Endpoint(string baseUrl, string path)
    {
        if (!ManifestValidator.IsPublicHttpsUrl(baseUrl)) throw new InvalidOperationException("Set a valid HTTPS catalog URL in Settings before using developer access.");
        var uri = new Uri(baseUrl.TrimEnd('/') + "/");
        if (!string.IsNullOrEmpty(uri.Query)) throw new InvalidOperationException("Catalog URL must not contain a query string.");
        return new Uri(uri, path);
    }
    private async Task<CatalogSnapshot?> LoadCacheAsync(string url, CancellationToken ct)
    {
        if (!File.Exists(_cachePath) || new FileInfo(_cachePath).Length > 5 * 1024 * 1024) return null;
        try
        {
            var envelope = JsonSerializer.Deserialize<CacheEnvelope>(await File.ReadAllTextAsync(_cachePath, ct), Serialization.Json);
            if (envelope?.CatalogUrl != url.TrimEnd('/') || envelope.Snapshot?.Games is not { } games || games.Length > 1000 || envelope.Snapshot.FetchedAt > DateTimeOffset.UtcNow.AddMinutes(5) ||
                games.Any(g => ManifestValidator.Validate(g).Count != 0) || games.Select(g => g.Id).Distinct(StringComparer.Ordinal).Count() != games.Length) return null;
            return envelope.Snapshot;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }
    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        var message = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Developer login failed or your session expired. Check the username and password.",
            HttpStatusCode.Forbidden => "This account cannot add games.",
            HttpStatusCode.Conflict => "A game with this ID is already in the library.",
            HttpStatusCode.TooManyRequests => "Too many attempts. Please wait before trying again.",
            _ => $"Catalog request failed ({(int)response.StatusCode})."
        };
        // The catalog explains refusals (bad repository, build limits, setup problems); show its words.
        if (response.StatusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden))
        {
            // A large HTML error page (a CDN outage page) is not an explanation: keep the status message, so the caller
            // still falls back to the saved library instead of failing on the page's size.
            try { using var json = JsonDocument.Parse(await ReadBoundedAsync(response, 8192, ct)); if (json.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String) message = error.GetString() ?? message; }
            catch (InvalidDataException) { }
            catch (InvalidOperationException) { }
            catch (JsonException) { }
        }
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new UnauthorizedAccessException(message);
        throw new HttpRequestException(message, null, response.StatusCode);
    }
    internal static async Task<byte[]> ReadBoundedAsync(HttpResponseMessage response, int limit, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Server response exceeds the allowed size.");
        await using var input = await response.Content.ReadAsStreamAsync(ct);
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        int count;
        while ((count = await input.ReadAsync(buffer, ct)) != 0)
        {
            if (output.Length + count > limit) throw new InvalidDataException("Server response exceeds the allowed size.");
            await output.WriteAsync(buffer.AsMemory(0, count), ct);
        }
        return output.ToArray();
    }
    private sealed record CatalogDto(GameManifest[] Games);
    private sealed record BuildListDto(GameBuild[] Builds);
    private sealed record CacheEnvelope(string CatalogUrl, CatalogSnapshot Snapshot);
}
