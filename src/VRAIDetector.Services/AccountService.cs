using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VRAIDetector.Core;

namespace VRAIDetector.Services;

/// <summary>"Sign in with Google" for players, and their session history kept on the VR AI Director server.
///
/// Sign-in follows Google's OAuth 2.0 flow for installed apps: the player's own browser opens Google's page, Google
/// returns a one-time code to a listener on 127.0.0.1 (loopback redirect), and PKCE (S256) ties that code to this app
/// run. The app sends the code and its PKCE verifier to the server, which exchanges them with Google and returns a
/// sign-in token for the VR AI Director account. The app never sees a Google token or the Google client secret.</summary>
public sealed class AccountService : IAccountService
{
    private const string GoogleAuthorization = "https://accounts.google.com/o/oauth2/v2/auth";
    private const int UploadBatch = 50;
    private readonly ISettingsStore _store;
    private readonly HttpClient _http;
    private readonly Uri? _server;
    private readonly string _authorizationEndpoint;
    private readonly Func<Uri, bool> _openBrowser;
    private readonly TimeSpan _signInTimeout;
    private readonly string _statePath;
    private readonly SemaphoreSlim _syncGate = new(1, 1);
    private AccountState _state = new();
    private string? _token;

    public AccountService(ISettingsStore store, string? serverUrl, string dataDirectory, HttpClient? http = null)
        : this(store, serverUrl is not null && ManifestValidator.IsPublicHttpsUrl(serverUrl) ? new Uri(serverUrl.TrimEnd('/') + "/") : null,
            dataDirectory, http, GoogleAuthorization, OpenInBrowser, TimeSpan.FromMinutes(5)) { }

    /// <summary>For tests: any server address and Google page, and a browser that is simulated.</summary>
    internal AccountService(ISettingsStore store, Uri? server, string dataDirectory, HttpClient? http, string authorizationEndpoint, Func<Uri, bool> openBrowser, TimeSpan signInTimeout)
    {
        _store = store;
        _server = server;
        _authorizationEndpoint = authorizationEndpoint;
        _openBrowser = openBrowser;
        _signInTimeout = signInTimeout;
        _statePath = Path.Combine(dataDirectory, "account.json");
        _http = http ?? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
    }

    public PlayerAccount? Player => _token is null || _state.Player is null ? null : _state.Player;
    public DateTimeOffset? LastSyncedAt => _token is null ? null : _state.LastSyncedAt;

    public async Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default)
    {
        try { return await GoogleClientIdAsync(cancellationToken) is not null; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidDataException or JsonException or InvalidOperationException) { return false; }
    }

    public async Task<PlayerAccount?> RestoreAsync(CancellationToken cancellationToken = default)
    {
        _state = await ReadStateAsync(cancellationToken);
        _token = await _store.GetAccountTokenAsync(cancellationToken);
        if (_token is null || _state.Player is null || _state.ExpiresAt <= DateTimeOffset.UtcNow) { await ClearAsync(cancellationToken); return null; }
        try
        {
            using var response = await SendAsync(HttpMethod.Get, "v1/account", null, cancellationToken);
            var me = await ReadJsonAsync<MeDto>(response, cancellationToken);
            if (me?.User is { } user) { _state = _state with { Player = new PlayerAccount(user.Name ?? "", user.Email ?? "") }; await WriteStateAsync(cancellationToken); }
        }
        catch (UnauthorizedAccessException) { return null; }
        // Offline: keep the saved sign-in; history syncs when the server is reachable again.
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested) { }
        return Player;
    }

    public async Task<PlayerAccount> SignInWithGoogleAsync(CancellationToken cancellationToken = default)
    {
        var clientId = await GoogleClientIdAsync(cancellationToken) ?? throw new InvalidOperationException("Google sign-in isn't set up on the VR AI Director server yet.");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var redirect = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = Base64Url(RandomNumberGenerator.GetBytes(24));
        var query = string.Join("&", new Dictionary<string, string>
        {
            ["client_id"] = clientId, ["redirect_uri"] = redirect, ["response_type"] = "code", ["scope"] = "openid email profile",
            ["code_challenge"] = challenge, ["code_challenge_method"] = "S256", ["state"] = state, ["prompt"] = "select_account",
        }.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));
        if (!_openBrowser(new Uri($"{_authorizationEndpoint}?{query}")))
            throw new InvalidOperationException("Your browser couldn't be opened for Google sign-in. Set a default browser in Windows and try again.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_signInTimeout);
        string code;
        try { code = await WaitForCodeAsync(listener, state, timeout.Token); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { throw new TimeoutException("Google sign-in wasn't finished in time. Choose Sign in with Google to try again."); }

        using var response = await SendAsync(HttpMethod.Post, "v1/account/google", new { code, codeVerifier = verifier, redirectUri = redirect }, cancellationToken, signedIn: false);
        var session = await ReadJsonAsync<SignInDto>(response, cancellationToken);
        if (session?.Token is not { Length: 43 } token || session.User is null || session.ExpiresAt <= DateTimeOffset.UtcNow)
            throw new InvalidDataException("The server returned an invalid sign-in.");
        await _store.SaveAccountTokenAsync(token, cancellationToken);
        _token = token;
        _state = new AccountState { Player = new PlayerAccount(session.User.Name ?? "", session.User.Email ?? ""), ExpiresAt = session.ExpiresAt };
        await WriteStateAsync(cancellationToken);
        return _state.Player;
    }

    public async Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        if (_token is not null)
        {
            // Ending the sign-in on the server is best effort; this PC forgets it either way.
            try { using var _ = await SendAsync(HttpMethod.Post, "v1/account/logout", null, cancellationToken); }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UnauthorizedAccessException && !cancellationToken.IsCancellationRequested) { }
        }
        await ClearAsync(cancellationToken);
    }

    public async Task DeleteAccountAsync(CancellationToken cancellationToken = default)
    {
        if (_token is null) throw new InvalidOperationException("Sign in with Google first.");
        using (await SendAsync(HttpMethod.Delete, "v1/account", null, cancellationToken)) { }
        await ClearAsync(cancellationToken);
    }

    public async Task<int> SyncSessionsAsync(CancellationToken cancellationToken = default)
    {
        if (_token is null) return 0;
        await _syncGate.WaitAsync(cancellationToken);
        try
        {
            var device = Environment.MachineName.Length > 80 ? Environment.MachineName[..80] : Environment.MachineName;
            var local = await _store.GetSessionsAsync(cancellationToken);
            var uploaded = new Dictionary<string, string>(_state.Uploaded, StringComparer.Ordinal);
            var changed = local.Select(s => (Session: s, Dto: SessionDto.From(s, device))).Where(x => !uploaded.TryGetValue(x.Session.Id, out var hash) || hash != x.Dto.Fingerprint()).ToArray();
            foreach (var batch in changed.Chunk(UploadBatch))
            {
                using (await SendAsync(HttpMethod.Post, "v1/account/sessions", new { sessions = batch.Select(x => x.Dto).ToArray() }, cancellationToken)) { }
                foreach (var (session, dto) in batch) uploaded[session.Id] = dto.Fingerprint();
            }

            using var response = await SendAsync(HttpMethod.Get, "v1/account/sessions", null, cancellationToken);
            var remote = (await ReadJsonAsync<SessionListDto>(response, cancellationToken, 2 * 1024 * 1024))?.Sessions ?? [];
            var known = local.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
            var added = 0;
            var incoming = new List<SessionRecord>();
            foreach (var dto in remote.Where(r => r is not null && !known.Contains(r.Id)).Take(1000))
            {
                var record = dto.ToRecord();
                if (record is null) continue;
                incoming.Add(record);
                uploaded[record.Id] = dto.Fingerprint();
                added++;
            }
            // One write for all sessions from other PCs, not one rewrite of the whole file per session.
            if (_store is LocalSettingsStore local2) await local2.SaveSessionsAsync(incoming, cancellationToken);
            else foreach (var record in incoming) await _store.SaveSessionAsync(record, cancellationToken);
            // Sessions deleted on this PC or the account no longer need a fingerprint.
            var current = known.Concat(remote.Select(r => r.Id)).ToHashSet(StringComparer.Ordinal);
            foreach (var id in uploaded.Keys.Where(id => !current.Contains(id)).ToArray()) uploaded.Remove(id);
            _state = _state with { Uploaded = uploaded, LastSyncedAt = DateTimeOffset.UtcNow };
            await WriteStateAsync(cancellationToken);
            return added;
        }
        finally { _syncGate.Release(); }
    }

    public async Task DeleteSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        if (_token is null) return;
        if (sessionId.Length is 0 or > 64 || !sessionId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return;
        using (await SendAsync(HttpMethod.Delete, "v1/account/sessions/" + sessionId, null, cancellationToken)) { }
        var uploaded = new Dictionary<string, string>(_state.Uploaded, StringComparer.Ordinal);
        uploaded.Remove(sessionId);
        _state = _state with { Uploaded = uploaded };
        await WriteStateAsync(cancellationToken);
    }

    /// <summary>Accepts browser requests on the loopback listener until Google's redirect with the expected state arrives.</summary>
    private static async Task<string> WaitForCodeAsync(TcpListener listener, string expectedState, CancellationToken ct)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(ct);
            await using var stream = client.GetStream();
            stream.ReadTimeout = 5000;
            var target = await ReadRequestTargetAsync(stream, ct);
            if (target is null || !target.StartsWith("/?", StringComparison.Ordinal)) { await RespondAsync(stream, 404, "Not found", "", ct); continue; }
            var values = ParseQuery(target[2..]);
            if (!values.TryGetValue("state", out var state) || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(state), Encoding.ASCII.GetBytes(expectedState)))
            { await RespondAsync(stream, 400, "This sign-in link has expired", "Go back to VR AI Director and choose Sign in with Google again.", ct); continue; }
            if (values.TryGetValue("error", out var error))
            {
                await RespondAsync(stream, 200, "Sign-in cancelled", "You can close this tab and return to VR AI Director.", ct);
                throw new InvalidOperationException(error == "access_denied" ? "Google sign-in was cancelled." : "Google couldn't complete the sign-in. Try again.");
            }
            if (!values.TryGetValue("code", out var code) || code.Length is < 10 or > 2048) { await RespondAsync(stream, 400, "Sign-in failed", "Google didn't send a sign-in code. Try again in VR AI Director.", ct); continue; }
            await RespondAsync(stream, 200, "You're signed in", "You can close this tab and return to VR AI Director.", ct);
            return code;
        }
    }

    private static async Task<string?> ReadRequestTargetAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[8192];
        var length = 0;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            while (length < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(length), timeout.Token);
                if (read == 0) break;
                length += read;
                if (buffer.AsSpan(0, length).IndexOf("\r\n"u8) >= 0) break;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        var line = Encoding.ASCII.GetString(buffer, 0, length).Split("\r\n", 2)[0].Split(' ');
        return line.Length == 3 && line[0] == "GET" && line[2].StartsWith("HTTP/1.", StringComparison.Ordinal) ? line[1] : null;
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries).Take(20))
        {
            var parts = pair.Split('=', 2);
            values[Uri.UnescapeDataString(parts[0].Replace('+', ' '))] = parts.Length > 1 ? Uri.UnescapeDataString(parts[1].Replace('+', ' ')) : "";
        }
        return values;
    }

    private static async Task RespondAsync(NetworkStream stream, int status, string title, string message, CancellationToken ct)
    {
        var body = $"<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>{WebUtility.HtmlEncode(title)}</title><style>body{{margin:0;display:grid;place-items:center;min-height:100vh;background:#eef3f8;color:#18222e;font:16px/1.5 \"Segoe UI\",Arial,sans-serif}}main{{max-width:420px;padding:32px;border-radius:20px;background:#fff;box-shadow:0 17px 50px #26406312;text-align:center}}h1{{font-size:22px;margin:0 0 6px}}p{{margin:0;color:#5b6773}}</style></head><body><main><h1>{WebUtility.HtmlEncode(title)}</h1><p>{WebUtility.HtmlEncode(message)}</p></main></body></html>";
        var bytes = Encoding.UTF8.GetBytes(body);
        var reason = status switch { 200 => "OK", 400 => "Bad Request", _ => "Not Found" };
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status} {reason}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head, ct);
        await stream.WriteAsync(bytes, ct);
    }

    private async Task<string?> GoogleClientIdAsync(CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, "v1/account/config", null, ct, signedIn: false);
        var config = await ReadJsonAsync<ConfigDto>(response, ct);
        var id = config?.Google?.ClientId;
        return id is { Length: > 20 and < 200 } && id.EndsWith(".apps.googleusercontent.com", StringComparison.Ordinal) ? id : null;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct, bool signedIn = true)
    {
        if (_server is null) throw new InvalidOperationException("The VR AI Director server address is missing, so signing in is unavailable.");
        using var request = new HttpRequestMessage(method, new Uri(_server, path));
        if (body is not null) request.Content = JsonContent.Create(body, options: Serialization.Json);
        if (signedIn)
        {
            if (_token is null) throw new UnauthorizedAccessException("Sign in with Google first.");
            request.Headers.Authorization = new("Bearer", _token);
        }
        var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.IsSuccessStatusCode) return response;
        using (response)
        {
            var message = $"The account service returned an error ({(int)response.StatusCode}).";
            try
            {
                using var json = JsonDocument.Parse(await CatalogService.ReadBoundedAsync(response, 8192, ct));
                if (json.RootElement.TryGetProperty("error", out var error) && error.GetString() is { Length: > 0 and < 300 } text) message = text;
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException) { }
            if (response.StatusCode == HttpStatusCode.Unauthorized && signedIn)
            {
                // The sign-in ended on the server (expired, signed out elsewhere or account deleted).
                await ClearAsync(CancellationToken.None);
                throw new UnauthorizedAccessException(message);
            }
            throw new HttpRequestException(message, null, response.StatusCode);
        }
    }

    private static async Task<T?> ReadJsonAsync<T>(HttpResponseMessage response, CancellationToken ct, int limit = 65536) =>
        JsonSerializer.Deserialize<T>(await CatalogService.ReadBoundedAsync(response, limit, ct), Serialization.Json);

    private async Task ClearAsync(CancellationToken ct)
    {
        _token = null;
        _state = new AccountState();
        await _store.SaveAccountTokenAsync(null, ct);
        if (File.Exists(_statePath)) File.Delete(_statePath);
    }

    private async Task<AccountState> ReadStateAsync(CancellationToken ct)
    {
        if (!File.Exists(_statePath) || new FileInfo(_statePath).Length > 1024 * 1024) return new AccountState();
        try { return JsonSerializer.Deserialize<AccountState>(await File.ReadAllTextAsync(_statePath, ct), Serialization.Json) ?? new AccountState(); }
        catch (JsonException) { return new AccountState(); }
    }

    private Task WriteStateAsync(CancellationToken ct) => LocalSettingsStore.AtomicWriteAsync(_statePath, JsonSerializer.SerializeToUtf8Bytes(_state, Serialization.Json), ct);

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool OpenInBrowser(Uri uri)
    {
        try { using var _ = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); return true; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException) { return false; }
    }

    private sealed record AccountState
    {
        public PlayerAccount? Player { get; init; }
        public DateTimeOffset ExpiresAt { get; init; }
        public DateTimeOffset? LastSyncedAt { get; init; }
        /// <summary>Fingerprints of the sessions the server already has, so only new or changed ones are uploaded.</summary>
        public Dictionary<string, string> Uploaded { get; init; } = new(StringComparer.Ordinal);
    }
    private sealed record ConfigDto(GoogleDto? Google);
    private sealed record GoogleDto(string? ClientId);
    private sealed record UserDto(string? Name, string? Email);
    private sealed record MeDto(UserDto? User);
    private sealed record SignInDto(string? Token, DateTimeOffset ExpiresAt, UserDto? User);
    private sealed record SessionListDto(SessionDto[]? Sessions);
    internal sealed record SessionDto(string Id, string GameTitle, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, string Status, string? Error, string? Device)
    {
        public static SessionDto From(SessionRecord s, string device) => new(s.Id, Trim(s.GameTitle, 120, "Game"), s.StartedAt.ToUniversalTime(), s.EndedAt?.ToUniversalTime(),
            Trim(s.Status, 40, "Unknown"), s.Error is null ? null : Trim(s.Error, 500, ""), Trim(s.Device ?? device, 80, ""));
        public string Fingerprint() => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this with { Device = Device ?? "" }, Serialization.Json)))[..32];
        public SessionRecord? ToRecord()
        {
            if (Id is not { Length: > 0 and <= 64 } || !Id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') || string.IsNullOrWhiteSpace(GameTitle) || string.IsNullOrWhiteSpace(Status)) return null;
            return new SessionRecord(Id, Trim(GameTitle, 120, "Game"), StartedAt, EndedAt, Trim(Status, 40, "Unknown"), null, Error) { Device = string.IsNullOrWhiteSpace(Device) ? "Another PC" : Device };
        }
        private static string Trim(string value, int max, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value.Length > max ? value[..max] : value;
    }
}
