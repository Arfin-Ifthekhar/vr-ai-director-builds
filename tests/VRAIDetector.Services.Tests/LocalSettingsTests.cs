using VRAIDetector.Core;
using VRAIDetector.Services;
using Xunit;

namespace VRAIDetector.Services.Tests;

public sealed class LocalSettingsTests
{
    [Fact]
    public async Task Corrupt_preferences_are_reported_instead_of_silently_replaced()
    {
        using var temp = new TempDirectory();
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "preferences.json"), "{broken");
        var store = new LocalSettingsStore(temp.Path);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync());
        Assert.Contains("damaged", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Cancelled_write_preserves_previous_preferences_and_leaves_no_temporary_file()
    {
        using var temp = new TempDirectory();
        var store = new LocalSettingsStore(temp.Path);
        var first = Preferences(temp.Path) with { BitrateKbps = 4200 };
        await store.SaveAsync(first);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.SaveAsync(first with { BitrateKbps = 6000 }, canceled.Token));
        Assert.Equal(4200, (await new LocalSettingsStore(temp.Path).LoadAsync()).BitrateKbps);
        Assert.Empty(Directory.GetFiles(temp.Path, "*.tmp"));
    }

    [Fact]
    public async Task Session_updates_replace_same_id_and_persist_real_timestamps()
    {
        using var temp = new TempDirectory();
        var store = new LocalSettingsStore(temp.Path);
        var started = new SessionRecord("id-1", "Game", DateTimeOffset.UtcNow, null, "Launched", null, null);
        await store.SaveSessionAsync(started);
        var ended = started with { EndedAt = started.StartedAt.AddMinutes(2), Status = "Stopped", RecordingPath = "recording.mkv" };
        await store.SaveSessionAsync(ended);
        var sessions = await new LocalSettingsStore(temp.Path).GetSessionsAsync();
        Assert.Single(sessions);
        Assert.Equal(ended, sessions[0]);
    }

    [Fact]
    public async Task Deleting_session_keeps_other_history_and_recording_file()
    {
        using var temp = new TempDirectory();
        var store = new LocalSettingsStore(temp.Path);
        var recording = Path.Combine(temp.Path, "recording.mkv");
        await File.WriteAllTextAsync(recording, "recorded video fixture");
        var first = new SessionRecord("delete-me", "First", DateTimeOffset.UtcNow.AddMinutes(-1), null, "Stopped", recording, null);
        var second = new SessionRecord("keep-me", "Second", DateTimeOffset.UtcNow, null, "Stopped", null, null);
        await store.SaveSessionAsync(first);
        await store.SaveSessionAsync(second);

        await store.DeleteSessionAsync(first.Id);

        Assert.Equal(new[] { second }, await new LocalSettingsStore(temp.Path).GetSessionsAsync());
        Assert.Equal("recorded video fixture", await File.ReadAllTextAsync(recording));
    }

    [Fact]
    public async Task Cancelled_session_deletion_preserves_history_and_leaves_no_temporary_file()
    {
        using var temp = new TempDirectory();
        var store = new LocalSettingsStore(temp.Path);
        var session = new SessionRecord("keep-me", "Game", DateTimeOffset.UtcNow, null, "Stopped", null, null);
        await store.SaveSessionAsync(session);
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.DeleteSessionAsync(session.Id, canceled.Token));

        Assert.Equal(new[] { session }, await new LocalSettingsStore(temp.Path).GetSessionsAsync());
        Assert.Empty(Directory.GetFiles(temp.Path, "*.tmp"));
    }

    [Fact]
    public async Task Director_presets_round_trip_and_reject_duplicate_or_invalid_values()
    {
        using var temp = new TempDirectory();
        var store = new LocalSettingsStore(temp.Path);
        var presets = new[]
        {
            new DirectorPreset("Race", "Action", 0.6, 2.5),
            new DirectorPreset("Scenic", "Calm", 3.0, 8.0)
        };
        var preferences = Preferences(temp.Path) with { DirectorPresets = presets };
        await store.SaveAsync(preferences);
        Assert.Equal(presets, (await new LocalSettingsStore(temp.Path).LoadAsync()).DirectorPresets);

        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(preferences with
        {
            DirectorPresets = [presets[0], presets[0] with { Name = "race" }]
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(preferences with
        {
            DirectorPresets = [presets[0] with { SmoothingSeconds = double.NaN }]
        }));
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(preferences with
        {
            DirectorPresets = [presets[0] with { MinimumShotSeconds = double.PositiveInfinity }]
        }));
        Assert.Equal(presets, (await store.LoadAsync()).DirectorPresets);
    }

    [Fact]
    public async Task Audio_processing_preferences_round_trip()
    {
        using var temp = new TempDirectory();
        var store = new LocalSettingsStore(temp.Path);
        var audio = new AudioProcessingPreferences
        {
            NoiseSuppression = true,
            NoiseGate = true,
            Compressor = false,
            Limiter = true
        };
        await store.SaveAsync(Preferences(temp.Path) with { AudioProcessing = audio });

        Assert.Equal(audio, (await new LocalSettingsStore(temp.Path).LoadAsync()).AudioProcessing);
    }

    [Fact]
    public async Task Non_windows_platform_never_writes_plaintext_stream_key()
    {
        if (OperatingSystem.IsWindows()) return;
        using var temp = new TempDirectory();
        var store = new LocalSettingsStore(temp.Path);
        await Assert.ThrowsAsync<PlatformNotSupportedException>(() => store.SaveStreamKeyAsync("test-secret"));
        Assert.False(File.Exists(Path.Combine(temp.Path, "stream-key.protected")));
    }

    [Fact]
    public async Task Settings_reject_relative_paths_and_nonpublic_catalog()
    {
        using var temp = new TempDirectory();
        var store = new LocalSettingsStore(temp.Path);
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(Preferences(temp.Path) with { ExportDirectory = "relative" }));
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(Preferences(temp.Path) with { CatalogUrl = "https://localhost/catalog" }));
    }

    internal static AppPreferences Preferences(string root) => new()
    {
        ExportDirectory = Path.Combine(root, "exports"), RecordingDirectory = Path.Combine(root, "records"),
        MediaRuntimeDirectory = Path.Combine(root, "runtime"), CatalogUrl = "https://catalog.example.com"
    };

    internal sealed class TempDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "vraid-settings-tests-" + Guid.NewGuid().ToString("N"));
        public TempDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
