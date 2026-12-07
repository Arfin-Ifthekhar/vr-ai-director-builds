using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace VRAIDetector.App;

/// <summary>The "Get started" checklist on Studio: the path from a fresh install to a live, AI-directed stream.
/// Each step is ticked from the app's real state, not from clicks.</summary>
public sealed partial class MainWindow
{
    private (string Title, string Detail, bool Done, string Action, Action Run)[] GettingStartedSteps() =>
    [
        ("Sign in with Google", _player is not null ? $"Signed in as {DisplayName(_player)}." : _accountRestored ? "Optional. Keeps your session history on every PC." : "Checking your sign-in…",
            _player is not null, _accountRestored ? "Sign in" : "", () => _ = SignInWithGoogleAsync()),
        ("Set up a game", _prepared.Count == 0 ? "Pick a game in the library. A progress bar shows each step and tells you when it's ready." : $"{_prepared.Count} {(_prepared.Count == 1 ? "game is" : "games are")} ready to launch.",
            _prepared.Count > 0, "Open game library", () => Navigate("library")),
        ("Connect your headset", OperatingSystem.IsWindows() ? HeadsetSummary() : "Start Meta Quest Link, SteamVR or Virtual Desktop on your Windows PC.",
            OperatingSystem.IsWindows() && (_headset ?? CheckHeadset()) is { AnyRunning: true, HeadsetMissing: false }, "Open Headset", () => Navigate("headset")),
        ("Add your YouTube stream key", _hasStreamKey ? "Stream key saved." : "Copy it from YouTube Studio and paste it in Broadcast.",
            _hasStreamKey, "Open Broadcast", () => { _broadcastTab = "Stream key"; Navigate("broadcast"); }),
        ("Launch and go live", _streaming ? "You're live. Viewers see the AI-directed camera." : "Launch your game, check the program preview here, then choose Go live.",
            _streaming, _prepared.Count > 0 ? "Launch" : "Open game library", () => { if (_prepared.Count > 0 && _gameSession is null) { _selectedPrepared ??= _prepared[0]; _ = LaunchGameAsync(); } else Navigate("library"); }),
    ];

    private Control? GettingStartedCard()
    {
        if (_preferences.HideGettingStarted) return null;
        if (!_startupLoaded)
        {
            var loading = Ui.Stack(6);
            loading.Children.Add(Ui.Subheading("Get started"));
            loading.Children.Add(Ui.Caption("Checking your setup…"));
            return Ui.Card(loading, solid: _preferences.ReduceTransparency);
        }
        var steps = GettingStartedSteps();
        var done = steps.Count(s => s.Done);
        if (done == steps.Length) return null;
        var card = Ui.Stack(12);
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        var title = Ui.Stack(3);
        title.Children.Add(Ui.Subheading("Get started"));
        title.Children.Add(Ui.Caption($"{done} of {steps.Length} done · from install to a live, AI-directed stream"));
        Ui.Place(head, title, 0);
        var hide = Ui.Button("Hide", () => _ = HideGettingStartedAsync());
        hide.VerticalAlignment = VerticalAlignment.Top;
        Ui.Place(head, hide, 1);
        card.Children.Add(head);
        card.Children.Add(new ProgressBar { Minimum = 0, Maximum = steps.Length, Value = done, Height = 6, MinHeight = 6 });
        var next = Array.FindIndex(steps, s => !s.Done);
        for (var i = 0; i < steps.Length; i++)
        {
            var (name, detail, isDone, action, run) = steps[i];
            card.Children.Add(Ui.Divider());
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("28,*,Auto"), ColumnSpacing = 10 };
            Ui.Place(row, new Border
            {
                Width = 24, Height = 24, CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Center,
                Background = isDone ? new SolidColorBrush(Color.Parse("#1F7A4D")) : Brushes.Transparent,
                BorderBrush = isDone ? Brushes.Transparent : i == next ? Ui.InkBrush : Ui.MutedBrush, BorderThickness = new Thickness(1.5),
                Child = new TextBlock { Text = isDone ? "✓" : (i + 1).ToString(), FontSize = 11, FontWeight = FontWeight.SemiBold,
                    Foreground = isDone ? Brushes.White : Ui.InkBrush, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            }, 0);
            var text = Ui.Stack(2);
            text.Children.Add(Ui.Text(name, 13, i == next, isDone ? Ui.MutedBrush : Ui.InkBrush));
            text.Children.Add(Ui.Caption(detail));
            Ui.Place(row, text, 1);
            if (!isDone && action.Length > 0)
            {
                var button = Ui.Button(action, run, primary: i == next);
                button.VerticalAlignment = VerticalAlignment.Center;
                Ui.Place(row, button, 2);
            }
            card.Children.Add(row);
        }
        return Ui.Card(card, solid: _preferences.ReduceTransparency);
    }

    private async Task HideGettingStartedAsync()
    {
        _preferences = _preferences with { HideGettingStarted = true };
        try { await SavePreferencesAsync(); }
        catch (Exception ex) { _serviceErrors["Settings"] = ex.Message; }
        RenderPage();
    }
}
