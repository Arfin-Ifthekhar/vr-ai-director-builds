using System.Reflection;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VRAIDetector.Core;
using VRAIDetector.GameIntegration;
using VRAIDetector.Media;
using VRAIDetector.Services;
using Xunit;

namespace VRAIDetector.App.Tests;

/// <summary>Renders every page and tab in a realistic state at desktop, compact and narrow widths and checks for the
/// layout and wording problems that are easy to miss: content wider than the window, clipped single-line text,
/// buttons with no readable label, and placeholder or debug text. Set VRAID_AUDIT_DIR to also save screenshots.</summary>
public sealed class UiAuditTests
{
    private static readonly (string Page, string? Field, string[] Tabs)[] Pages =
    [
        ("studio", null, [""]),
        ("library", "_libraryTab", ["All games", "Ready to launch", "Updates"]),
        ("headset", "_headsetGuide", ["Quest · cable", "Quest · Air Link", "Quest · Virtual Desktop", "Quest · Steam Link", "Other headsets"]),
        ("director", "_directorTab", ["Overview", "Camera rules", "Behavior", "Presets"]),
        ("audio", "_audioTab", ["Mixer", "Devices", "Processing"]),
        ("broadcast", "_broadcastTab", ["Stream key", "Output"]),
        ("sessions", "_sessionsTab", ["All sessions", "Recorded", "Active"]),
        ("health", null, [""]),
        ("settings", "_settingsTab", ["General", "Account", "Appearance", "Shortcuts", "Storage", "Developer access"]),
    ];

    internal sealed class Catalog(GameManifest[] games) : ICatalogService
    {
        public Task<CatalogSnapshot> GetCatalogAsync(CancellationToken cancellationToken = default) => Task.FromResult(new CatalogSnapshot(games, DateTimeOffset.UtcNow, false));
        public Task<CreatorSession> LoginAsync(string username, string password, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task AddGameAsync(GameManifest game, CreatorSession session, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LogoutAsync(CreatorSession session, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    internal sealed class Account(PlayerAccount? player) : IAccountService
    {
        public PlayerAccount? Player { get; private set; } = player;
        public DateTimeOffset? LastSyncedAt { get; private set; }
        public int Syncs;
        public Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
        public Task<PlayerAccount?> RestoreAsync(CancellationToken cancellationToken = default) => Task.FromResult(Player);
        public Task<PlayerAccount> SignInWithGoogleAsync(CancellationToken cancellationToken = default) { Player = new("Test Player", "player@example.com"); return Task.FromResult(Player); }
        public Task SignOutAsync(CancellationToken cancellationToken = default) { Player = null; return Task.CompletedTask; }
        public Task DeleteAccountAsync(CancellationToken cancellationToken = default) { Player = null; return Task.CompletedTask; }
        public Task<int> SyncSessionsAsync(CancellationToken cancellationToken = default) { Syncs++; LastSyncedAt = DateTimeOffset.UtcNow; return Task.FromResult(0); }
        public Task DeleteSessionAsync(string sessionId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    internal sealed class Pc : IHeadsetSystem
    {
        public string? Runtime = @"C:\Program Files\Oculus\Support\oculus-runtime\oculus_openxr_64.json";
        public bool QuestLinkRunning = true;
        public string? ActiveOpenXrRuntime() => Runtime;
        public string? MetaQuestLinkFolder() => @"C:\Program Files\Oculus";
        public string? SteamVrFolder() => @"C:\Program Files (x86)\Steam\steamapps\common\SteamVR";
        public string? VirtualDesktopStreamer() => null;
        public bool IsRunning(string processName) => QuestLinkRunning && processName == "OVRServer_x64";
        public bool Start(string target) => true;
        /// <summary>What the OpenXR runtime says about the headset itself.</summary>
        public HeadsetPresence Headset = HeadsetPresence.Connected;
        public int Probes;
        public HeadsetProbeResult ProbeHeadset(string runtimeManifest) { Probes++; return new(Headset, ""); }
    }

    /// <summary>The library as players will see it: the three AutoDirector games and the six Steam games.</summary>
    internal static GameManifest[] LibraryGames()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "backend", "catalog", "steam-games.json");
        var steam = JsonSerializer.Deserialize<GameManifest[]>(File.ReadAllText(path), Serialization.Json)!.Select(g => g with { CoverUrl = "" });
        GameManifest Own(string id, string title, string repo) => new()
        {
            Id = id, Title = title, Description = $"{title} with four AutoDirector spectator cameras.", Version = "2026.11.19-a1b2c3d", Engine = "unity-mono",
            Integration = GameIntegrationKind.BuiltIn, WebsiteUrl = repo, AdapterId = id, ExecutablePath = title.Replace(" ", "") + ".exe",
            ExecutableSha256 = new string('b', 64), Compatibility = CompatibilityStatus.Unverified, CompatibilityNotes = "Built with the AutoDirector link.",
            GameArchive = new PackageAsset { Url = $"https://github.com/VR-AI-Director-hub/vr-ai-director-builds/releases/download/{id}/{id}-win64.zip", Sha256 = new string('a', 64), MaximumBytes = 400L * 1024 * 1024 },
        };
        return [Own("firsthand", "First Hand", "https://github.com/oculus-samples/Unity-FirstHand"), Own("northstar", "North Star", "https://github.com/oculus-samples/Unity-NorthStar"), Own("vgun", "VGun", ""), .. steam];
    }

    internal static async Task<(MainWindow Window, string Root, Account Account)> OpenAsync(int width, PlayerAccount? player, Pc? pc = null)
    {
        var root = Path.Combine(Path.GetTempPath(), "vraid-audit-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new LocalSettingsStore(root);
        await settings.SaveSessionAsync(new SessionRecord("s1", "First Hand", DateTimeOffset.UtcNow.AddHours(-3), DateTimeOffset.UtcNow.AddHours(-2), "Completed", Path.Combine(root, "first-hand.mp4"), null));
        await settings.SaveSessionAsync(new SessionRecord("s2", "Hot Dogs, Horseshoes & Hand Grenades", DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(-1).AddMinutes(40), "Failed", null, "The game window closed before the director connected.") { Device = "LIVING-ROOM-PC" });
        var account = new Account(player);
        var services = new AppServices(new Catalog(LibraryGames()), new GamePreparationService(), new GameLaunchService(), new HeadlessUiTests.TestDirector(), new EmbeddedMediaEngine(), settings) { Account = account };
        var window = new MainWindow(services) { Width = width, Height = string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VRAID_AUDIT_DIR")) ? 1000 : 2600 };
        typeof(MainWindow).GetProperty("Headsets", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, new HeadsetLinks(pc ?? new Pc()));
        window.Show();
        await Settle();
        await Task.Delay(150);
        await Settle();
        return (window, root, account);
    }

    internal static async Task Settle() { await Dispatcher.UIThread.InvokeAsync(() => { }); Dispatcher.UIThread.RunJobs(); }

    internal static void Show(MainWindow window, string page, string? field = null, string? tab = null)
    {
        if (field is not null) typeof(MainWindow).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, tab);
        typeof(MainWindow).GetMethod("Navigate", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [page]);
    }

    internal static string[] Texts(Visual root) => root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToArray();

    /// <summary>Layout and wording problems on what is on screen now.</summary>
    private static List<string> Problems(MainWindow window, string where)
    {
        var problems = new List<string>();
        var width = window.Bounds.Width;
        foreach (var control in window.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Bounds.Width > 0))
        {
            // Content may be wider than the window only inside something that scrolls sideways.
            if (control.GetVisualAncestors().OfType<ScrollViewer>().Any(s => s.HorizontalScrollBarVisibility != Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled)) continue;
            if (control.TranslatePoint(new Point(control.Bounds.Width, 0), window) is { } right && right.X > width + 2)
                problems.Add($"{where}: {Describe(control)} ends at x={right.X:0}, past the window width {width:0}");
        }
        foreach (var text in window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)))
        {
            var value = text.Text!;
            if (value.Contains("TODO", StringComparison.Ordinal) || value.Contains("Lorem", StringComparison.Ordinal) || value.Contains("{0", StringComparison.Ordinal) || value.Contains("null", StringComparison.Ordinal) || value.Contains("System.", StringComparison.Ordinal))
                problems.Add($"{where}: placeholder or debug text \"{value}\"");
            if (value.Contains("...", StringComparison.Ordinal)) problems.Add($"{where}: three dots instead of an ellipsis in \"{value}\"");
            // Single-line text that doesn't fit is cut off without warning.
            if (text.TextWrapping == TextWrapping.NoWrap && text.TextTrimming == TextTrimming.None && text.Bounds.Width > 0)
            {
                text.Measure(Size.Infinity);
                if (text.DesiredSize.Width > text.Bounds.Width + 2) problems.Add($"{where}: text cut off \"{value}\" ({text.DesiredSize.Width:0} > {text.Bounds.Width:0})");
            }
        }
        // Slider and scroll bar arrows are part of their controls, which carry the label.
        foreach (var button in window.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b is not RepeatButton))
        {
            var label = AutomationProperties.GetName(button) ?? "";
            if (label.Length == 0) label = button.Content as string ?? (button.Content as TextBlock)?.Text ?? "";
            if (label.Length == 0) label = ToolTip.GetTip(button) as string ?? "";
            if (label.Length == 0 && button.Content is Control content) label = string.Join(" ", content.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
            if (string.IsNullOrWhiteSpace(label)) problems.Add($"{where}: button with no readable label ({Describe(button)})");
        }
        return problems;
    }

    private static string Describe(Control control)
    {
        var text = control as TextBlock ?? control.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault();
        return control.GetType().Name + (text?.Text is { Length: > 0 } t ? $" \"{(t.Length > 40 ? t[..40] + "…" : t)}\"" : "");
    }

    [AvaloniaFact]
    public async Task Every_page_and_tab_fits_and_reads_correctly_at_three_widths()
    {
        var shots = Environment.GetEnvironmentVariable("VRAID_AUDIT_DIR");
        var problems = new List<string>();
        foreach (var width in new[] { 1440, 860, 600 })
        {
            var (window, root, _) = await OpenAsync(width, new PlayerAccount("Test Player", "player@example.com"));
            try
            {
                foreach (var (page, field, tabs) in Pages)
                    foreach (var tab in tabs)
                    {
                        Show(window, page, field, field is null ? null : tab);
                        await Settle();
                        var name = $"{width}-{page}{(tab.Length > 0 ? "-" + tab.Replace(" ", "").Replace("·", "-") : "")}";
                        problems.AddRange(Problems(window, name));
                        if (!string.IsNullOrWhiteSpace(shots))
                        {
                            Directory.CreateDirectory(shots);
                            window.CaptureRenderedFrame()!.Save(Path.Combine(shots, name + ".png"));
                        }
                    }
            }
            finally { window.Close(); Directory.Delete(root, true); }
        }
        if (!string.IsNullOrWhiteSpace(shots)) await File.WriteAllLinesAsync(Path.Combine(shots, "problems.txt"), problems.Distinct());
        Assert.True(problems.Count == 0, string.Join("\n", problems.Distinct().Take(80)));
    }
}
