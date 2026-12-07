using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VRAIDetector.Core;

namespace VRAIDetector.Services;

public sealed class LocalSettingsStore : ISettingsStore
{
    public string DataDirectory { get; }
    private readonly AppPreferences _defaults;
    private readonly SemaphoreSlim _gate = new(1, 1);
    // The data folder and DPAPI entropy keep the original product name so settings and the saved
    // stream key from earlier "VR AI Detector" installs stay readable after the rename.
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("VR-AI-Detector.stream-key.v1");
    public LocalSettingsStore(string? dataDirectory = null, string? defaultCatalogUrl = null)
    {
        if (!string.IsNullOrEmpty(defaultCatalogUrl) && !ManifestValidator.IsPublicHttpsUrl(defaultCatalogUrl)) throw new ArgumentException("Invalid built-in catalog endpoint.");
        _defaults = new AppPreferences { CatalogUrl = defaultCatalogUrl ?? "" };
        DataDirectory = dataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VR AI Detector");
        Directory.CreateDirectory(DataDirectory);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(DataDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public async Task<AppPreferences> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var preferences = await ReadAsync<AppPreferences>("preferences.json", cancellationToken) ?? _defaults;
            // Settings saved by older versions keep the catalog address they had then. A blank address, or one that no
            // longer exists, is replaced with the built-in one, or the library stays empty and the app can't reach any catalog.
            if ((string.IsNullOrEmpty(preferences.CatalogUrl) || IsRetiredCatalog(preferences.CatalogUrl)) && !string.IsNullOrEmpty(_defaults.CatalogUrl))
                preferences = preferences with { CatalogUrl = _defaults.CatalogUrl };
            // Every save writes the video engine folder, so settings from an earlier install (another folder, a portable
            // copy, or the old "VR AI Detector" name) would keep loading that install's engine, or a folder that's gone.
            if (IsStaleRuntimeFolder(preferences.MediaRuntimeDirectory, _defaults.MediaRuntimeDirectory))
                preferences = preferences with { MediaRuntimeDirectory = _defaults.MediaRuntimeDirectory };
            try { ValidatePreferences(preferences); }
            catch (ArgumentException ex) { throw new InvalidDataException("Saved preferences contain invalid values. " + ex.Message); }
            return preferences;
        }
        finally { _gate.Release(); }
    }

    /// <summary>A saved video engine folder that belongs to another install (an app folder's own "media-runtime"
    /// that isn't this one) or no longer holds the engine.</summary>
    internal static bool IsStaleRuntimeFolder(string? saved, string current)
    {
        if (string.IsNullOrWhiteSpace(saved) || string.Equals(Path.GetFullPath(saved).TrimEnd('\\', '/'), Path.GetFullPath(current).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) return false;
        var anotherInstall = string.Equals(Path.GetFileName(saved.TrimEnd('\\', '/')), "media-runtime", StringComparison.OrdinalIgnoreCase);
        var engineMissing = !File.Exists(Path.Combine(saved, "bin", "64bit", "obs.dll"));
        return anotherInstall || engineMissing;
    }

    /// <summary>Catalog services that earlier versions used and that have since been shut down.</summary>
    private static readonly string[] RetiredCatalogHosts = ["vr-ai-detector-catalog.vr-ai-detector-catalog.workers.dev", "download.vr-ai-detector-catalog.workers.dev"];
    internal static bool IsRetiredCatalog(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && RetiredCatalogHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase);

    public async Task SaveAsync(AppPreferences preferences, CancellationToken cancellationToken = default)
    {
        ValidatePreferences(preferences);
        await _gate.WaitAsync(cancellationToken);
        try { await WriteAsync("preferences.json", preferences, cancellationToken); }
        finally { _gate.Release(); }
    }

    private static void ValidatePreferences(AppPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        if (preferences.AudioProcessing is null) throw new ArgumentException("Audio processing settings are required.");
        if (preferences.DirectorPresets is null || preferences.DirectorPresets.Length > 100 || preferences.DirectorPresets.Any(p => p is null || string.IsNullOrWhiteSpace(p.Name) || p.Name.Length > 80 || p.Style is not ("Balanced" or "Action" or "Calm") || !double.IsFinite(p.SmoothingSeconds) || p.SmoothingSeconds is < 0 or > 10 || !double.IsFinite(p.MinimumShotSeconds) || p.MinimumShotSeconds is < 0 or > 30) || preferences.DirectorPresets.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != preferences.DirectorPresets.Length)
            throw new ArgumentException("Director presets contain invalid or duplicate values.");
        if (preferences.BitrateKbps is < 1000 or > 20000) throw new ArgumentException("Video bitrate must be 1,000–20,000 Kbps.");
        if (!string.IsNullOrEmpty(preferences.CatalogUrl) && !ManifestValidator.IsPublicHttpsUrl(preferences.CatalogUrl)) throw new ArgumentException("Catalog URL must be a public HTTPS address.");
        foreach (var path in new[] { preferences.ExportDirectory, preferences.RecordingDirectory, preferences.MediaRuntimeDirectory })
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) throw new ArgumentException("Storage and runtime folders must use absolute paths.");
        if (!Uri.TryCreate(preferences.StreamServerUrl, UriKind.Absolute, out var server) || server.Scheme != "rtmps" || !string.IsNullOrEmpty(server.UserInfo)) throw new ArgumentException("Streaming server must use RTMPS.");
    }

    public async Task<string?> GetStreamKeyAsync(CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(DataDirectory, "stream-key.protected");
        if (!File.Exists(path)) return null;
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Saved stream keys are protected by Windows. Enter the key on your Windows PC.");
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (new FileInfo(path).Length > 16384) throw new InvalidDataException("Saved stream key is invalid.");
            var ciphertext = await File.ReadAllBytesAsync(path, cancellationToken);
            var plaintext = ProtectedData.Unprotect(ciphertext, Entropy, DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(plaintext); }
            finally { CryptographicOperations.ZeroMemory(plaintext); }
        }
        catch (CryptographicException) { throw new InvalidOperationException("The saved stream key cannot be unlocked for this Windows account. Please enter it again."); }
        finally { _gate.Release(); }
    }

    public async Task SaveStreamKeyAsync(string? streamKey, CancellationToken cancellationToken = default)
    {
        if (streamKey?.Length > 4096) throw new ArgumentException("Stream key is too long.");
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var path = Path.Combine(DataDirectory, "stream-key.protected");
            if (string.IsNullOrWhiteSpace(streamKey)) { File.Delete(path); return; }
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Secure stream-key storage is available on Windows. No key was saved on this Mac.");
            var bytes = Encoding.UTF8.GetBytes(streamKey.Trim());
            try { await AtomicWriteAsync(path, ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser), cancellationToken); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        finally { _gate.Release(); }
    }

    private static readonly byte[] AccountEntropy = Encoding.UTF8.GetBytes("VR-AI-Director.account-token.v1");

    public async Task<string?> GetAccountTokenAsync(CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(DataDirectory, "account-token.protected");
        if (!File.Exists(path) || !OperatingSystem.IsWindows()) return null;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (new FileInfo(path).Length > 4096) return null;
            var plaintext = ProtectedData.Unprotect(await File.ReadAllBytesAsync(path, cancellationToken), AccountEntropy, DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(plaintext); }
            finally { CryptographicOperations.ZeroMemory(plaintext); }
        }
        // A sign-in saved by another Windows user cannot be read; the player signs in again.
        catch (CryptographicException) { return null; }
        finally { _gate.Release(); }
    }

    public async Task SaveAccountTokenAsync(string? token, CancellationToken cancellationToken = default)
    {
        if (token?.Length > 512) throw new ArgumentException("Sign-in token is too long.");
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var path = Path.Combine(DataDirectory, "account-token.protected");
            if (string.IsNullOrEmpty(token)) { File.Delete(path); return; }
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Signing in is available on Windows.");
            var bytes = Encoding.UTF8.GetBytes(token);
            try { await AtomicWriteAsync(path, ProtectedData.Protect(bytes, AccountEntropy, DataProtectionScope.CurrentUser), cancellationToken); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<SessionRecord>> GetSessionsAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try { return await ReadSessionsAsync(cancellationToken); }
        finally { _gate.Release(); }
    }

    public async Task SaveSessionAsync(SessionRecord session, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var sessions = (await ReadSessionsAsync(cancellationToken)).Where(x => x.Id != session.Id).Append(session).OrderByDescending(x => x.StartedAt).Take(1000).ToArray();
            await WriteAsync("sessions.json", sessions, cancellationToken);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Saves several sessions with a single write.</summary>
    public async Task SaveSessionsAsync(IReadOnlyCollection<SessionRecord> sessions, CancellationToken cancellationToken = default)
    {
        if (sessions.Count == 0) return;
        var ids = sessions.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var merged = (await ReadSessionsAsync(cancellationToken)).Where(x => !ids.Contains(x.Id)).Concat(sessions)
                .OrderByDescending(x => x.StartedAt).Take(1000).ToArray();
            await WriteAsync("sessions.json", merged, cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task DeleteSessionAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) throw new ArgumentException("Session ID is required.");
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var records = await ReadSessionsAsync(cancellationToken);
            await WriteAsync("sessions.json", records.Where(r => r.Id != sessionId).ToArray(), cancellationToken);
        }
        finally { _gate.Release(); }
    }

    private async Task<SessionRecord[]> ReadSessionsAsync(CancellationToken ct)
    {
        var records = await ReadAsync<SessionRecord[]>("sessions.json", ct) ?? [];
        if (records.Length > 1000 || records.Any(r => r is null || string.IsNullOrWhiteSpace(r.Id) || string.IsNullOrWhiteSpace(r.Status)))
            throw new InvalidDataException("Session history contains invalid records.");
        return records;
    }

    private async Task<T?> ReadAsync<T>(string name, CancellationToken ct)
    {
        var path = Path.Combine(DataDirectory, name);
        if (!File.Exists(path)) return default;
        if (new FileInfo(path).Length > 10 * 1024 * 1024) throw new InvalidDataException($"{name} is too large to load safely.");
        try { return JsonSerializer.Deserialize<T>(await File.ReadAllTextAsync(path, ct), Serialization.Json); }
        catch (JsonException) { throw new InvalidDataException($"{name} is damaged. Restore it from a backup or move it out of the application data folder."); }
    }
    private Task WriteAsync<T>(string name, T value, CancellationToken ct) => AtomicWriteAsync(Path.Combine(DataDirectory, name), JsonSerializer.SerializeToUtf8Bytes(value, Serialization.Json), ct);
    internal static async Task AtomicWriteAsync(string path, byte[] contents, CancellationToken ct)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, contents, ct);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            ct.ThrowIfCancellationRequested();
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
