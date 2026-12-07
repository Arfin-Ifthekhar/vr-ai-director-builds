using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using VRAIDetector.Core;
using VRAIDetector.GameIntegration;
using VRAIDetector.Media;
using VRAIDetector.Services;
using Xunit;
using static VRAIDetector.App.Tests.UiAuditTests;
namespace VRAIDetector.App.Tests;

public sealed class ObservedReviewTests
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    [AvaloniaFact]
    public async Task Review_marks_preview_unavailable_if_frames_stop_while_review_is_open()
    {
        var root = Directory.CreateTempSubdirectory("vraid-report-").FullName;
        var settings = new LocalSettingsStore(root);
        var services = new AppServices(new CatalogService(settings), new GamePreparationService(), new GameLaunchService(),
            new HeadlessUiTests.TestDirector(), new EmbeddedMediaEngine(), settings);
        var window = new MainWindow(services);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var mediaEvent = typeof(MainWindow).GetMethod("MediaOnStatisticsChanged",flags)!;
        var preview = new MediaStatistics(true,false,false,30,0,0,0,0,null)
            { Diagnostics = new(true,true,true,"Simulated H.264",[]) };
        try
        {
            window.Show();
            await Settle();
            mediaEvent.Invoke(window,[null,preview]);
            await Settle();
            var task = (Task<bool>)typeof(MainWindow).GetMethod("ConfirmGoLiveAsync",flags)!.Invoke(window,[])!;
            await Settle();
            var review = Assert.Single(window.OwnedWindows);
            bool Shows(string label) => review.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text==label);
            Assert.True(Shows("Captured frames ready"));
            mediaEvent.Invoke(window,[null,preview with { PreviewReady = false }]);
            await Settle();
            var current = (MediaStatistics)typeof(MainWindow).GetField("_mediaStats",flags)!.GetValue(window)!;
            Assert.False(current.PreviewReady);
            var showsLost = Shows("No captured frames");
            var showsReady = Shows("Captured frames ready");
            review.Close(false);
            await task;
            Assert.True(showsLost && !showsReady,
                $"PreviewReady={current.PreviewReady}, review still shows 'Captured frames ready'={showsReady}, shows 'No captured frames'={showsLost}.");
        }
        finally { window.Close(); Directory.Delete(root,true); }
    }

    [AvaloniaFact]
    public async Task Review_tracks_loss_and_recovery_then_uses_fresh_state_when_reopened()
    {
        var root = Directory.CreateTempSubdirectory("vraid-review-recovery-").FullName;
        var settings = new LocalSettingsStore(root);
        var director = new HeadlessUiTests.TestDirector();
        var services = new AppServices(new CatalogService(settings), new GamePreparationService(), new GameLaunchService(),
            director, new EmbeddedMediaEngine(), settings);
        var window = new MainWindow(services);
        var mediaEvent = typeof(MainWindow).GetMethod("MediaOnStatisticsChanged", Flags)!;
        var confirm = typeof(MainWindow).GetMethod("ConfirmGoLiveAsync", Flags)!;
        var ready = new MediaStatistics(true, false, false, 30, 0, 0, 0, 0, null)
            { Diagnostics = new(true, true, true, "Simulated H.264", []) };
        void UpdateMedia(MediaStatistics stats) => mediaEvent.Invoke(window, [null, stats]);
        try
        {
            window.Show();
            await Settle();
            UpdateMedia(ready);
            director.Raise(new DirectorTelemetry(true, true, "Arena", "Wide", "Balanced", 1, 30, 1280, 720, 24, null));
            await Settle();

            var firstTask = (Task<bool>)confirm.Invoke(window, [])!;
            await Settle();
            var first = Assert.Single(window.OwnedWindows);
            bool Shows(Window review, string text) => review.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text);
            Assert.True(Shows(first, "Captured frames ready"));
            Assert.True(Shows(first, "Connected and ready"));
            Assert.True(Shows(first, "Director-reported local latency: 24 ms. Viewer delay is platform managed."));

            UpdateMedia(ready with { PreviewReady = false });
            director.Raise(new DirectorTelemetry(false, false, "Arena", "Wide", "Balanced", 1, 0, 1280, 720, null, "Disconnected"));
            await Settle();
            Assert.True(Shows(first, "No captured frames"));
            Assert.False(Shows(first, "Captured frames ready"));
            Assert.True(Shows(first, "Not verified"));
            Assert.True(Shows(first, "End-to-end local latency is unverified. Viewer delay is platform managed."));
            Assert.False(UiReadiness.CanStartOutput(true, ready.Diagnostics, ready with { PreviewReady = false }));
            Assert.False(((Button)typeof(MainWindow).GetField("_preflightGoLiveButton", Flags)!.GetValue(window)!).IsEnabled);

            UpdateMedia(ready);
            director.Raise(new DirectorTelemetry(true, true, "Arena", "Wide", "Balanced", 1, 30, 1280, 720, 18, null));
            await Settle();
            Assert.True(Shows(first, "Captured frames ready"));
            Assert.False(Shows(first, "No captured frames"));
            Assert.True(Shows(first, "Connected and ready"));
            Assert.True(Shows(first, "Director-reported local latency: 18 ms. Viewer delay is platform managed."));
            first.Close(false);
            Assert.False(await firstTask);
            Assert.Null(typeof(MainWindow).GetField("_previewPreflightRow", Flags)!.GetValue(window));
            Assert.Null(typeof(MainWindow).GetField("_preflightGoLiveButton", Flags)!.GetValue(window));

            UpdateMedia(ready with { PreviewReady = false });
            await Settle();
            var secondTask = (Task<bool>)confirm.Invoke(window, [])!;
            await Settle();
            var second = Assert.Single(window.OwnedWindows);
            Assert.True(Shows(second, "No captured frames"));
            Assert.False(Shows(second, "Captured frames ready"));
            UpdateMedia(ready);
            await Settle();
            Assert.True(Shows(second, "Captured frames ready"));
            second.Close(false);
            Assert.False(await secondTask);
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }
}
