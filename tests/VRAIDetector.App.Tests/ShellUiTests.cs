using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VRAIDetector.Core;
using VRAIDetector.GameIntegration;
using VRAIDetector.Media;
using VRAIDetector.Services;
using Xunit;

namespace VRAIDetector.App.Tests;

public sealed class ShellUiTests
{
    private static readonly string? ShotPrefix = Environment.GetEnvironmentVariable("VRAID_UI_SCREENSHOT_PREFIX");

    [AvaloniaFact]
    public async Task Broadcast_page_guides_pasting_a_youtube_stream_key()
    {
        var (window, root) = await Open();
        try
        {
            Navigate(window, "broadcast");
            var texts = Texts(window);
            Assert.Contains(texts, t => t == "YouTube stream key");
            Assert.Contains(texts, t => t.StartsWith("Open YouTube Studio", StringComparison.Ordinal));
            Assert.Contains(texts, t => t == "Save stream key");
            Assert.Contains(texts, t => t.Contains("Create → Go live → Stream", StringComparison.Ordinal));
            Assert.DoesNotContain(texts, t => t.Contains("Google", StringComparison.Ordinal));
            Save(window, "stream-key");
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    public async Task Floating_dialog_window_is_transparent_around_its_rounded_card()
    {
        var (window, root) = await Open();
        try
        {
            var dialogMethod = typeof(MainWindow).GetMethod("Dialog", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var body = new TextBlock { Text = "Dialog body" };
            var dialog = (Window)dialogMethod.Invoke(window, ["Test", body, 430, 0])!;
            Assert.Equal(Colors.Transparent, ((ISolidColorBrush)dialog.Background!).Color);
            Assert.Contains(WindowTransparencyLevel.Transparent, dialog.TransparencyLevelHint);
            Assert.Equal(SystemDecorations.None, dialog.SystemDecorations);
            var card = Assert.IsType<Border>(dialog.Content);
            Assert.True(card.CornerRadius.TopLeft > 0);
            Assert.True(card.Margin.Left > 0 && card.Margin.Bottom > 0);
            dialog.Show(window);
            await Dispatcher.UIThread.InvokeAsync(() => { });
            if (ShotPrefix is not null) dialog.CaptureRenderedFrame()!.Save(ShotPrefix + "-dialog.png");
            dialog.Close();
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    public async Task Shell_has_no_dock_and_profile_glyph_is_centred()
    {
        var (window, root) = await Open();
        try
        {
            Assert.Null(typeof(MainWindow).GetField("_dock", BindingFlags.Instance | BindingFlags.NonPublic));
            var account = window.GetVisualDescendants().OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Account");
            Assert.Equal(HorizontalAlignment.Center, account.HorizontalContentAlignment);
            Assert.Equal(VerticalAlignment.Center, account.VerticalContentAlignment);
            Assert.Equal(new Thickness(0), account.Padding);
            var glyph = account.GetVisualDescendants().OfType<Viewbox>().Single();
            var offset = glyph.TranslatePoint(new Point(glyph.Bounds.Width / 2, glyph.Bounds.Height / 2), account)!.Value;
            Assert.InRange(offset.X, account.Bounds.Width / 2 - 0.5, account.Bounds.Width / 2 + 0.5);
            Assert.InRange(offset.Y, account.Bounds.Height / 2 - 0.5, account.Bounds.Height / 2 + 0.5);
            Assert.Equal("VR AI Director", window.Title);
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    public async Task Settings_tab_is_named_developer_access()
    {
        var (window, root) = await Open();
        try
        {
            Set(window, "_settingsTab", "Developer access");
            Navigate(window, "settings");
            Assert.DoesNotContain(Texts(window), t => t.Contains("Creator", StringComparison.Ordinal));
            Assert.Contains(Texts(window), t => t == "Developer access");
            Save(window, "developer-access");
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }

    [AvaloniaFact]
    public async Task Developer_access_shows_github_builds_and_approval_when_logged_in()
    {
        var (window, root) = await Open();
        try
        {
            Set(window, "_settingsTab", "Developer access");
            Navigate(window, "settings");
            Assert.DoesNotContain(Texts(window), t => t == "Build a game from GitHub");

            Set(window, "_creator", new CreatorSession("token", DateTimeOffset.UtcNow.AddHours(1), "https://download.vr-ai-director.workers.dev"));
            Set(window, "_builds", (IReadOnlyList<GameBuild>)new[]
            {
                new GameBuild("AbCdEfGhIjKlMnOpQrStUv", "oculus-samples/Unity-FirstHand", "", "firsthand", "First Hand", "building",
                    "Building oculus-samples/Unity-FirstHand@abc1234 with Unity 2022.3.22f1 (MIT).", "https://github.com/owner/builds/actions/runs/1",
                    DateTimeOffset.UtcNow, DateTimeOffset.UtcNow)
            });
            Navigate(window, "settings");
            var texts = Texts(window);
            Assert.Contains(texts, t => t == "Build a game from GitHub");
            Assert.Contains(texts, t => t == "Start build");
            Assert.Contains(texts, t => t == "First Hand · oculus-samples/Unity-FirstHand");
            Assert.Contains(texts, t => t == "Building");
            Assert.Contains(texts, t => t == "Test and approve games");
            Assert.Contains(texts, t => t == "Import manifest");
            Save(window, "developer-builds");
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }

    private static async Task<(MainWindow Window, string Root)> Open()
    {
        var root = Path.Combine(Path.GetTempPath(), "vraid-yt-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var settings = new LocalSettingsStore(root);
        var services = new AppServices(new CatalogService(settings), new GamePreparationService(), new GameLaunchService(),
            new DirectorPipeClient(), new EmbeddedMediaEngine(), settings);
        var window = new MainWindow(services) { Width = 1536, Height = 1300 };
        window.Show();
        await Dispatcher.UIThread.InvokeAsync(() => { });
        await Task.Delay(100);
        return (window, root);
    }

    private static void Navigate(MainWindow window, string page)
        => typeof(MainWindow).GetMethod("Navigate", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [page]);

    private static async Task Invoke(MainWindow window, string method)
    {
        await (Task)typeof(MainWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [])!;
        await Dispatcher.UIThread.InvokeAsync(() => { });
    }

    private static void Set(MainWindow window, string field, object value)
        => typeof(MainWindow).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, value);

    private static object? Get(MainWindow window, string field)
        => typeof(MainWindow).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window);

    private static List<string> Texts(MainWindow window)
    {
        window.UpdateLayout();
        return window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
    }

    private static void Save(MainWindow window, string name)
    {
        if (ShotPrefix is null) return;
        window.CaptureRenderedFrame()!.Save(ShotPrefix + "-" + name + ".png");
    }
}
