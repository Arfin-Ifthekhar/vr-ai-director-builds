using System.Reflection;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.Media;
using Avalonia.VisualTree;
using VRAIDetector.App;
using VRAIDetector.Core;
using VRAIDetector.GameIntegration;
using VRAIDetector.Media;
using VRAIDetector.Services;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(VRAIDetector.App.Tests.UiTestApplication))]

namespace VRAIDetector.App.Tests;

public sealed class UiTestApplication : Application
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<UiTestApplication>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    public override void Initialize() => Styles.Add(new FluentTheme());
}

public sealed class HeadlessUiTests
{
    [AvaloniaFact]
    public async Task Empty_studio_renders_and_telemetry_does_not_rebuild_page()
    {
        var root = Path.Combine(Path.GetTempPath(), "vraid-ui-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var settings = new LocalSettingsStore(root);
            var director = new TestDirector();
            var services = new AppServices(new CatalogService(settings), new GamePreparationService(),
                new GameLaunchService(), director, new EmbeddedMediaEngine(), settings);
            var window = new MainWindow(services);
            var screenshotPrefix = Environment.GetEnvironmentVariable("VRAID_UI_SCREENSHOT_PREFIX");
            var screenshotWidth = int.TryParse(Environment.GetEnvironmentVariable("VRAID_UI_SCREENSHOT_WIDTH"), out var requestedWidth)
                ? Math.Clamp(requestedWidth, 560, 1536) : 1536;
            if (!string.IsNullOrWhiteSpace(screenshotPrefix)) { window.Width = screenshotWidth; window.Height = screenshotWidth < 1000 ? 900 : 1577; }
            window.Show();
            await Dispatcher.UIThread.InvokeAsync(() => { });
            await Task.Delay(100);
            var topbar = (Grid)typeof(MainWindow).GetField("_topbar", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            Assert.Equal((byte)153, ((SolidColorBrush)topbar.Background!).Color.A);
            var bitmap = window.CaptureRenderedFrame();
            Assert.NotNull(bitmap);
            var screenshot = Environment.GetEnvironmentVariable("VRAID_UI_SCREENSHOT");
            if (!string.IsNullOrWhiteSpace(screenshot)) bitmap.Save(screenshot);
            if (!string.IsNullOrWhiteSpace(screenshotPrefix))
            {
                var navigate = typeof(MainWindow).GetMethod("Navigate", BindingFlags.Instance | BindingFlags.NonPublic)!;
                foreach (var (page, height) in new[]
                {
                    ("studio", 1577), ("library", 1511), ("director", 1541), ("audio", 1299),
                    ("broadcast", 1299), ("sessions", 1299), ("health", 1518), ("settings", 1313)
                })
                {
                    window.Height = screenshotWidth < 1000 ? 900 : height;
                    navigate.Invoke(window, [page]);
                    await Dispatcher.UIThread.InvokeAsync(() => { });
                    var frame = window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    frame.Save(screenshotPrefix + "-" + page + ".png");
                }
                foreach (var (page, tabField, tab, height, filename) in new[]
                {
                    ("director", "_directorTab", "Presets", 1299, "presets"),
                    ("audio", "_audioTab", "Processing", 1299, "processing")
                })
                {
                    typeof(MainWindow).GetField(tabField, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, tab);
                    window.Height = screenshotWidth < 1000 ? 900 : height;
                    navigate.Invoke(window, [page]);
                    await Dispatcher.UIThread.InvokeAsync(() => { });
                    var frame = window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    frame.Save(screenshotPrefix + "-" + filename + ".png");
                }
                navigate.Invoke(window, ["studio"]);
            }

            var contentField = typeof(MainWindow).GetField("_content", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var content = (ContentControl)contentField.GetValue(window)!;
            var original = content.Content;
            director.Raise(new DirectorTelemetry(true, true, "Test scene", "Wide", "Balanced", 1, 30, 1280, 720, null, null));
            await Dispatcher.UIThread.InvokeAsync(() => { });
            Assert.Same(original, content.Content);
            window.Close();
            await Dispatcher.UIThread.InvokeAsync(() => { });
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    public async Task Applying_a_saved_preset_sends_only_its_three_supported_director_commands()
    {
        var root = Path.Combine(Path.GetTempPath(), "vraid-ui-preset-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var settings = new LocalSettingsStore(root);
            var director = new TestDirector();
            var services = new AppServices(new CatalogService(settings), new GamePreparationService(),
                new GameLaunchService(), director, new EmbeddedMediaEngine(), settings);
            var window = new MainWindow(services);
            window.Show();
            await Task.Delay(100);
            director.Raise(new DirectorTelemetry(true, true, "Arena", "Wide", "Balanced", 1, 30, 1280, 720, null, null));
            await Dispatcher.UIThread.InvokeAsync(() => { });

            var preset = new DirectorPreset("Calm cuts", "Calm", 1.4, 6.5);
            var method = typeof(MainWindow).GetMethod("ApplyDirectorPresetAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await (Task)method.Invoke(window, [preset])!;

            Assert.Equal(3, director.Commands.Count);
            Assert.Equal(new DirectorCommand(DirectorCommandKind.SetStyle, "Calm"), director.Commands[0]);
            Assert.Equal(new DirectorCommand(DirectorCommandKind.SetSmoothing, Number: 1.4), director.Commands[1]);
            Assert.Equal(new DirectorCommand(DirectorCommandKind.SetMinimumShotSeconds, Number: 6.5), director.Commands[2]);
            window.Close();
            await Dispatcher.UIThread.InvokeAsync(() => { });
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    public async Task Changed_encoder_diagnostics_refresh_health_without_rebuilding_studio_preview()
    {
        var root = Path.Combine(Path.GetTempPath(), "vraid-ui-encoder-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var settings = new LocalSettingsStore(root);
            var media = new BlockingMediaEngine();
            var services = new AppServices(new CatalogService(settings), new GamePreparationService(),
                new GameLaunchService(), new TestDirector(), media, settings);
            var window = new MainWindow(services);
            window.Show();
            await Task.Delay(100);
            var content = (ContentControl)typeof(MainWindow).GetField("_content", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            var studioContent = content.Content;
            var amf = new MediaDiagnostics(true, true, true, "AMD AMF", ["Registered candidate"]);
            var packet = new MediaStatistics(true, false, false, double.NaN, 0, double.NaN, float.NaN, float.NaN, null)
            { Diagnostics = amf };
            media.Raise(packet);
            await Dispatcher.UIThread.InvokeAsync(() => { });
            Assert.Same(studioContent, content.Content);

            var navigate = typeof(MainWindow).GetMethod("Navigate", BindingFlags.Instance | BindingFlags.NonPublic)!;
            navigate.Invoke(window, ["health"]);
            await Dispatcher.UIThread.InvokeAsync(() => { });
            Assert.NotNull(window.CaptureRenderedFrame());
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Initialized: AMD AMF");
            var healthContent = content.Content;
            media.Raise(packet with { Diagnostics = new MediaDiagnostics(true, true, true, "AMD AMF", ["Registered candidate"]) });
            await Dispatcher.UIThread.InvokeAsync(() => { });
            Assert.Same(healthContent, content.Content);

            media.Raise(packet with { Diagnostics = new MediaDiagnostics(true, true, true, "Intel QSV", ["Encoder initialized"]) });
            await Dispatcher.UIThread.InvokeAsync(() => { });
            Assert.NotNull(window.CaptureRenderedFrame());
            Assert.NotSame(healthContent, content.Content);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Initialized: Intel QSV");
            window.Close();
            await Dispatcher.UIThread.InvokeAsync(() => { });
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    public async Task Update_check_shows_real_results_and_does_not_rebuild_studio_after_navigation()
    {
        var root = Path.Combine(Path.GetTempPath(), "vraid-ui-update-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var settings = new LocalSettingsStore(root);
            var updates = new TestUpdateService();
            var services = new AppServices(new CatalogService(settings), new GamePreparationService(),
                new GameLaunchService(), new TestDirector(), new BlockingMediaEngine(), settings) { Updates = updates };
            var window = new MainWindow(services);
            var updateScreenshotPrefix = Environment.GetEnvironmentVariable("VRAID_UPDATE_SCREENSHOT_PREFIX");
            if (!string.IsNullOrWhiteSpace(updateScreenshotPrefix)) { window.Width = 1536; window.Height = 1313; }
            window.Show();
            await Task.Delay(100);
            var navigate = typeof(MainWindow).GetMethod("Navigate", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var check = typeof(MainWindow).GetMethod("CheckForUpdatesAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var content = (ContentControl)typeof(MainWindow).GetField("_content", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            navigate.Invoke(window, ["settings"]);
            if (!string.IsNullOrWhiteSpace(updateScreenshotPrefix))
            {
                var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                frame.Save(updateScreenshotPrefix + "-before.png");
            }

            updates.Handler = _ => Task.FromResult(new AppUpdateInfo("0.1.1", false, null, null));
            await (Task)check.Invoke(window, [])!;
            Assert.NotNull(window.CaptureRenderedFrame());
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("Up to date") == true);
            if (!string.IsNullOrWhiteSpace(updateScreenshotPrefix))
            {
                var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                frame.Save(updateScreenshotPrefix + "-uptodate.png");
            }

            updates.Handler = _ => Task.FromResult(new AppUpdateInfo("0.2.0", true,
                "https://updates.example.org/VR-AI-Detector-0.2.0.exe", null));
            await (Task)check.Invoke(window, [])!;
            Assert.NotNull(window.CaptureRenderedFrame());
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("Version 0.2.0 is available") == true);
            Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => (b.Content as TextBlock)?.Text == "Download update");

            updates.Handler = _ => Task.FromResult(new AppUpdateInfo("0.2.0", true, null, null));
            await (Task)check.Invoke(window, [])!;
            Assert.NotNull(window.CaptureRenderedFrame());
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("installer is not published yet") == true);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b => (b.Content as TextBlock)?.Text == "Download update");

            updates.Handler = _ => Task.FromException<AppUpdateInfo>(new HttpRequestException("Network offline"));
            await (Task)check.Invoke(window, [])!;
            Assert.NotNull(window.CaptureRenderedFrame());
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.Contains("Network offline") == true);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b => (b.Content as TextBlock)?.Text == "Download update");

            var pending = new TaskCompletionSource<AppUpdateInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
            updates.Handler = _ => pending.Task;
            var running = (Task)check.Invoke(window, [])!;
            Assert.NotNull(window.CaptureRenderedFrame());
            Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b =>
                (b.Content as TextBlock)?.Text == "Checking…" && !b.IsEnabled);
            navigate.Invoke(window, ["studio"]);
            var studioContent = content.Content;
            pending.SetResult(new AppUpdateInfo("0.2.0", true, null, null));
            await running;
            await Dispatcher.UIThread.InvokeAsync(() => { });
            Assert.Same(studioContent, content.Content);
            window.Close();
            await Dispatcher.UIThread.InvokeAsync(() => { });
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    public async Task Closing_waits_for_stream_stop_before_disposing_media()
    {
        var root = Path.Combine(Path.GetTempPath(), "vraid-ui-close-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var settings = new LocalSettingsStore(root);
            var media = new BlockingMediaEngine();
            var services = new AppServices(new CatalogService(settings), new GamePreparationService(),
                new GameLaunchService(), new TestDirector(), media, settings);
            var window = new MainWindow(services);
            window.Show();
            await Task.Delay(50);
            typeof(MainWindow).GetField("_streaming", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true);
            window.Close();
            await media.StopEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.True(window.IsVisible);
            Assert.False(media.Disposed);
            media.ReleaseStop();
            await Task.Delay(100);
            Assert.False(window.IsVisible);
            Assert.True(media.Disposed);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [AvaloniaFact]
    public async Task Slow_native_media_startup_keeps_ui_responsive_and_close_waits_for_cleanup()
    {
        var root = Path.Combine(Path.GetTempPath(), "vraid-ui-startup-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var settings = new LocalSettingsStore(root);
            var media = new BlockingInitializeMediaEngine();
            var services = new AppServices(new CatalogService(settings), new GamePreparationService(),
                new GameLaunchService(), new TestDirector(), media, settings);
            var window = new MainWindow(services);
            var elapsed = Stopwatch.StartNew();
            window.Show();
            Assert.True(elapsed.Elapsed < TimeSpan.FromSeconds(1.5), "Window.Show blocked on native media initialization.");
            await media.InitializeEntered.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(42, await Dispatcher.UIThread.InvokeAsync(() => 42));
            var content = (ContentControl)typeof(MainWindow).GetField("_content", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            var studioContent = content.Content;

            window.Close();
            Assert.True(window.IsVisible);
            Assert.False(media.Disposed);
            media.ReleaseInitialization();
            await Task.Delay(100);
            Assert.False(window.IsVisible);
            Assert.True(media.Disposed);
            Assert.Same(studioContent, content.Content);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    internal sealed class TestDirector : IDirectorClient
    {
        public event EventHandler<DirectorTelemetry>? TelemetryChanged;
        public List<DirectorCommand> Commands { get; } = [];
        public void Raise(DirectorTelemetry telemetry) => TelemetryChanged?.Invoke(this, telemetry);
        public Task ConnectAsync(GameSession session, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SendAsync(DirectorCommand command, CancellationToken cancellationToken = default)
        { Commands.Add(command); return Task.CompletedTask; }
        public Task DisconnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class TestUpdateService : IAppUpdateService
    {
        public Func<CancellationToken, Task<AppUpdateInfo>> Handler { get; set; } = _ =>
            Task.FromResult(new AppUpdateInfo("0.1.1", false, null, null));
        public Task<AppUpdateInfo> CheckAsync(CancellationToken cancellationToken = default) => Handler(cancellationToken);
    }

    private class BlockingMediaEngine : IMediaEngine
    {
        private readonly TaskCompletionSource _stopRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource StopEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Disposed { get; private set; }
        public event EventHandler<MediaStatistics>? StatisticsChanged;
        public void Raise(MediaStatistics statistics) => StatisticsChanged?.Invoke(this, statistics);
        public virtual Task<MediaDiagnostics> InitializeAsync(MediaConfiguration configuration, CancellationToken cancellationToken = default)
            => Task.FromResult(new MediaDiagnostics(false, false, false, "", []));
        public Task<IReadOnlyList<CaptureTarget>> GetCaptureTargetsAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<CaptureTarget>>([]);
        public Task<IReadOnlyList<AudioDevice>> GetAudioDevicesAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<AudioDevice>>([]);
        public Task SetCaptureTargetAsync(CaptureTarget target, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetMicrophoneAsync(string? deviceId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SetAudioLevelsAsync(float gameVolume, bool gameMuted, float microphoneVolume, bool microphoneMuted, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void AttachPreview(nint windowHandle, int width, int height) { }
        public void ResizePreview(int width, int height) { }
        public void DetachPreview() { }
        public Task StartStreamingAsync(StreamDestination destination, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public async Task StopStreamingAsync(CancellationToken cancellationToken = default)
        {
            StopEntered.TrySetResult();
            await _stopRelease.Task.WaitAsync(cancellationToken);
        }
        public Task<string> StartRecordingAsync(CancellationToken cancellationToken = default) => Task.FromResult("recording.mkv");
        public Task StopRecordingAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public virtual ValueTask DisposeAsync() { Disposed = true; return ValueTask.CompletedTask; }
        public void ReleaseStop() => _stopRelease.TrySetResult();
    }

    private sealed class BlockingInitializeMediaEngine : BlockingMediaEngine
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource InitializeEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override Task<MediaDiagnostics> InitializeAsync(MediaConfiguration configuration, CancellationToken cancellationToken = default)
        {
            InitializeEntered.TrySetResult();
            if (!_release.Task.Wait(TimeSpan.FromSeconds(4))) throw new TimeoutException("Test media startup was not released.");
            return Task.FromResult(new MediaDiagnostics(false, false, false, "Unavailable", []));
        }
        public override async ValueTask DisposeAsync()
        {
            await _release.Task;
            await base.DisposeAsync();
        }
        public void ReleaseInitialization() => _release.TrySetResult();
    }
}
