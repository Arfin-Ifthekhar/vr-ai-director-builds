using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VRAIDetector.Core;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private Control BuildLibraryReferencePage()
    {
        var page = Ui.Stack(30);
        page.Children.Add(PageHeading("Create", "Game library", "Pick a game, set it up with the AI director, then launch it.",
            _creator is null ? null : Ui.Button("＋  Add game", () => { _settingsTab = "Developer access"; Navigate("settings"); })));
        var toolbar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        Ui.Place(toolbar, Tabs(["All games", "Ready to launch", "Updates"], _libraryTab,
            name => { _libraryTab = name; RenderPage(); }), 0);
        var search = Ui.Input(_librarySearch, "Search games");
        search.Width = 205; search.Height = 39; search.VerticalAlignment = VerticalAlignment.Center;
        var catalogArea = Ui.Stack(12);
        search.TextChanged += (_, _) => { _librarySearch = search.Text ?? ""; PopulateReferenceCatalog(catalogArea); };
        Ui.Place(toolbar, search, 1);
        page.Children.Add(toolbar);
        // The selected game's setup sits above the list, so choosing Select game shows it straight away.
        if (_selectedGame is not null && _libraryTab != "Updates") page.Children.Add(BuildPreparationPanel());
        PopulateReferenceCatalog(catalogArea);
        page.Children.Add(catalogArea);
        page.Children.Add(InfoBanner("Compatibility comes first.",
            "Steam games use your own copy: your Steam account must own them, and you install them in Steam first. A game marked Unverified hasn't been tested with the director yet; a developer can test it and mark it Supported."));
        var exports = Ui.Stack(10);
        exports.Children.Add(Ui.Subheading("Ready to launch"));
        if (_prepared.Count == 0) exports.Children.Add(Ui.Caption("Nothing prepared yet. Select a game above to add VR AI Director to it."));
        foreach (var game in _prepared)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
            var info = Ui.Stack(4); info.Children.Add(Ui.Text(game.Title, 13, true));
            info.Children.Add(Ui.Caption(game.SteamAppId is null ? game.ExportDirectory : $"Steam · director added to {game.GameDirectory}"));
            Ui.Place(row, info, 0);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
            actions.Children.Add(Ui.Button("Open folder", () => _ = OpenFolderAsync(game.GameDirectory)));
            var remove = Ui.Button(game.SteamAppId is null ? "Delete" : "Remove director", () => _ = RemovePreparedAsync(game));
            remove.IsEnabled = _gameSession is null && !_busy;
            actions.Children.Add(remove);
            var launch = Ui.Button("Launch", () => _ = LaunchGameAsync(game), primary: true);
            launch.IsEnabled = _gameSession is null && !_busy;
            actions.Children.Add(launch);
            Ui.Place(row, actions, 1);
            exports.Children.Add(row);
            exports.Children.Add(Ui.Divider());
        }
        page.Children.Add(Ui.Card(exports, solid: _preferences.ReduceTransparency));
        return page;
    }

    private void PopulateReferenceCatalog(StackPanel area)
    {
        area.Children.Clear();
        if (_libraryTab == "Updates")
        {
            area.Children.Add(EmptyCatalogCard("No update feed yet", "The catalog publishes verified game manifests. Update tracking is not available in this release.", "View all games", () =>
            { _libraryTab = "All games"; RenderPage(); }));
            return;
        }
        if (_catalog is null)
        {
            area.Children.Add(EmptyCatalogCard("Catalog unavailable", "Check your HTTPS catalog URL and connection in Settings.", "Open Settings", () => { _settingsTab = "General"; Navigate("settings"); }));
            return;
        }
        var games = _catalog.Games.Where(g => g.Title.Contains(_librarySearch, StringComparison.OrdinalIgnoreCase) ||
            g.Id.Contains(_librarySearch, StringComparison.OrdinalIgnoreCase));
        if (_libraryTab == "Ready to launch") games = games.Where(g => _prepared.Any(p => p.GameId == g.Id));
        var list = games.ToArray();
        if (list.Length == 0)
        {
            var title = _libraryTab == "Ready to launch" ? "No ready games yet" : _librarySearch.Length > 0 ? "No matching games" : "Your game library starts here";
            var message = _libraryTab == "Ready to launch" ? "Prepare a supported game to see it here." :
                _librarySearch.Length > 0 ? "Try another name or identifier." :
                "A developer can publish a verified game through Settings → Developer access → Add game. Set a catalog URL in Settings to load shared games.";
            if (_librarySearch.Length == 0 && _libraryTab == "All games")
                area.Children.Add(TwoCards(
                    EmptyLibraryIllustratedCard(title, message, "Developer access", () => { _settingsTab = "Developer access"; Navigate("settings"); }),
                    EmptyLibraryIllustratedCard("Bring a supported world", "A developer publishes a versioned manifest. VR AI Director verifies the original build before preparation.",
                        "How to add a game", () => { _settingsTab = "Developer access"; Navigate("settings"); })));
            else area.Children.Add(EmptyCatalogCard(title, message,
                _libraryTab == "Ready to launch" ? "View all games" : "Developer access",
                () => { if (_libraryTab == "Ready to launch") { _libraryTab = "All games"; RenderPage(); } else { _settingsTab = "Developer access"; Navigate("settings"); } }));
            return;
        }
        area.Children.Add(Ui.Caption(_catalog.IsCached ? $"Cached catalog · fetched {_catalog.FetchedAt:g}" :
            $"{list.Length} {(list.Length == 1 ? "game" : "games")} · updated {_catalog.FetchedAt:g}"));
        if (_catalog.Notice is not null) area.Children.Add(Ui.Caption(_catalog.Notice));
        for (var i = 0; i < list.Length; i += 2)
        {
            var first = BuildGameCard(list[i]);
            if (i + 1 < list.Length) area.Children.Add(TwoCards(first, BuildGameCard(list[i + 1])));
            else area.Children.Add(first);
        }
    }

    private Control EmptyCatalogCard(string title, string message, string actionLabel, Action action)
    {
        var stack = Ui.Stack(12);
        stack.HorizontalAlignment = HorizontalAlignment.Center;
        stack.VerticalAlignment = VerticalAlignment.Center;
        stack.Children.Add(new TextBlock { Text = "◇", FontSize = 32, Foreground = Ui.MutedBrush,
            HorizontalAlignment = HorizontalAlignment.Center });
        stack.Children.Add(Ui.Text(title, 19, true));
        stack.Children.Add(Ui.Caption(message));
        var button = Ui.Button(actionLabel, action, primary: true); button.HorizontalAlignment = HorizontalAlignment.Center;
        stack.Children.Add(button);
        return Ui.Card(new Grid { MinHeight = 245, Children = { stack } }, solid: _preferences.ReduceTransparency);
    }

    private Control EmptyLibraryIllustratedCard(string title, string message, string actionLabel, Action action)
    {
        var art = new Grid { Height = _compact ? 150 : 220, ClipToBounds = true };
        art.Children.Add(LandscapeIllustration.Create());
        var label = Ui.Pill("ILLUSTRATION · NO GAME BUILD");
        label.Margin = new Thickness(15); label.VerticalAlignment = VerticalAlignment.Top;
        art.Children.Add(label);
        var body = Ui.Stack(12);
        body.Margin = new Thickness(24, 19, 24, 22);
        body.Children.Add(Ui.Text(title, 18, true));
        body.Children.Add(Ui.Caption(message));
        body.Children.Add(Ui.Button(actionLabel, action, primary: true));
        var content = Ui.Stack(0);
        content.Children.Add(art); content.Children.Add(body);
        return new Border
        {
            Child = content,
            MinHeight = _compact ? 330 : 430,
            Background = _preferences.ReduceTransparency ? Ui.SurfaceSolid : Ui.Surface,
            BorderBrush = new SolidColorBrush(Ui.Line), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18), ClipToBounds = true
        };
    }

    private Control BuildGameCard(GameManifest game)
    {
        var card = Ui.Stack(0);
        var art = new Grid { Height = _compact ? 150 : 220 };
        art.Children.Add(CoverArt(game));
        var pill = Ui.Pill(game.Compatibility.ToString(), game.Compatibility != CompatibilityStatus.Supported);
        pill.Margin = new Thickness(13); pill.VerticalAlignment = VerticalAlignment.Top;
        art.Children.Add(pill);
        card.Children.Add(new Border { Child = art, CornerRadius = new CornerRadius(16, 16, 0, 0), ClipToBounds = true });
        var body = Ui.Stack(8); body.Margin = new Thickness(17, 13, 17, 17);
        body.Children.Add(Ui.Text(game.Title, 16, true));
        body.Children.Add(Ui.Caption(IsSteamGame(game) ? "Steam · Unity Mono · uses your own copy" : $"{EngineLabel(game)} · Version {game.Version}"));
        body.Children.Add(Ui.Caption(string.IsNullOrWhiteSpace(game.CompatibilityNotes) ? game.Description : game.CompatibilityNotes));
        var steam = IsSteamGame(game);
        var needsDownload = steam && !IsInstalledInSteam(game);
        if (steam) body.Children.Add(Ui.Caption(needsDownload ? "Not installed on this PC yet" : "✓ Installed in Steam"));
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        void Add(Button button) { button.Margin = new Thickness(0, 0, 8, 8); buttons.Children.Add(button); }
        if (needsDownload) Add(Ui.Button("Get it in Steam", () => _ = DownloadWithSteamAsync(game), primary: true));
        Add(Ui.Button(_selectedGame?.Id == game.Id ? "✓ Selected" : "Select game", () =>
        { _selectedGame = game; RenderPage(); }, primary: !needsDownload && _selectedGame?.Id != game.Id));
        var prepared = _prepared.FirstOrDefault(p => p.GameId == game.Id);
        if (prepared is not null)
        {
            var launch = Ui.Button("Launch", () => _ = LaunchGameAsync(prepared));
            launch.IsEnabled = _gameSession is null && !_busy;
            Add(launch);
        }
        if (steam) Add(Ui.Button("Steam page ↗", () => OpenInBrowser(SteamStoreUrl(game))));
        body.Children.Add(buttons);
        card.Children.Add(body);
        var selected = _selectedGame?.Id == game.Id;
        return new Border { Child = card, MinHeight = _compact ? 330 : 430,
            Background = _preferences.ReduceTransparency ? Ui.SurfaceSolid : Ui.Surface,
            BorderBrush = selected ? new SolidColorBrush(Color.Parse("#426CE9")) : new SolidColorBrush(Ui.Line), BorderThickness = new Thickness(selected ? 2 : 1), CornerRadius = new CornerRadius(17), ClipToBounds = true };
    }

    /// <summary>Readable engine names for game cards.</summary>
    private static string EngineLabel(GameManifest game) => game.Engine switch
    {
        "unity-mono" => "Unity (Mono)",
        "unity-il2cpp" => "Unity (IL2CPP)",
        var other => other,
    };

    private Control BuildPreparationPanel()
    {
        var prep = Ui.Stack(10);
        var steam = IsSteamGame(_selectedGame!);
        prep.Children.Add(Ui.Subheading(steam ? "Add VR AI Director" : "Set up this game"));
        prep.Children.Add(Ui.Text(steam ? _selectedGame!.Title : $"{_selectedGame!.Title} · {_selectedGame.Version}", 13, true));
        prep.Children.Add(Ui.Caption(steam
            ? "Install the game in Steam first. VR AI Director finds it in your Steam library and adds the BepInEx loader and the director plugin to its folder. No game files are replaced, and Remove director takes the added files out again. Steam starts automatically when you launch."
            : $"Downloads the game, checks every file against its published fingerprint and sets it up in {_preferences.ExportDirectory}. {(_selectedGame.Integration == GameIntegrationKind.BuiltIn ? "The AI director is already built into this game." : "The AI director plugin is added to it.")}"));
        if (!string.IsNullOrWhiteSpace(_selectedGame.CompatibilityNotes)) prep.Children.Add(Ui.Caption(_selectedGame.CompatibilityNotes));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var download = Ui.Button(steam ? "Add to my Steam game" : "Download and set up", () => _ = PrepareGameAsync(null), primary: !steam || IsInstalledInSteam(_selectedGame));
        var import = Ui.Button("Use a ZIP on this PC", () => _ = PickArchiveAsync());
        download.IsEnabled = import.IsEnabled = !_busy && UiReadiness.CanPrepare(_selectedGame, developerTesting: _creator is not null);
        import.IsVisible = !steam;
        if (_selectedGame.Compatibility == CompatibilityStatus.Unverified)
            prep.Children.Add(Ui.Caption(_creator is null ? (steam
                    ? "The director hasn't been tested with this game yet, so it can't be added yet. Developers can log in under Settings → Developer access to test it."
                    : "This build is still being tested and can't be installed yet. Developers can log in under Settings → Developer access to install it and test it.")
                : "Unverified build: you're logged in as a developer, so you can install it to test it."));
        if (steam && !IsInstalledInSteam(_selectedGame))
        {
            var selected = _selectedGame;
            actions.Children.Add(Ui.Button("Get it in Steam", () => _ = DownloadWithSteamAsync(selected), primary: true));
            prep.Children.Add(Ui.Caption($"{selected.Title} isn't installed on this PC yet. Get it in Steam first (your Steam account must own it); this page updates once it's installed."));
        }
        actions.Children.Add(download); actions.Children.Add(import);
        if (_creator is null && _selectedGame.Compatibility == CompatibilityStatus.Unverified)
            actions.Children.Add(Ui.Button("Developer login", () => { _settingsTab = "Developer access"; Navigate("settings"); }));
        // Cancel here stops the setup only; it used to stay red (and cancel the launch) after the game was ready.
        if (_busy && _busyLabel == "Prepare game") actions.Children.Add(Ui.Button("Cancel", CancelWork, danger: true));
        prep.Children.Add(actions);
        if (PipelineCard() is { } pipeline) { prep.Children.Add(Ui.Divider()); prep.Children.Add(pipeline); }
        return Ui.Card(prep, solid: _preferences.ReduceTransparency);
    }
}
