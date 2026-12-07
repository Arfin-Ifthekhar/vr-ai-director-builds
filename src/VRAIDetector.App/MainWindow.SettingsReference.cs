using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private Control BuildSettingsReferencePage()
    {
        var page = Ui.Stack(30);
        page.Children.Add(PageHeading("Workspace", "Settings", "Make the workspace yours."));
        page.Children.Add(Tabs(["General", "Account", "Appearance", "Shortcuts", "Storage", "Log history", "Developer access"], _settingsTab,
            name => { _settingsTab = name; RenderPage(); }));
        page.Children.Add(_settingsTab switch
        {
            "Appearance" => SettingsAppearance(), "Shortcuts" => SettingsShortcuts(),
            "Storage" => SettingsStorage(), "Developer access" => SettingsCreator(), "Log history" => SettingsLogHistory(),
            "Account" => Ui.Card(GoogleAccountCard(), solid: _preferences.ReduceTransparency), _ => SettingsGeneral()
        });
        return page;
    }

    private Control SettingsGeneral()
    {
        var card = Ui.Stack(22);
        card.Children.Add(Ui.Subheading("Workspace preferences"));
        card.Children.Add(EditableSetting("Catalog URL", _preferences.CatalogUrl, async value =>
        {
            if (value.Length > 0 && !VRAIDetector.Core.ManifestValidator.IsPublicHttpsUrl(value))
                throw new ArgumentException("Catalog URL must be a public HTTPS address.");
            if (!string.Equals(value, _preferences.CatalogUrl, StringComparison.OrdinalIgnoreCase) && _creator is { } oldSession)
            {
                _creator = null;
                try { await _services.Catalog.LogoutAsync(oldSession); }
                catch (Exception ex) { _serviceErrors["Creator logout"] = ex.Message; }
            }
            _preferences = _preferences with { CatalogUrl = value };
            await SavePreferencesAsync();
            _catalog = await _services.Catalog.GetCatalogAsync();
        }));
        card.Children.Add(EditableSetting("RTMPS server", _preferences.StreamServerUrl, async value =>
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "rtmps")
                throw new ArgumentException("Stream server must use RTMPS.");
            _preferences = _preferences with { StreamServerUrl = value };
            await SavePreferencesAsync();
        }));
        card.Children.Add(EditableSetting("Video bitrate (Kbps)", _preferences.BitrateKbps.ToString(), async value =>
        {
            if (!int.TryParse(value, out var bitrate) || bitrate is < 1000 or > 20000)
                throw new ArgumentException("Bitrate must be between 1,000 and 20,000 Kbps.");
            _preferences = _preferences with { BitrateKbps = bitrate };
            await SavePreferencesAsync();
        }));
        card.Children.Add(Ui.Divider());
        card.Children.Add(Ui.Subheading("Workspace accessibility"));
        card.Children.Add(PreferenceToggle("Reduce transparency", _preferences.ReduceTransparency,
            value => _preferences = _preferences with { ReduceTransparency = value }));
        card.Children.Add(PreferenceToggle("Larger interface text", _preferences.LargeText,
            value => _preferences = _preferences with { LargeText = value }));
        card.Children.Add(InfoBanner("Changes saved locally", "Bitrate changes take effect after restart. RTMPS destination changes are used on the next stream."));
        card.Children.Add(Ui.Button("Open workspace guide", () => _ = ShowWorkspaceGuideAsync()));
        card.Children.Add(Ui.Divider());
        card.Children.Add(BuildUpdateControls());
        var surface = Ui.Card(card, solid: _preferences.ReduceTransparency);
        return surface;
    }

    private Control SettingsAppearance()
    {
        var look = Ui.Stack(13);
        look.Children.Add(Ui.Subheading("Light, by design."));
        var swatch = new Border
        {
            Height = 145, CornerRadius = new CornerRadius(13),
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = [new GradientStop(Color.Parse("#D5EAF4"), 0), new GradientStop(Color.Parse("#DDD5F4"), .6), new GradientStop(Color.Parse("#DDF0F2"), 1)]
            },
            Child = new Border { Margin = new Thickness(18), CornerRadius = new CornerRadius(11),
                Background = Ui.Surface, Padding = new Thickness(12),
                Child = Ui.Text("VR AI Director\nPearl glass workspace", 13, true) }
        };
        look.Children.Add(swatch);
        look.Children.Add(Ui.Caption("Pearl surfaces, black accents, and glass at 40% transparency. A light-only workspace."));
        look.Children.Add(HealthRow("Glass material", "40% transparent", false));
        var accessibility = Ui.Stack(13);
        accessibility.Children.Add(Ui.Subheading("Accessibility"));
        accessibility.Children.Add(PreferenceToggle("Reduce transparency", _preferences.ReduceTransparency,
            v => _preferences = _preferences with { ReduceTransparency = v }));
        accessibility.Children.Add(PreferenceToggle("Larger interface text", _preferences.LargeText,
            v => _preferences = _preferences with { LargeText = v }));
        accessibility.Children.Add(InfoBanner("Clear focus", "Keyboard focus, labels and opaque text remain visible across the workspace."));
        return TwoCards(Ui.Card(look, solid: _preferences.ReduceTransparency),
            Ui.Card(accessibility, solid: _preferences.ReduceTransparency));
    }

    private Control SettingsShortcuts()
    {
        var card = Ui.Stack(11);
        card.Children.Add(Ui.Subheading("Keyboard shortcuts"));
        foreach (var (name, key) in new[] { ("Studio", "Ctrl+1"), ("Game library", "Ctrl+2"),
            ("AI director", "Ctrl+3"), ("Audio mixer", "Ctrl+4"), ("Broadcast", "Ctrl+5"),
            ("Sessions", "Ctrl+6"), ("System health", "Ctrl+7"), ("Settings", "Ctrl+8"),
            ("Cancel active work", "Esc") }) card.Children.Add(HealthRow(name, key, false));
        return Ui.Card(card, solid: _preferences.ReduceTransparency);
    }

    private Control SettingsStorage()
    {
        var card = Ui.Stack(15);
        card.Children.Add(Ui.Subheading("Local storage"));
        card.Children.Add(EditableSetting("Export folder", _preferences.ExportDirectory, async value =>
        {
            _preferences = _preferences with { ExportDirectory = value };
            await SavePreferencesAsync();
            _prepared = await _services.Preparation.GetPreparedGamesAsync(value);
        }, browse: true));
        card.Children.Add(EditableSetting("Recording folder", _preferences.RecordingDirectory, async value =>
        {
            _preferences = _preferences with { RecordingDirectory = value };
            await SavePreferencesAsync();
        }, browse: true));
        card.Children.Add(EditableSetting("Media runtime folder", _preferences.MediaRuntimeDirectory, async value =>
        {
            _preferences = _preferences with { MediaRuntimeDirectory = value };
            await SavePreferencesAsync();
        }, browse: true));
        card.Children.Add(Ui.Caption("The export folder changes immediately. Recording and media runtime folders take effect after app restart."));
        return Ui.Card(card, solid: _preferences.ReduceTransparency);
    }

    private Control SettingsCreator()
    {
        var card = Ui.Stack(13);
        card.Children.Add(Ui.Subheading("Developer access"));
        card.Children.Add(Ui.Caption(_creator is null ?
            "Log in to publish a versioned game manifest. The catalog server verifies authorization." :
            $"Signed in · session expires {_creator.ExpiresAt.ToLocalTime():g}"));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var login = Ui.Button(_creator is null ? "Log in" : "Log out", () => _ = _creator is null ? LoginCreatorAsync() : LogoutCreatorAsync());
        login.IsEnabled = !_busy;
        row.Children.Add(login);
        var add = Ui.Button("Add game", () => _ = AddGameAsync(), primary: true);
        add.IsEnabled = _creator?.ExpiresAt > DateTimeOffset.UtcNow && !_busy;
        row.Children.Add(add);
        var import = Ui.Button("Import manifest", () => _ = ImportManifestAsync());
        import.IsEnabled = _creator?.ExpiresAt > DateTimeOffset.UtcNow && !_busy;
        ToolTip.SetTip(import, "Add a game built with the VR AI Director Game Builder (its output/manifest.json).");
        row.Children.Add(import);
        card.Children.Add(row);
        card.Children.Add(InfoBanner("Verified by the server", "Add game requests are checked against your developer session and validated manifest fields."));
        var accessCard = Ui.Card(card, solid: _preferences.ReduceTransparency);
        if (_creator is null) return accessCard;
        var stack = Ui.Stack(16);
        stack.Children.Add(accessCard);
        stack.Children.Add(DeveloperBuildsCard());
        stack.Children.Add(DeveloperGamesCard());
        if (_builds.Any(b => !b.IsFinished)) EnsureBuildPolling();
        return stack;
    }
}
