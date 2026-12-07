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

/// <summary>Fixes from the 2026-11-21 code review of the app.</summary>
public sealed class ReviewFixUiTests
{
    private static Task<bool> Run(MainWindow window, string label, Func<CancellationToken, Task> action) =>
        (Task<bool>)typeof(MainWindow).GetMethod("RunAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [label, action, false])!;

    private static async Task<(MainWindow Window, string Root, AppServices Services)> OpenAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "vraid-review-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new LocalSettingsStore(root);
        var services = new AppServices(new EmptyCatalog(), new GamePreparationService(), new GameLaunchService(), new HeadlessUiTests.TestDirector(), new EmbeddedMediaEngine(), settings);
        var window = new MainWindow(services) { Width = 1200, Height = 900 };
        window.Show();
        await Settle();
        return (window, root, services);
    }

    [AvaloniaFact]
    public async Task An_action_that_has_to_wait_is_reported_and_never_counts_as_done()
    {
        var (window, root, services) = await OpenAsync();
        try
        {
            var release = new TaskCompletionSource();
            var first = Run(window, "Save stream key", _ => release.Task);
            var ran = false;
            var second = Run(window, "Delete account", _ => { ran = true; return Task.CompletedTask; });
            Window? dialog = null;
            for (var i = 0; i < 40 && dialog is null; i++) { await Task.Delay(25); await Settle(); dialog = window.OwnedWindows.FirstOrDefault(); }
            Assert.NotNull(dialog);
            Assert.Contains(dialog!.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Delete account has to wait");
            dialog.Close();
            Assert.False(await second); // the caller is told it didn't happen (it used to say "Account deleted")
            Assert.False(ran);
            release.SetResult();
            Assert.True(await first);
            Assert.Contains("Not started: Save stream key is still running.", services.Log.Export());
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    public async Task Ending_the_stream_works_while_a_game_is_being_prepared()
    {
        var (window, root, _) = await OpenAsync();
        try
        {
            var release = new TaskCompletionSource();
            var preparing = Run(window, "Prepare game", _ => release.Task);
            var ended = false;
            Assert.True(await Run(window, "End stream", _ => { ended = true; return Task.CompletedTask; }).WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.True(ended);
            Assert.False(preparing.IsCompleted); // the preparation keeps running
            release.SetResult();
            Assert.True(await preparing);
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    public async Task A_failure_unrelated_to_the_game_does_not_mark_the_session_failed()
    {
        var (window, root, services) = await OpenAsync();
        try
        {
            var record = new SessionRecord("s1", "VGun", DateTimeOffset.UtcNow, null, "Live", null, null);
            typeof(MainWindow).GetField("_sessionRecord", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, record);
            var failed = Run(window, "Save stream key", _ => throw new ArgumentException("That doesn't look like a stream key."));
            Window? dialog = null;
            for (var i = 0; i < 40 && dialog is null; i++) { await Task.Delay(25); await Settle(); dialog = window.OwnedWindows.FirstOrDefault(); }
            dialog?.Close();
            Assert.False(await failed);
            var current = (SessionRecord)typeof(MainWindow).GetField("_sessionRecord", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            Assert.Equal("Live", current.Status);
            Assert.Null(current.Error);
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }

    private sealed class EmptyCatalog : ICatalogService
    {
        public Task<CatalogSnapshot> GetCatalogAsync(CancellationToken cancellationToken = default) => Task.FromResult(new CatalogSnapshot([], DateTimeOffset.UtcNow, false));
        public Task<CreatorSession> LoginAsync(string username, string password, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task AddGameAsync(GameManifest game, CreatorSession session, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LogoutAsync(CreatorSession session, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
