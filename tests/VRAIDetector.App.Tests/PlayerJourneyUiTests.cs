using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using VRAIDetector.Core;
using Xunit;
using static VRAIDetector.App.Tests.UiAuditTests;

namespace VRAIDetector.App.Tests;

/// <summary>The player's path through the new screens with simulated services: the Get started checklist, history
/// sync on Sessions, the Headset page reacting to a headset app starting, and setup progress for a game.</summary>
public sealed class PlayerJourneyUiTests
{
    private static T Field<T>(MainWindow window, string name) => (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
    private static void SetField(MainWindow window, string name, object? value) => typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, value);
    private static object? Call(MainWindow window, string name, params object?[] args) => typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args);

    [AvaloniaFact]
    public async Task Get_started_ticks_steps_from_real_state_and_can_be_hidden()
    {
        var (window, root, _) = await OpenAsync(1440, new PlayerAccount("Test Player", "player@example.com"));
        try
        {
            Show(window, "studio");
            await Settle();
            var texts = Texts(window);
            Assert.Contains("Get started", texts);
            Assert.Contains("Signed in as Test Player.", texts);
            // Signed in is the only real step done: no game set up, no stream key, and headsets only connect on Windows.
            Assert.Contains(texts, t => t.StartsWith(OperatingSystem.IsWindows() ? "2 of 5 done" : "1 of 5 done", StringComparison.Ordinal));
            Assert.Contains("Open game library", texts);

            Call(window, "HideGettingStartedAsync");
            await Task.Delay(100);
            await Settle();
            Assert.DoesNotContain("Get started", Texts(window));
            var saved = await new VRAIDetector.Services.LocalSettingsStore(root).LoadAsync();
            Assert.True(saved.HideGettingStarted);
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    public async Task Sessions_say_where_history_is_saved_and_only_the_running_session_is_active()
    {
        var (window, root, account) = await OpenAsync(1440, null);
        try
        {
            Show(window, "sessions", "_sessionsTab", "All sessions");
            await Settle();
            Assert.Contains("Saved on this PC only", Texts(window));
            Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Content is TextBlock { Text: "Sign in with Google" });
            Assert.Contains(Texts(window), t => t.Contains("on LIVING-ROOM-PC", StringComparison.Ordinal));

            // After signing in, history is saved to the account and synced.
            SetField(window, "_player", await account.SignInWithGoogleAsync());
            await (Task)Call(window, "SyncHistoryAsync")!;
            Show(window, "sessions", "_sessionsTab", "All sessions");
            await Settle();
            Assert.Contains("Saved to player@example.com", Texts(window));
            Assert.Equal(1, account.Syncs);

            // A record left unfinished (another PC, or the app closed) is not shown as active.
            var store = new VRAIDetector.Services.LocalSettingsStore(root);
            await store.SaveSessionAsync(new SessionRecord("stale", "VTOL VR", DateTimeOffset.UtcNow.AddDays(-2), null, "Live", null, null));
            SetField(window, "_sessions", await store.GetSessionsAsync());
            Show(window, "sessions", "_sessionsTab", "All sessions");
            await Settle();
            Assert.Contains("VTOL VR", Texts(window));
            Assert.Contains("—", Texts(window)); // no ever-growing duration for it
            Show(window, "sessions", "_sessionsTab", "Active");
            await Settle();
            Assert.DoesNotContain("VTOL VR", Texts(window));
            Assert.Contains("No active sessions yet.", Texts(window));
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }

    private static async Task Recheck(MainWindow window, VRAIDetector.GameIntegration.HeadsetCheck check = VRAIDetector.GameIntegration.HeadsetCheck.Fresh)
    {
        await (Task)Call(window, "RefreshHeadsetAsync", check)!;
        Show(window, "headset");
        await Settle();
    }

    [AvaloniaFact]
    public async Task Headset_page_updates_when_a_headset_app_starts()
    {
        var pc = new Pc { QuestLinkRunning = false };
        var (window, root, _) = await OpenAsync(1440, null, pc);
        try
        {
            Show(window, "headset");
            await Settle();
            Assert.Contains("No headset app is running", Texts(window));
            Assert.Contains("Not connected", Texts(window));
            Assert.Equal(0, pc.Probes); // nothing is asked while no headset app runs

            pc.QuestLinkRunning = true;
            await Recheck(window);
            Assert.Contains("Meta Quest Link is running and your headset is connected", Texts(window));
            Assert.Contains("Ready", Texts(window));
            Assert.Contains("OpenXR games open in: Meta Quest Link", Texts(window));

            // Quest Link running while SteamVR is the OpenXR runtime: explain how to switch. The headset can't be asked.
            pc.Runtime = @"C:\Program Files (x86)\Steam\steamapps\common\SteamVR\steamxr_win64.json";
            await Recheck(window);
            Assert.Contains(Texts(window), t => t.Contains("OpenXR games will open in SteamVR, not Meta Quest Link", StringComparison.Ordinal));
            Assert.Contains("App running", Texts(window));
            Assert.Contains(Texts(window), t => t.Contains("can only be checked when this app is the OpenXR runtime", StringComparison.Ordinal));
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    public async Task Headset_page_says_when_the_app_runs_but_no_headset_is_connected()
    {
        var pc = new Pc { Headset = VRAIDetector.GameIntegration.HeadsetPresence.NotFound };
        var (window, root, _) = await OpenAsync(1440, null, pc);
        try
        {
            await Recheck(window);
            Assert.Contains("Meta Quest Link is running, but no headset is connected", Texts(window));
            Assert.Contains("Headset not found", Texts(window));
            Assert.DoesNotContain("Ready", Texts(window));

            // The player turns the headset on and chooses Check again: the runtime is asked right away.
            pc.Headset = VRAIDetector.GameIntegration.HeadsetPresence.Connected;
            var probes = pc.Probes;
            await (Task)Call(window, "CheckHeadsetAgainAsync")!;
            Show(window, "headset");
            await Settle();
            Assert.Contains("Ready", Texts(window));
            Assert.Equal(probes + 1, pc.Probes);
            Assert.Equal(OperatingSystem.IsWindows() ? "Meta Quest Link · headset connected" : "Windows PC required", Field<TextBlock>(window, "_status").Text);

            // While a game runs, the 4-second watch leaves the runtime alone.
            SetField(window, "_gameSession", new GameSession(Environment.ProcessId, "pipe", "token",
                new PreparedGame("firsthand", "First Hand", Path.GetTempPath(), Path.Combine(Path.GetTempPath(), "FirstHand.exe"), "firsthand", DateTimeOffset.UtcNow)));
            await (Task)Call(window, "CheckHeadsetAgainAsync")!;
            Assert.Equal(probes + 1, pc.Probes);
            SetField(window, "_gameSession", null);
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    public async Task Setup_progress_shows_each_step_size_and_completion()
    {
        var (window, root, _) = await OpenAsync(1440, null);
        try
        {
            var games = Field<CatalogSnapshot>(window, "_catalog").Games;
            SetField(window, "_selectedGame", games.First(g => g.Id == "firsthand"));
            var runType = typeof(MainWindow).GetNestedType("PipelineRun", BindingFlags.NonPublic)!;
            SetField(window, "_pipeline", Activator.CreateInstance(runType, "First Hand", false, false));
            Show(window, "library", "_libraryTab", "All games");
            await Settle();
            Assert.Contains("Setting up First Hand", Texts(window));
            Assert.Contains("Download the game", Texts(window));
            Assert.Contains("Add the AI director", Texts(window));

            const long mb = 1024 * 1024;
            Call(window, "OnPipelineProgress", new PreparationProgress(PreparationStage.Downloading, 0.5, "Downloading First Hand", 150 * mb, 300 * mb));
            await Settle();
            Assert.Contains(Texts(window), t => t.StartsWith("Downloading First Hand · 150 MB of 300 MB", StringComparison.Ordinal));
            Assert.StartsWith("Setting up First Hand · ", Field<TextBlock>(window, "_status").Text);
            var bar = window.GetVisualDescendants().OfType<ProgressBar>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Setup progress") == true);
            Assert.InRange(bar.Value, 0.29, 0.31); // 2% for checking + half of the 55% download step

            Call(window, "OnPipelineProgress", new PreparationProgress(PreparationStage.Extracting, 0.5, "Unpacking First Hand"));
            await Settle();
            Assert.InRange(window.GetVisualDescendants().OfType<ProgressBar>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b)?.StartsWith("Setup progress") == true).Value, 0.74, 0.76);

            Call(window, "OnPipelineProgress", new PreparationProgress(PreparationStage.Complete, 1, "Ready to launch"));
            Call(window, "Notify", "First Hand is ready", "Set up with the AI director. Choose Launch to play.", false);
            await Settle();
            Assert.Contains(Texts(window), t => t == "Ready to launch" || t.StartsWith("Ready to launch", StringComparison.Ordinal));
            var bell = Field<Button>(window, "_bell");
            Assert.Equal("Notifications, 1 new", Avalonia.Automation.AutomationProperties.GetName(bell));
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }
}
