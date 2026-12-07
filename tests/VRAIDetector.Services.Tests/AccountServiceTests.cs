using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using VRAIDetector.Core;
using VRAIDetector.Services;
using Xunit;

namespace VRAIDetector.Services.Tests;

/// <summary>Sign in with Google and history sync, with a simulated browser and a simulated VR AI Director server.
/// The browser makes real HTTP requests to the app's 127.0.0.1 listener, as Google's redirect would.</summary>
public sealed class AccountServiceTests : IDisposable
{
    private const string ClientId = "123456789012-abcdefghijklmnop.apps.googleusercontent.com";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vraid-account-" + Guid.NewGuid().ToString("N"));
    private readonly FakeServer _server = new();
    private readonly MemoryStore _store;

    public AccountServiceTests()
    {
        Directory.CreateDirectory(_root);
        _store = new MemoryStore(new LocalSettingsStore(_root));
    }
    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private AccountService Service(Func<Uri, bool> browser, TimeSpan? timeout = null) =>
        new(_store, new Uri("https://vraid.example.test/"), _root, new HttpClient(_server), "https://accounts.google.test/o/oauth2/v2/auth", browser, timeout ?? TimeSpan.FromSeconds(20));

    /// <summary>A browser where the player picks their Google account: it follows Google's redirect back to the app.</summary>
    private Func<Uri, bool> Browser(Func<Dictionary<string, string>, string> redirectQuery) => uri =>
    {
        var query = Query(uri.Query);
        _server.Challenge = query["code_challenge"];
        var target = query["redirect_uri"] + "?" + redirectQuery(query);
        _ = Task.Run(async () =>
        {
            using var http = new HttpClient();
            using var page = await http.GetAsync(target);
            _server.BrowserPage = await page.Content.ReadAsStringAsync();
        });
        return true;
    };
    private Func<Uri, bool> PlayerApproves => Browser(q => $"state={Uri.EscapeDataString(q["state"])}&code=4%2F0AVG7fiQ-test-code&scope=email%20profile%20openid");

    private static Dictionary<string, string> Query(string query) => query.TrimStart('?').Split('&').Select(p => p.Split('=', 2))
        .ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1]));

    [Fact]
    public async Task Signs_in_through_the_browser_with_PKCE_and_keeps_only_the_server_token()
    {
        Uri? opened = null;
        var approve = PlayerApproves;
        var service = Service(uri => { opened = uri; return approve(uri); });
        var player = await service.SignInWithGoogleAsync();

        Assert.Equal(new PlayerAccount("Test Player", "player@example.com"), player);
        var query = Query(opened!.Query);
        Assert.Equal("https", opened.Scheme);
        Assert.Equal(ClientId, query["client_id"]);
        Assert.Equal("openid email profile", query["scope"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Matches(@"^http://127\.0\.0\.1:\d+/$", query["redirect_uri"]);
        // The server got the code with the verifier that matches the challenge the browser saw.
        Assert.True(_server.VerifierMatched);
        Assert.Equal(query["redirect_uri"], _server.RedirectUri);
        Assert.Equal(FakeServer.SessionToken, _store.Token);
        Assert.Contains("re signed in", _server.BrowserPage);

        // A new app start restores the sign-in from this PC.
        var restarted = Service(_ => false);
        Assert.Equal(player, await restarted.RestoreAsync());
    }

    [Fact]
    public async Task Ignores_a_redirect_with_the_wrong_state_and_reports_a_cancelled_sign_in()
    {
        var forged = Service(Browser(_ => "state=forged&code=4%2F0AVG7fiQ-test-code"), TimeSpan.FromSeconds(2));
        await Assert.ThrowsAsync<TimeoutException>(() => forged.SignInWithGoogleAsync());
        Assert.Null(_store.Token);
        Assert.Contains("expired", _server.BrowserPage);

        var cancelled = Service(Browser(q => $"state={Uri.EscapeDataString(q["state"])}&error=access_denied"));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => cancelled.SignInWithGoogleAsync());
        Assert.Equal("Google sign-in was cancelled.", error.Message);
    }

    [Fact]
    public async Task Explains_when_the_server_has_no_Google_sign_in_or_the_browser_cannot_open()
    {
        _server.Configured = false;
        var service = Service(PlayerApproves);
        Assert.False(await service.IsAvailableAsync());
        var notSetUp = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SignInWithGoogleAsync());
        Assert.Contains("isn't set up", notSetUp.Message);

        _server.Configured = true;
        var noBrowser = await Assert.ThrowsAsync<InvalidOperationException>(() => Service(_ => false).SignInWithGoogleAsync());
        Assert.Contains("browser", noBrowser.Message);
    }

    [Fact]
    public async Task Syncs_history_both_ways_and_uploads_only_what_changed()
    {
        var service = Service(PlayerApproves);
        await service.SignInWithGoogleAsync();
        var here = new SessionRecord("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "First Hand", DateTimeOffset.UtcNow.AddHours(-2), DateTimeOffset.UtcNow.AddHours(-1), "Completed", @"C:\Videos\first.mp4", null);
        await _store.SaveSessionAsync(here);
        _server.Remote["bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"] = new JsonObject
        {
            ["id"] = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb", ["gameTitle"] = "VTOL VR", ["startedAt"] = "2026-11-18T10:00:00.000Z", ["endedAt"] = "2026-11-18T11:00:00.000Z",
            ["status"] = "Completed", ["error"] = null, ["device"] = "LIVING-ROOM-PC",
        };

        Assert.Equal(1, await service.SyncSessionsAsync());
        var sessions = await _store.GetSessionsAsync();
        Assert.Equal(2, sessions.Count);
        Assert.Equal("LIVING-ROOM-PC", sessions.Single(s => s.GameTitle == "VTOL VR").Device);
        var uploaded = _server.Remote["aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"];
        Assert.Equal(Environment.MachineName.Length > 80 ? Environment.MachineName[..80] : Environment.MachineName, uploaded["device"]!.GetValue<string>());
        Assert.DoesNotContain("first.mp4", uploaded.ToJsonString()); // recordings stay on this PC
        Assert.NotNull(service.LastSyncedAt);

        // Nothing changed: nothing is uploaded again.
        _server.Uploads = 0;
        Assert.Equal(0, await service.SyncSessionsAsync());
        Assert.Equal(0, _server.Uploads);

        // A changed session is uploaded again; a deleted one is removed from the account too.
        await _store.SaveSessionAsync(here with { Status = "Failed", Error = "Encoder stopped" });
        await service.SyncSessionsAsync();
        Assert.Equal("Failed", _server.Remote["aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"]["status"]!.GetValue<string>());
        await service.DeleteSessionAsync("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
        Assert.False(_server.Remote.ContainsKey("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"));
    }

    [Fact]
    public async Task Uploads_large_histories_in_batches_the_server_accepts()
    {
        var service = Service(PlayerApproves);
        await service.SignInWithGoogleAsync();
        for (var i = 0; i < 120; i++)
            await _store.SaveSessionAsync(new SessionRecord($"s{i:D4}", new string('x', 200), DateTimeOffset.UtcNow.AddMinutes(-i), null, "Live", null, new string('e', 900)));
        await service.SyncSessionsAsync();
        Assert.Equal(120, _server.Remote.Count);
        Assert.True(_server.LargestBatch <= 50);
        Assert.All(_server.Remote.Values, s => { Assert.Equal(120, s["gameTitle"]!.GetValue<string>().Length); Assert.Equal(500, s["error"]!.GetValue<string>().Length); });
    }

    [Fact]
    public async Task Signing_out_or_an_ended_server_session_forgets_the_sign_in_and_deleting_keeps_local_history()
    {
        var service = Service(PlayerApproves);
        await service.SignInWithGoogleAsync();
        await service.SignOutAsync();
        Assert.Null(service.Player);
        Assert.Null(_store.Token);
        Assert.True(_server.LoggedOut);

        await service.SignInWithGoogleAsync();
        _server.Expire = true;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.SyncSessionsAsync());
        Assert.Null(service.Player);
        Assert.Null(_store.Token);

        _server.Expire = false;
        await service.SignInWithGoogleAsync();
        await _store.SaveSessionAsync(new SessionRecord("keep", "First Hand", DateTimeOffset.UtcNow, null, "Live", null, null));
        await service.DeleteAccountAsync();
        Assert.True(_server.Deleted);
        Assert.Null(service.Player);
        Assert.Single(await _store.GetSessionsAsync());
    }

    [Fact]
    public async Task Keeps_the_sign_in_when_the_server_is_unreachable_at_start()
    {
        await Service(PlayerApproves).SignInWithGoogleAsync();
        _server.Offline = true;
        var restarted = Service(_ => false);
        Assert.Equal("Test Player", (await restarted.RestoreAsync())?.Name);
    }

    [Fact]
    public async Task Refuses_a_server_that_is_not_public_HTTPS()
    {
        var service = new AccountService(_store, "http://insecure.example", _root, new HttpClient(_server));
        Assert.False(await service.IsAvailableAsync());
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.SignInWithGoogleAsync());
        Assert.Contains("server address", error.Message);
    }

    /// <summary>Keeps the sign-in token in memory, since Windows-protected storage is not available on test machines.</summary>
    private sealed class MemoryStore(LocalSettingsStore inner) : ISettingsStore
    {
        public string? Token;
        public Task<AppPreferences> LoadAsync(CancellationToken ct = default) => inner.LoadAsync(ct);
        public Task SaveAsync(AppPreferences p, CancellationToken ct = default) => inner.SaveAsync(p, ct);
        public Task<string?> GetStreamKeyAsync(CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task SaveStreamKeyAsync(string? key, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<SessionRecord>> GetSessionsAsync(CancellationToken ct = default) => inner.GetSessionsAsync(ct);
        public Task SaveSessionAsync(SessionRecord s, CancellationToken ct = default) => inner.SaveSessionAsync(s, ct);
        public Task DeleteSessionAsync(string id, CancellationToken ct = default) => inner.DeleteSessionAsync(id, ct);
        public Task<string?> GetAccountTokenAsync(CancellationToken ct = default) => Task.FromResult(Token);
        public Task SaveAccountTokenAsync(string? token, CancellationToken ct = default) { Token = token; return Task.CompletedTask; }
    }

    private sealed class FakeServer : HttpMessageHandler
    {
        public const string SessionToken = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQ";
        public bool Configured = true, VerifierMatched, LoggedOut, Deleted, Expire, Offline;
        public string? Challenge, RedirectUri, BrowserPage;
        public int Uploads, LargestBatch;
        public readonly Dictionary<string, JsonObject> Remote = new(StringComparer.Ordinal);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Offline) throw new HttpRequestException("No route to host");
            var path = request.RequestUri!.AbsolutePath;
            var method = request.Method.Method;
            if (path == "/v1/account/config") return Json(new { google = Configured ? new { clientId = ClientId } : null });
            if (path == "/v1/account/google" && method == "POST")
            {
                var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!;
                var verifier = body["codeVerifier"]!.GetValue<string>();
                var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                VerifierMatched = challenge == Challenge && body["code"]!.GetValue<string>() == "4/0AVG7fiQ-test-code";
                RedirectUri = body["redirectUri"]!.GetValue<string>();
                if (!VerifierMatched) return Json(new { error = "Google did not accept this sign-in." }, HttpStatusCode.Unauthorized);
                return Json(new { token = SessionToken, expiresAt = DateTimeOffset.UtcNow.AddDays(90), user = new { name = "Test Player", email = "player@example.com" } });
            }
            if (request.Headers.Authorization?.Parameter != SessionToken || Expire) return Json(new { error = "Your sign-in has expired. Sign in with Google again." }, HttpStatusCode.Unauthorized);
            if (path == "/v1/account" && method == "GET") return Json(new { user = new { name = "Test Player", email = "player@example.com" } });
            if (path == "/v1/account" && method == "DELETE") { Deleted = true; Remote.Clear(); return new HttpResponseMessage(HttpStatusCode.NoContent); }
            if (path == "/v1/account/logout") { LoggedOut = true; return new HttpResponseMessage(HttpStatusCode.NoContent); }
            if (path == "/v1/account/sessions" && method == "GET")
                return Json(new { sessions = Remote.Values.OrderByDescending(s => s["startedAt"]!.GetValue<string>()).ToArray() });
            if (path == "/v1/account/sessions" && method == "POST")
            {
                var sessions = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!["sessions"]!.AsArray();
                Uploads++; LargestBatch = Math.Max(LargestBatch, sessions.Count);
                if (sessions.Count is 0 or > 50) return Json(new { error = "Send 1 to 50 sessions at a time." }, HttpStatusCode.BadRequest);
                foreach (var s in sessions) Remote[s!["id"]!.GetValue<string>()] = s.DeepClone().AsObject();
                return Json(new { saved = sessions.Count });
            }
            if (path.StartsWith("/v1/account/sessions/", StringComparison.Ordinal) && method == "DELETE")
            { Remote.Remove(path["/v1/account/sessions/".Length..]); return new HttpResponseMessage(HttpStatusCode.NoContent); }
            return Json(new { error = "Route not found." }, HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json(object value, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = JsonContent.Create(value, options: new JsonSerializerOptions(JsonSerializerDefaults.Web)) };
    }
}
