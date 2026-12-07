using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VRAIDetector.Core;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private Control BuildDirectorReferencePage()
    {
        var page = Ui.Stack(30);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(Ui.Button("Save preset", () => _ = SaveDirectorPresetAsync()));
        var safe = Ui.Button("Safe view", () => _ = SendDirectorAsync(new DirectorCommand(DirectorCommandKind.SafeView)));
        safe.IsEnabled = _telemetry is { Connected: true, Ready: true } && !_busy;
        actions.Children.Add(safe);
        page.Children.Add(PageHeading("Create", "AI director", "Good framing. Better storytelling.", actions));
        page.Children.Add(Tabs(["Overview", "Camera rules", "Behavior", "Presets"], _directorTab,
            name => { _directorTab = name; RenderPage(); }));
        if (_directorTab == "Presets")
        {
            page.Children.Add(BuildDirectorPresetsPage());
            return page;
        }
        if (_directorTab == "Camera rules")
        {
            page.Children.Add(DirectorCameraRules());
            return page;
        }
        if (_directorTab == "Behavior")
        {
            page.Children.Add(DirectorSteadyHand());
            page.Children.Add(InfoBanner("Live control", "These settings are sent to the running director. A disconnected game cannot receive changes."));
            return page;
        }
        var style = Ui.Stack(24);
        style.Children.Add(Ui.Subheading("Directing style"));
        style.Children.Add(StyleChoice("Balanced", "Clear subjects and varied coverage."));
        style.Children.Add(StyleChoice("Action", "Follow the energy with purposeful cuts."));
        style.Children.Add(StyleChoice("Calm", "Wider views and slower changes."));
        var styleCard = Ui.Card(style, solid: _preferences.ReduceTransparency);
        page.Children.Add(TwoCards(styleCard, DirectorSteadyHand()));
        var decisions = Ui.Stack(12);
        decisions.Children.Add(Ui.Subheading("Recent decisions"));
        _directorPageTelemetry = Ui.Caption(_telemetry is null ? "No director telemetry yet." :
            $"Scene: {_telemetry.Scene} · Shot: {_telemetry.Shot} · Style: {_telemetry.Style}");
        decisions.Children.Add(_directorPageTelemetry);
        _directorDecisionList = Ui.Stack(12);
        FillDirectorDecisions(_directorDecisionList);
        decisions.Children.Add(_directorDecisionList);
        var decisionsCard = Ui.Card(decisions, solid: _preferences.ReduceTransparency);
        page.Children.Add(decisionsCard);
        return page;
    }

    private StackPanel? _directorDecisionList;

    /// <summary>The last shots the director chose. Updated in place on each new shot, so the page (and a slider the
    /// player is dragging) isn't rebuilt every few seconds.</summary>
    private void FillDirectorDecisions(StackPanel list)
    {
        list.Children.Clear();
        if (_directorHistory.Count == 0)
        {
            var empty = Ui.Stack(9);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.VerticalAlignment = VerticalAlignment.Center;
            empty.Children.Add(Ui.Icon("director", Ui.MutedBrush, 30));
            empty.Children.Add(Ui.Text("No director decisions yet", 14, true));
            empty.Children.Add(Ui.Caption("Shot decisions appear when a connected game reports them."));
            list.Children.Add(new Grid { MinHeight = 150, Children = { empty } });
        }
        foreach (var item in _directorHistory.Take(5))
        {
            var row = Ui.Stack(4);
            row.Children.Add(Ui.Text(item.Shot + " selected", 12, true));
            row.Children.Add(Ui.Caption($"{item.At:t} · {item.Scene}"));
            list.Children.Add(row);
        }
    }

    private Control StyleChoice(string name, string description)
    {
        var copy = Ui.Stack(5);
        copy.Children.Add(Ui.Text(name, 13, true));
        copy.Children.Add(Ui.Caption(description));
        var selected = (_telemetry?.Style ?? _requestedStyle) == name;
        var contents = Ui.Columns(new GridLength(25), new GridLength(1, GridUnitType.Star), new GridLength(25));
        contents.ColumnSpacing = 12;
        Ui.Place(contents, Ui.Icon("director", Ui.InkBrush, 20), 0);
        Ui.Place(contents, copy, 1);
        Ui.Place(contents, Ui.Text(selected ? "●" : "○", 18, false, Ui.MutedBrush), 2);
        var button = new Button
        {
            Content = contents, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 102,
            Background = selected ? Ui.Soft : Ui.Surface,
            BorderBrush = selected ? Ui.InkBrush : new SolidColorBrush(Ui.Line),
            BorderThickness = new Thickness(selected ? 1.5 : 1), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(19), IsEnabled = !_busy
        };
        button.Click += (_, _) =>
        {
            if (_telemetry is not { Connected: true, Ready: true })
                _ = ShowMessageAsync("Director unavailable", "Launch a supported game and wait for the director connection before changing style.");
            else _ = SendDirectorAsync(new DirectorCommand(DirectorCommandKind.SetStyle, name));
        };
        return button;
    }

    private Control DirectorSteadyHand()
    {
        var settings = Ui.Stack(15);
        settings.Children.Add(Ui.Subheading("A steady hand"));
        var auto = Ui.ToggleSwitch(_autoDirector, "Automatic direction");
        auto.IsCheckedChanged += (_, _) =>
        {
            if (auto.IsChecked == _autoDirector) return;
            if (_telemetry is not { Connected: true, Ready: true } || _busy)
            {
                auto.IsChecked = _autoDirector;
                _ = ShowMessageAsync("Director unavailable", "Launch a supported game before changing automatic direction.");
                return;
            }
            if (auto.IsChecked == true) _ = SendDirectorAsync(new DirectorCommand(DirectorCommandKind.Automatic));
            else if (_telemetry is { Ready: true }) _ = SendDirectorAsync(new DirectorCommand(DirectorCommandKind.LockShot, _telemetry.Shot));
        };
        var autoRow = Ui.Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        var autoCopy = Ui.Stack(5);
        autoCopy.Children.Add(Ui.Text("Automatic direction", 12, true));
        autoCopy.Children.Add(Ui.Caption("The connected director selects the program angle."));
        Ui.Place(autoRow, autoCopy, 0); Ui.Place(autoRow, auto, 1);
        settings.Children.Add(autoRow);
        settings.Children.Add(Ui.Divider());
        settings.Children.Add(DirectorSlider("Camera smoothing (seconds)", 0, 10, _smoothingSeconds,
            v => { _smoothingSeconds = v; return new DirectorCommand(DirectorCommandKind.SetSmoothing, Number: v); }));
        settings.Children.Add(DirectorSlider("Minimum shot length (seconds)", 0, 30, _minimumShotSeconds,
            v => { _minimumShotSeconds = v; return new DirectorCommand(DirectorCommandKind.SetMinimumShotSeconds, Number: v); }));
        settings.Children.Add(InfoBanner("Steady output", "Holding a shot keeps the viewpoint steady while program frames continue to update."));
        var card = Ui.Card(settings, solid: _preferences.ReduceTransparency);
        return card;
    }

    private Control DirectorCameraRules()
    {
        var stack = Ui.Stack(13);
        stack.Children.Add(Ui.Subheading("Program camera angles"));
        stack.Children.Add(Ui.Caption("Select a shot to lock the running director. These controls require an authenticated, ready plugin."));
        var row = new WrapPanel { Orientation = Orientation.Horizontal, ItemWidth = _compact ? 140 : 180, ItemHeight = 43 };
        foreach (var name in new[] { "Wide", "Follow", "Orbit", "CloseUp" })
        {
            var button = Ui.Button(name, () => _ = SendDirectorAsync(new DirectorCommand(DirectorCommandKind.LockShot, name)));
            button.IsEnabled = _telemetry is { Connected: true, Ready: true } && !_busy;
            row.Children.Add(button);
        }
        stack.Children.Add(row);
        var automatic = Ui.Button("Return to automatic", () => _ = SendDirectorAsync(new DirectorCommand(DirectorCommandKind.Automatic)));
        automatic.IsEnabled = _telemetry is { Connected: true, Ready: true } && !_busy;
        stack.Children.Add(automatic);
        return Ui.Card(stack, solid: _preferences.ReduceTransparency);
    }
}
