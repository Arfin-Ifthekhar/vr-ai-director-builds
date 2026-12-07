using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using VRAIDetector.Core;

[assembly: InternalsVisibleTo("VRAIDetector.Services.Tests")]

namespace VRAIDetector.Services;

public sealed class AppUpdateService : IAppUpdateService
{
    private const int MaximumResponseBytes = 8192;
    private static readonly Regex ReleaseVersion = new(@"\A(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\z", RegexOptions.CultureInvariant);
    private static readonly Regex Sha256 = new(@"\A[0-9a-fA-F]{64}\z", RegexOptions.CultureInvariant);
    private readonly Uri _endpoint;
    private readonly Version _currentVersion;
    private readonly HttpClient _http;
    private readonly TimeSpan _timeout;

    public AppUpdateService(string updateBaseUrl, string currentVersion, HttpClient? http = null)
        : this(updateBaseUrl, currentVersion, http, TimeSpan.FromSeconds(15)) { }

    internal AppUpdateService(string updateBaseUrl, string currentVersion, HttpClient? http, TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(timeout));
        if (!ManifestValidator.IsPublicHttpsUrl(updateBaseUrl)) throw new ArgumentException("Update service must use a public HTTPS address.", nameof(updateBaseUrl));
        var baseUri = new Uri(updateBaseUrl.TrimEnd('/') + "/");
        if (!string.IsNullOrEmpty(baseUri.Query)) throw new ArgumentException("Update service URL cannot contain a query string.", nameof(updateBaseUrl));
        _endpoint = new Uri(baseUri, "v1/app-release");
        _currentVersion = ParseVersion(currentVersion);
        _http = http ?? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };
        _timeout = timeout;
    }

    public async Task<AppUpdateInfo> CheckAsync(CancellationToken cancellationToken = default)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(_timeout);
        try { return await FetchAsync(budget.Token); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HttpRequestException("The update service timed out. Try again later.");
        }
    }

    private async Task<AppUpdateInfo> FetchAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, _endpoint);
        HttpResponseMessage response;
        try { response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken); }
        catch (HttpRequestException ex) { throw new HttpRequestException("The update service could not be reached. Check your connection and try again.", ex); }
        using (response)
        {
            if (response.RequestMessage?.RequestUri is { } responseUri && responseUri != _endpoint)
                throw new InvalidDataException("The update service redirected to an unexpected address.");
            if (response.StatusCode is >= HttpStatusCode.MultipleChoices and < HttpStatusCode.BadRequest)
                throw new InvalidDataException("The update service redirected instead of returning release information.");
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Update check failed (HTTP {(int)response.StatusCode}).", null, response.StatusCode);
            if (response.Content.Headers.ContentType?.MediaType != "application/json")
                throw new InvalidDataException("The update service returned an unexpected content type.");
            JsonDocument document;
            try { document = JsonDocument.Parse(await ReadBoundedAsync(response.Content, cancellationToken)); }
            catch (JsonException) { throw new InvalidDataException("The update service returned invalid JSON."); }
            using (document)
            {
                var root = document.RootElement;
                // Extra fields the server may add later are ignored; the three this version needs must be there.
                if (root.ValueKind != JsonValueKind.Object ||
                    !root.TryGetProperty("version", out var versionElement) || versionElement.ValueKind != JsonValueKind.String ||
                    !root.TryGetProperty("downloadUrl", out var urlElement) || !root.TryGetProperty("sha256", out var hashElement))
                    throw new InvalidDataException("The update service returned invalid release information.");
                var versionText = versionElement.GetString()!;
                Version latest;
                try { latest = ParseVersion(versionText); }
                catch (ArgumentException) { throw new InvalidDataException("The update service returned an invalid version."); }
                var url = urlElement.ValueKind == JsonValueKind.Null ? null : urlElement.ValueKind == JsonValueKind.String ? urlElement.GetString() : throw new InvalidDataException("The update service returned an invalid download URL.");
                var hash = hashElement.ValueKind == JsonValueKind.Null ? null : hashElement.ValueKind == JsonValueKind.String ? hashElement.GetString() : throw new InvalidDataException("The update service returned an invalid SHA-256 checksum.");
                if ((url is null) != (hash is null) || url is not null && (!ManifestValidator.IsPublicHttpsUrl(url) || !Sha256.IsMatch(hash!)))
                    throw new InvalidDataException("The update service returned unsafe or incomplete download details.");
                return new AppUpdateInfo(versionText, latest.CompareTo(_currentVersion) > 0, url, hash?.ToLowerInvariant());
            }
        }
    }

    private static Version ParseVersion(string value)
    {
        if (value is null || value.Length > 64 || !ReleaseVersion.IsMatch(value) || !Version.TryParse(value, out var version))
            throw new ArgumentException("Version must use three numeric components.", nameof(value));
        return version;
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > MaximumResponseBytes) throw new InvalidDataException("Update information exceeds its size limit.");
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var output = new MemoryStream();
        var buffer = new byte[4096];
        int count;
        while ((count = await stream.ReadAsync(buffer, cancellationToken)) != 0)
        {
            if (output.Length + count > MaximumResponseBytes) throw new InvalidDataException("Update information exceeds its size limit.");
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }
}
