using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VRAIDetector.App;
using VRAIDetector.Core;
using VRAIDetector.GameIntegration;
using VRAIDetector.Media;
using VRAIDetector.Services;
using Xunit;

namespace VRAIDetector.App.Tests;

public sealed class SteamLibraryUiTests
{
    private sealed class SteamCatalog(GameManifest[] games) : ICatalogService
    {
        public Task<CatalogSnapshot> GetCatalogAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new CatalogSnapshot(games, DateTimeOffset.UtcNow, false));
        public Task<CreatorSession> LoginAsync(string username, string password, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task AddGameAsync(GameManifest game, CreatorSession session, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task LogoutAsync(CreatorSession session, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    /// <summary>The six entries published to the catalog, read from the backend's source file.</summary>
    private static GameManifest[] PublishedSteamGames(bool keepCovers)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "backend", "catalog", "steam-games.json");
        var games = JsonSerializer.Deserialize<GameManifest[]>(File.ReadAllText(path), Serialization.Json)!;
        return keepCovers ? games : games.Select(g => g with { CoverUrl = "" }).ToArray(); // no network in normal test runs
    }

    [AvaloniaFact]
    public async Task Library_shows_steam_games_with_their_own_actions()
    {
        var screenshot = Environment.GetEnvironmentVariable("VRAID_STEAM_SCREENSHOT_PREFIX");
        var games = PublishedSteamGames(keepCovers: !string.IsNullOrWhiteSpace(screenshot));
        Assert.All(games, g => Assert.Empty(ManifestValidator.Validate(g)));
        var root = Path.Combine(Path.GetTempPath(), "vraid-steam-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var settings = new LocalSettingsStore(root);
            var services = new AppServices(new SteamCatalog(games), new GamePreparationService(), new GameLaunchService(), new HeadlessUiTests.TestDirector(), new EmbeddedMediaEngine(), settings);
            var window = new MainWindow(services) { Width = 1536, Height = 1700 };
            window.Show();
            await Dispatcher.UIThread.InvokeAsync(() => { });
            await Task.Delay(100);
            typeof(MainWindow).GetMethod("Navigate", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, ["library"]);
            await Dispatcher.UIThread.InvokeAsync(() => { });
            string[] Texts() => window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToArray();

            Assert.Contains("Hot Dogs, Horseshoes & Hand Grenades", Texts());
            Assert.Contains("Gorilla Tag", Texts());
            Assert.Equal(6, Texts().Count(t => t == "Steam · Unity Mono · uses your own copy"));
            Assert.Equal(6, Texts().Count(t => t == "Steam page ↗"));
            // None is installed on the test machine, so every card offers the Steam download, and so does the
            // setup panel of the game the app selects on load.
            Assert.Equal(7, Texts().Count(t => t == "Get it in Steam"));
            Assert.Equal(6, Texts().Count(t => t == "Not installed on this PC yet"));

            // Selecting a Steam game offers to add the director to the player's own copy, not a ZIP import.
            typeof(MainWindow).GetField("_selectedGame", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, games[^1]);
            typeof(MainWindow).GetMethod("RenderPage", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, []);
            await Dispatcher.UIThread.InvokeAsync(() => { });
            Assert.Contains("Add to my Steam game", Texts());
            Assert.Contains(Texts(), t => t.Contains("isn't installed on this PC yet", StringComparison.Ordinal));
            Assert.Contains(Texts(), t => t.Contains("public lobbies", StringComparison.Ordinal));
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b => b.IsVisible && b.Content is TextBlock { Text: "Use a ZIP on this PC" });

            if (!string.IsNullOrWhiteSpace(screenshot))
            {
                for (var i = 0; i < 60 && window.GetVisualDescendants().OfType<Image>().Count(img => img.Source is not null) < games.Length; i++)
                {
                    await Task.Delay(250);
                    Dispatcher.UIThread.RunJobs();
                }
                window.CaptureRenderedFrame()!.Save(screenshot + "-library.png");
            }
            window.Close();
        }
        finally { Directory.Delete(root, true); }
    }
}
