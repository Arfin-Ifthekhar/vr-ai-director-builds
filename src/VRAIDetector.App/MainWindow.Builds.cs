using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using VRAIDetector.Core;

namespace VRAIDetector.App;

/// <summary>Developer access: build open-source Unity VR games from GitHub and mark them Supported after testing.</summary>
public sealed partial class MainWindow
{
    private IReadOnlyList<GameBuild> _builds = [];
    private string? _buildsError;
    private string _buildRepository = "", _buildTitle = "";
    private DispatcherTimer? _buildPoll;

    private Control DeveloperBuildsCard()
    {
        var card = Ui.Stack(13);
        card.Children.Add(Ui.Subheading("Build a game from GitHub"));
        card.Children.Add(Ui.Caption("Paste the link of an open-source Unity VR game. The build service checks its licence, builds it for Windows with VR AI Director built in and adds it to everyone's game library as Unverified. Large games take up to a few hours."));
        var repository = Ui.Input(_buildRepository, "https://github.com/oculus-samples/Unity-FirstHand");
        repository.TextChanged += (_, _) => _buildRepository = repository.Text ?? "";
        var title = Ui.Input(_buildTitle, "Optional, for example First Hand");
        title.MaxLength = 120;
        title.TextChanged += (_, _) => _buildTitle = title.Text ?? "";
        card.Children.Add(Labeled("GitHub repository", repository, "Public repositories with an open-source licence (MIT, Apache, BSD, GPL…) only."));
        card.Children.Add(Labeled("Title in the library", title));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var start = Ui.Button("Start build", () => _ = StartGameBuildAsync(), primary: true);
        start.IsEnabled = !_busy;
        actions.Children.Add(start);
        var refresh = Ui.Button("Refresh", () => _ = RefreshBuildsAsync(render: true));
        refresh.IsEnabled = !_busy;
        actions.Children.Add(refresh);
        card.Children.Add(actions);
        card.Children.Add(Ui.Divider());
        card.Children.Add(Ui.Text("Recent builds", 13, true));
        if (_buildsError is not null) card.Children.Add(Ui.Text(_buildsError, 12, false, Ui.RedBrush));
        if (_builds.Count == 0) card.Children.Add(Ui.Caption("No builds yet."));
        foreach (var build in _builds.Take(8)) card.Children.Add(BuildRow(build));
        return Ui.Card(card, solid: _preferences.ReduceTransparency);
    }

    private Control BuildRow(GameBuild build)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        var text = Ui.Stack(2);
        text.Children.Add(Ui.Text($"{build.Title} · {build.Repository}", 13, true));
        text.Children.Add(Ui.Caption(build.Message.Length > 0 ? build.Message : StatusLabel(build.Status)));
        text.Children.Add(Ui.Caption($"Started {build.CreatedAt.ToLocalTime():g}"));
        Ui.Place(row, text, 0);
        var side = new StackPanel { Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        side.Children.Add(Ui.Pill(StatusLabel(build.Status), build.Status is "failed" or "cancelled"));
        if (Uri.TryCreate(build.RunUrl, UriKind.Absolute, out var run) && run.Host == "github.com")
            side.Children.Add(Ui.Button("View log ↗", () => OpenInBrowser(run.AbsoluteUri)));
        Ui.Place(row, side, 1);
        return row;
    }

    private static string StatusLabel(string status) => status switch
    {
        "queued" => "Queued", "preparing" => "Checking", "building" => "Building", "publishing" => "Publishing",
        "published" => "In library", "failed" => "Failed", "cancelled" => "Cancelled", _ => status
    };

    private Control DeveloperGamesCard()
    {
        var card = Ui.Stack(13);
        card.Children.Add(Ui.Subheading("Test and approve games"));
        card.Children.Add(Ui.Caption("New builds start as Unverified. While you're logged in you can install an Unverified game from the Game library to test it with your headset. When it works, mark it Supported so everyone can install it."));
        var games = (_catalog?.Games ?? []).OrderBy(g => g.Compatibility == CompatibilityStatus.Unverified ? 0 : 1).ThenBy(g => g.Title).ToArray();
        if (games.Length == 0) card.Children.Add(Ui.Caption("No games in the library yet."));
        foreach (var game in games.Take(20))
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
            var text = Ui.Stack(2);
            text.Children.Add(Ui.Text($"{game.Title} · {game.Version}", 13, true));
            text.Children.Add(Ui.Caption(game.Integration switch
            {
                GameIntegrationKind.BuiltIn => "Director built in by the build service",
                GameIntegrationKind.Steam => "Steam game · director added to the player's own copy",
                _ => "Director added with the plugin loader",
            }));
            Ui.Place(row, text, 0);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            buttons.Children.Add(Ui.Pill(game.Compatibility.ToString(), game.Compatibility != CompatibilityStatus.Supported));
            foreach (var (label, status) in new[] { ("Mark supported", CompatibilityStatus.Supported), ("Mark unsupported", CompatibilityStatus.Unsupported), ("Back to unverified", CompatibilityStatus.Unverified) })
            {
                if (status == game.Compatibility) continue;
                var button = Ui.Button(label, () => _ = SetGameCompatibilityAsync(game, status), primary: status == CompatibilityStatus.Supported);
                button.IsEnabled = !_busy;
                buttons.Children.Add(button);
            }
            Ui.Place(row, buttons, 1);
            card.Children.Add(row);
        }
        return Ui.Card(card, solid: _preferences.ReduceTransparency);
    }

    private Task StartGameBuildAsync() => RunAsync("Start build", async ct =>
    {
        if (_creator is null) throw new InvalidOperationException("Log in with developer access first.");
        var build = await _services.Catalog.StartBuildAsync(_buildRepository, _buildTitle, _creator, ct);
        _buildRepository = "";
        _buildTitle = "";
        _builds = [build, .. _builds.Where(b => b.Id != build.Id)];
        _buildsError = null;
        EnsureBuildPolling();
    });

    private async Task RefreshBuildsAsync(bool render)
    {
        if (_creator is null) return;
        try
        {
            _builds = await _services.Catalog.GetBuildsAsync(_creator);
            _buildsError = null;
            if (_builds.Any(b => b.Status == "published" && b.UpdatedAt > DateTimeOffset.UtcNow.AddMinutes(-10)))
                _catalog = await _services.Catalog.GetCatalogAsync();
        }
        catch (Exception ex) { _buildsError = "Could not load builds: " + ex.Message; }
        if (render && !_busy && _page == "settings" && _settingsTab == "Developer access") RenderPage();
    }

    /// <summary>Refreshes build progress every 20 seconds while the Developer access tab is open and a build is running.</summary>
    private void EnsureBuildPolling()
    {
        if (_buildPoll is not null) return;
        _buildPoll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _buildPoll.Tick += async (_, _) =>
        {
            var visible = _page == "settings" && _settingsTab == "Developer access" && _creator is not null && !_shutdownStarted;
            if (!visible || _builds.All(b => b.IsFinished)) { _buildPoll?.Stop(); _buildPoll = null; return; }
            await RefreshBuildsAsync(render: true);
        };
        _buildPoll.Start();
    }

    private async Task SetGameCompatibilityAsync(GameManifest game, CompatibilityStatus status)
    {
        if (_creator is null) return;
        if (status == CompatibilityStatus.Supported && !await ConfirmAsync("Mark as supported",
                $"Mark {game.Title} {game.Version} as Supported? Everyone will be able to install it. Only do this after testing it with a headset."))
            return;
        await RunAsync("Update compatibility", async ct =>
        {
            await _services.Catalog.SetCompatibilityAsync(game.Id, status, null, _creator, ct);
            _catalog = await _services.Catalog.GetCatalogAsync(ct);
        });
    }

    /// <summary>Adds a game built with the Game Builder (vraid-gamebuilder publish) using its manifest.json.</summary>
    private async Task ImportManifestAsync()
    {
        if (_creator is null) return;
        string? path;
        try
        {
            var picked = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = "Choose the Game Builder's manifest.json", AllowMultiple = false,
                FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("Game manifest") { Patterns = ["manifest.json", "*.json"] }]
            });
            path = picked.FirstOrDefault()?.TryGetLocalPath();
        }
        catch (Exception ex) { await ShowMessageAsync("Cannot open manifest", ex.Message); return; }
        if (path is null) return;
        GameManifest manifest;
        try { manifest = ReadManifest(path); }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException or UnauthorizedAccessException)
        {
            await ShowMessageAsync("Cannot import manifest", ex.Message);
            return;
        }
        var errors = ManifestValidator.Validate(manifest);
        if (errors.Count > 0)
        {
            var hint = string.IsNullOrEmpty(manifest.GameArchive.Url) ? "\n\nThis build has not been published yet. Run: vraid-gamebuilder publish <output folder>" : "";
            await ShowMessageAsync("Cannot import manifest", string.Join("\n", errors) + hint);
            return;
        }
        var director = manifest.Integration == GameIntegrationKind.BuiltIn ? "VR AI Director built in" : "plugin loader";
        if (!await ConfirmAsync("Import game", $"{manifest.Title} {manifest.Version}\n{manifest.WebsiteUrl}\n\nDirector: {director}\nDownload: {manifest.GameArchive.MaximumBytes / 1024d / 1024:0} MiB\n\nIt is added to everyone's game library as {manifest.Compatibility}. Test it, then mark it Supported."))
            return;
        await RunAsync("Import game", async ct =>
        {
            await _services.Catalog.AddGameAsync(manifest, _creator, ct);
            _catalog = await _services.Catalog.GetCatalogAsync(ct);
        });
    }

    internal static GameManifest ReadManifest(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > 64 * 1024) throw new InvalidDataException("The manifest is missing or larger than 64 KiB.");
        return System.Text.Json.JsonSerializer.Deserialize<GameManifest>(File.ReadAllText(path), VRAIDetector.Services.Serialization.Json)
            ?? throw new InvalidDataException("The manifest is empty.");
    }
}
