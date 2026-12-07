using System.Security.Cryptography;
using System.Text;
using VRAIDetector.Core;
using VRAIDetector.Services;
using Xunit;

namespace VRAIDetector.Services.Tests;

/// <summary>Runs only when VRAID_E2E_SERVER points at backend/scripts/e2e-account-server.mjs (scripts/e2e-account.sh does this).</summary>
public sealed class E2EFactAttribute : FactAttribute
{
    public E2EFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VRAID_E2E_SERVER")))
            Skip = "Set VRAID_E2E_SERVER (run scripts/e2e-account.sh) to run the account end-to-end test.";
    }
}

/// <summary>Two PCs and the real Worker with a local D1 database: sign in through the simulated browser, sync history
/// both ways, keep accounts apart, and delete the account.</summary>
public sealed class AccountEndToEndTests : IDisposable
{
    private readonly List<string> _folders = [];

    public void Dispose() { foreach (var folder in _folders) try { Directory.Delete(folder, true); } catch (IOException) { } }

    private sealed class Pc(string root) : ISettingsStore
    {
        private readonly LocalSettingsStore _inner = new(root);
        public string? Token;
        public Task<AppPreferences> LoadAsync(CancellationToken ct = default) => _inner.LoadAsync(ct);
        public Task SaveAsync(AppPreferences p, CancellationToken ct = default) => _inner.SaveAsync(p, ct);
        public Task<string?> GetStreamKeyAsync(CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task SaveStreamKeyAsync(string? key, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<SessionRecord>> GetSessionsAsync(CancellationToken ct = default) => _inner.GetSessionsAsync(ct);
        public Task SaveSessionAsync(SessionRecord s, CancellationToken ct = default) => _inner.SaveSessionAsync(s, ct);
        public Task DeleteSessionAsync(string id, CancellationToken ct = default) => _inner.DeleteSessionAsync(id, ct);
        public Task<string?> GetAccountTokenAsync(CancellationToken ct = default) => Task.FromResult(Token);
        public Task SaveAccountTokenAsync(string? token, CancellationToken ct = default) { Token = token; return Task.CompletedTask; }
    }

    private (AccountService Service, Pc Store) NewPc(string googleAccount)
    {
        var root = Path.Combine(Path.GetTempPath(), "vraid-e2e-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        _folders.Add(root);
        var store = new Pc(root);
        // The player picks this Google account; "Google" returns a code carrying the PKCE challenge to the app's listener.
        bool Browser(Uri uri)
        {
            var query = uri.Query.TrimStart('?').Split('&').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
            var code = $"e2e.{googleAccount}.{query["code_challenge"]}";
            _ = Task.Run(async () => { using var http = new HttpClient(); await http.GetAsync($"{query["redirect_uri"]}?state={Uri.EscapeDataString(query["state"])}&code={Uri.EscapeDataString(code)}"); });
            return true;
        }
        var server = new Uri(Environment.GetEnvironmentVariable("VRAID_E2E_SERVER")!);
        return (new AccountService(store, server, root, new HttpClient(), "https://accounts.google.test/o/oauth2/v2/auth", Browser, TimeSpan.FromSeconds(20)), store);
    }

    [E2EFact]
    public async Task Two_PCs_share_history_through_the_real_server()
    {
        var player = "e2e" + Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
        var (gamingPc, gamingStore) = NewPc(player);
        Assert.True(await gamingPc.IsAvailableAsync());
        var signedIn = await gamingPc.SignInWithGoogleAsync();
        Assert.Equal($"Player {player}", signedIn.Name);
        Assert.Equal($"{player}@example.com", signedIn.Email);

        await gamingStore.SaveSessionAsync(new SessionRecord("first-hand-1", "First Hand", DateTimeOffset.UtcNow.AddHours(-2), DateTimeOffset.UtcNow.AddHours(-1), "Completed", @"C:\Videos\a.mp4", null));
        await gamingStore.SaveSessionAsync(new SessionRecord("h3vr-1", "Hot Dogs, Horseshoes & Hand Grenades", DateTimeOffset.UtcNow.AddMinutes(-30), null, "Live", null, null));
        Assert.Equal(0, await gamingPc.SyncSessionsAsync());

        // The same Google account on a second PC sees both sessions.
        var (laptop, laptopStore) = NewPc(player);
        await laptop.SignInWithGoogleAsync();
        Assert.Equal(2, await laptop.SyncSessionsAsync());
        var onLaptop = await laptopStore.GetSessionsAsync();
        Assert.Equal(["h3vr-1", "first-hand-1"], onLaptop.OrderByDescending(s => s.StartedAt).Select(s => s.Id));
        Assert.All(onLaptop, s => Assert.Null(s.RecordingPath));

        // The session that was live finishes on the first PC; the change reaches the laptop's account copy.
        await gamingStore.SaveSessionAsync(new SessionRecord("h3vr-1", "Hot Dogs, Horseshoes & Hand Grenades", DateTimeOffset.UtcNow.AddMinutes(-30), DateTimeOffset.UtcNow, "Completed", null, null));
        await gamingPc.SyncSessionsAsync();

        // Another Google account sees none of it.
        var (stranger, strangerStore) = NewPc("other" + player);
        await stranger.SignInWithGoogleAsync();
        Assert.Equal(0, await stranger.SyncSessionsAsync());
        Assert.Empty(await strangerStore.GetSessionsAsync());

        // Deleting the account on one PC ends the sign-in on the other.
        await gamingPc.DeleteAccountAsync();
        Assert.Null(gamingPc.Player);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => laptop.SyncSessionsAsync());
        Assert.Null(laptop.Player);
        Assert.Null(laptopStore.Token);
        // Signing in again starts a fresh, empty account.
        var (again, _) = NewPc(player);
        await again.SignInWithGoogleAsync();
        Assert.Equal(0, await again.SyncSessionsAsync());
    }
}
