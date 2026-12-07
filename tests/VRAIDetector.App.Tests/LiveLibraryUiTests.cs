using System.Net;
using System.Reflection;
using System.Text;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using VRAIDetector.Core;
using VRAIDetector.GameIntegration;
using VRAIDetector.Media;
using VRAIDetector.Services;
using Xunit;
using static VRAIDetector.App.Tests.UiAuditTests;

namespace VRAIDetector.App.Tests;

/// <summary>The Game library with the real catalog reader and the catalog the live server returned on 2026-11-20.</summary>
public sealed class LiveLibraryUiTests
{
    [AvaloniaFact]
    public async Task Library_shows_the_six_Mono_VR_Steam_games_from_the_live_catalog()
    {
        var root = Path.Combine(Path.GetTempPath(), "vraid-live-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var body = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "live-catalog-2026-11-20.json"));
        var settings = new LocalSettingsStore(root, "https://download.vr-ai-director.workers.dev");
        var http = new HttpClient(new Stub(body));
        var services = new AppServices(new CatalogService(settings, http, root), new GamePreparationService(), new GameLaunchService(), new HeadlessUiTests.TestDirector(), new EmbeddedMediaEngine(), settings);
        var window = new MainWindow(services) { Width = 1440, Height = 2400 };
        typeof(MainWindow).GetProperty("Headsets", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, new HeadsetLinks(new Pc()));
        try
        {
            window.Show();
            await Settle(); await Task.Delay(300); await Settle();
            Show(window, "library", "_libraryTab", "All games");
            await Settle();
            var texts = Texts(window);
            foreach (var title in new[] { "Hot Dogs, Horseshoes & Hand Grenades", "VTOL VR", "Blade & Sorcery", "Green Hell VR", "Ancient Dungeon VR", "Gorilla Tag" })
                Assert.Contains(title, texts);
            Assert.Contains(texts, t => t.StartsWith("6 games", StringComparison.Ordinal));
            var dir = Environment.GetEnvironmentVariable("VRAID_AUDIT_DIR");
            if (!string.IsNullOrWhiteSpace(dir)) window.CaptureRenderedFrame()?.Save(Path.Combine(dir, "live-library.png"));
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }

    /// <summary>The library is loaded at start-up; a game added to the server later (VGun, 2026-11-20) appears when the
    /// player opens the Game library again, without restarting the app.</summary>
    [AvaloniaFact]
    public async Task Opening_the_library_again_shows_games_added_since_the_app_started()
    {
        var root = Path.Combine(Path.GetTempPath(), "vraid-live-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var before = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "live-catalog-2026-11-20.json"));
        var after = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "live-catalog-2026-11-20-vgun.json"));
        var settings = new LocalSettingsStore(root, "https://download.vr-ai-director.workers.dev");
        var server = new Switchable(before);
        var catalog = new CatalogService(settings, new HttpClient(server), root);
        var services = new AppServices(catalog, new GamePreparationService(), new GameLaunchService(), new HeadlessUiTests.TestDirector(), new EmbeddedMediaEngine(), settings);
        var window = new MainWindow(services) { Width = 1440, Height = 2400 };
        typeof(MainWindow).GetProperty("Headsets", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, new HeadsetLinks(new Pc()));
        try
        {
            window.Show();
            await Settle(); await Task.Delay(300); await Settle();
            Show(window, "library", "_libraryTab", "All games");
            await Settle();
            Assert.DoesNotContain("VGun", Texts(window));

            // VGun is added on the server; the copy the app loaded at start-up is now two minutes old.
            server.Body = after;
            var field = typeof(MainWindow).GetField("_catalog", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var loaded = (CatalogSnapshot)field.GetValue(window)!;
            field.SetValue(window, loaded with { FetchedAt = loaded.FetchedAt - TimeSpan.FromMinutes(2) });
            typeof(MainWindow).GetMethod("Navigate", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, ["library"]);
            for (var i = 0; i < 20 && !Texts(window).Contains("VGun"); i++) { await Task.Delay(50); await Settle(); }
            var texts = Texts(window);
            Assert.Contains("VGun", texts);
            Assert.Contains(texts, t => t.StartsWith("7 games", StringComparison.Ordinal));
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }

    /// <summary>An Unverified game for a player who isn't a developer: the setup button is disabled but its label still
    /// reads (it was white on the disabled grey and looked blank), and the panel offers the developer login.</summary>
    [AvaloniaFact]
    public async Task Unverified_game_shows_a_readable_disabled_button_and_the_developer_login()
    {
        var root = Path.Combine(Path.GetTempPath(), "vraid-live-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var body = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "live-catalog-2026-11-20-vgun.json"));
        var settings = new LocalSettingsStore(root, "https://download.vr-ai-director.workers.dev");
        var services = new AppServices(new CatalogService(settings, new HttpClient(new Switchable(body)), root), new GamePreparationService(), new GameLaunchService(), new HeadlessUiTests.TestDirector(), new EmbeddedMediaEngine(), settings);
        var window = new MainWindow(services) { Width = 1440, Height = 2400 };
        typeof(MainWindow).GetProperty("Headsets", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, new HeadsetLinks(new Pc()));
        try
        {
            window.Show();
            await Settle(); await Task.Delay(300); await Settle();
            var catalog = (CatalogSnapshot)typeof(MainWindow).GetField("_catalog", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            typeof(MainWindow).GetField("_selectedGame", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, catalog.Games.Single(g => g.Id == "vguns-unity-vr"));
            Show(window, "library", "_libraryTab", "All games");
            await Settle();
            var buttons = window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().ToArray();
            var setup = buttons.Single(b => b.Content is Avalonia.Controls.TextBlock { Text: "Download and set up" });
            Assert.False(setup.IsEnabled);
            var label = ((Avalonia.Controls.TextBlock)setup.Content!).Foreground as Avalonia.Media.ISolidColorBrush;
            Assert.NotEqual(Avalonia.Media.Colors.White, label!.Color); // white on the disabled grey looked blank
            Assert.Contains(buttons, b => b.Content is Avalonia.Controls.TextBlock { Text: "Developer login" });
            Assert.Contains(Texts(window), t => t.Contains("Settings → Developer access", StringComparison.Ordinal));
        }
        finally { window.Close(); Directory.Delete(root, true); }
    }

    private sealed class Switchable(string body) : HttpMessageHandler
    {
        public string Body { get; set; } = body;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(request.RequestUri!.AbsolutePath == "/v1/catalog"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Body, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private sealed class Stub(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(request.RequestUri!.AbsolutePath == "/v1/catalog"
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}
