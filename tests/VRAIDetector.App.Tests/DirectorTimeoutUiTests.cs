using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using VRAIDetector.Core;
using VRAIDetector.GameIntegration;
using VRAIDetector.Services;
using Xunit;
using static VRAIDetector.App.Tests.UiAuditTests;

namespace VRAIDetector.App.Tests;

/// <summary>VGun on the Windows PC (2026-11-20): its director didn't answer in time, and the app then never captured
/// the game's window, so there was no preview and going live was impossible. The capture must not depend on the director.
/// 2026-11-27 (0.4.10): the capture worked, but the launch still waited 60 seconds for the director and then showed a
/// dialog, so Go live was refused ("Launch game is still running") all that time. The launch now ends once the window is
/// captured, and the director connects in the background, retrying while the game runs.</summary>
public sealed class DirectorTimeoutUiTests
{
    private static T Field<T>(MainWindow window, string name) => (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    [AvaloniaFact]
    public async Task The_game_window_is_captured_and_go_live_is_free_while_the_director_keeps_trying()
    {
        var root = Path.Combine(Path.GetTempPath(), "vraid-timeout-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var media = new CapturingMedia();
        var director = new SilentDirector();
        var settings = new LocalSettingsStore(root);
        var services = new AppServices(new EmptyCatalog(), new GamePreparationService(), new GameLaunchService(), director, media, settings);
        var window = new MainWindow(services) { Width = 1440, Height = 1200 };
        try
        {
            window.Show();
            await Settle();
            var game = new PreparedGame("vguns-unity-vr", "VGun", root, Path.Combine(root, "VGun.exe"), "vguns-unity-vr", DateTimeOffset.UtcNow);
            var session = new GameSession(4242, "vraidetector-test", new string('A', 64), game);
            typeof(MainWindow).GetField("_gameSession", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, session);
            typeof(MainWindow).GetMethod("StartDirectorLink", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [session]);
            var capture = (Task)typeof(MainWindow).GetMethod("CaptureGameWindowAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, [session, CancellationToken.None])!;
            await capture.WaitAsync(TimeSpan.FromSeconds(5)); // the launch's own work ends without waiting for the director
            await Settle();

            Assert.Equal("VGun", media.Captured?.Title); // captured although the director never connected
            Assert.Empty(window.OwnedWindows);           // and no dialog stands in the way of Go live
            Assert.False(Field<bool>(window, "_busy"));
            Assert.Equal("DirectorUnavailable", Field<string>(window, "_phase"));

            // It keeps trying in the background, but writes the same failure to the log only once.
            for (var i = 0; i < 80 && director.Attempts < 2; i++) await Task.Delay(50);
            Assert.True(director.Attempts >= 2, $"expected a retry, saw {director.Attempts} attempt(s)");
            var log = services.Log.Export();
            Assert.Single(log.Split('\n'), l => l.Contains("AI director: Didn't connect", StringComparison.Ordinal));
            Assert.Contains("ERROR    AI director: Didn't connect: The game didn't answer within 60 seconds. (TimeoutException). Still trying in the background.", log);
            Assert.Contains("INFO     Capture: Capturing the window of VGun.", log);
            var notices = Field<System.Collections.IList>(window, "_notifications");
            Assert.Contains(notices.Cast<object>(), n => n.ToString()!.Contains("VGun's AI director hasn't connected yet", StringComparison.Ordinal));

            // Stopping the game stops the attempts.
            await (Task)typeof(MainWindow).GetMethod("StopDirectorLinkAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
            var after = director.Attempts;
            await Task.Delay(TimeSpan.FromSeconds(2.5)); // longer than the 2-second retry delay
            Assert.Equal(after, director.Attempts);

            Show(window, "settings", "_settingsTab", "Log history");
            await Settle();
            var logTexts = Texts(window);
            Assert.Contains("Log history", logTexts);
            Assert.Contains(logTexts, t => t.StartsWith("AI director: Didn't connect", StringComparison.Ordinal));
            typeof(MainWindow).GetField("_logProblemsOnly", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true);
            Show(window, "settings", "_settingsTab", "Log history");
            await Settle();
            Assert.DoesNotContain(Texts(window), t => t.StartsWith("Capture: Capturing", StringComparison.Ordinal));
            Assert.Contains(Texts(window), t => t.StartsWith("AI director: Didn't connect", StringComparison.Ordinal));
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }

    [Fact]
    public void Go_live_says_which_part_is_missing()
    {
        var ready = new MediaDiagnostics(true, true, true, "NVENC", []);
        Assert.Contains("no picture from the game", UiReadiness.OutputBlocker(true, ready, new MediaStatistics(false, false, false, 0, 0, 0, 0, 0, null)), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("hardware video encoder", UiReadiness.OutputBlocker(true, ready with { HardwareEncoderAvailable = false }, null));
        Assert.Null(UiReadiness.OutputBlocker(true, ready, new MediaStatistics(true, false, false, 30, 0, 0, 0, 0, null)));
    }

    private sealed class SilentDirector : IDirectorClient
    {
        private int _attempts;
        public int Attempts => Volatile.Read(ref _attempts);
        public event EventHandler<DirectorTelemetry>? TelemetryChanged { add { } remove { } }
        public Task ConnectAsync(GameSession session, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _attempts);
            return Task.FromException(new TimeoutException("The game didn't answer within 60 seconds."));
        }
        public Task SendAsync(DirectorCommand command, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DisconnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class EmptyCatalog : ICatalogService
    {
        public Task<CatalogSnapshot> GetCatalogAsync(CancellationToken cancellationToken = default) => Task.FromResult(new CatalogSnapshot([], DateTimeOffset.UtcNow, false));
        public Task<CreatorSession> LoginAsync(string username, string password, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task AddGameAsync(GameManifest game, CreatorSession session, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LogoutAsync(CreatorSession session, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class CapturingMedia : IMediaEngine
    {
        public CaptureTarget? Captured { get; private set; }
        public event EventHandler<MediaStatistics>? StatisticsChanged { add { } remove { } }
        public Task<MediaDiagnostics> InitializeAsync(MediaConfiguration configuration, CancellationToken cancellationToken = default) => Task.FromResult(new MediaDiagnostics(false, false, false, "", []));
        public Task<IReadOnlyList<CaptureTarget>> GetCaptureTargetsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<CaptureTarget>>([new CaptureTarget("vgun-window", "VGun", "VGun.exe", 4242)]);
        public Task<IReadOnlyList<AudioDevice>> GetAudioDevicesAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<AudioDevice>>([]);
        public Task SetCaptureTargetAsync(CaptureTarget target, CancellationToken cancellationToken = default) { Captured = target; return Task.CompletedTask; }
        public Task SetMicrophoneAsync(string? deviceId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetAudioLevelsAsync(float gameVolume, bool gameMuted, float microphoneVolume, bool microphoneMuted, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void AttachPreview(nint windowHandle, int width, int height) { }
        public void ResizePreview(int width, int height) { }
        public void DetachPreview() { }
        public Task StartStreamingAsync(StreamDestination destination, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task StopStreamingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<string> StartRecordingAsync(CancellationToken cancellationToken = default) => Task.FromResult("recording.mkv");
        public Task StopRecordingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
