using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VRAIDetector.Core;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private Control BuildStudioReferencePage()
    {
        var page = Ui.Stack(52);
        var live = Ui.Button(_streaming ? "End stream" : "Go live", () => _ = ToggleStreamingAsync(), danger: true);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (_gameSession is not null)
        {
            if (_mediaStats?.PreviewReady != true || _telemetry is not { Connected: true })
                actions.Children.Add(Ui.Button("Retry connection", () => _ = RetryConnectionAsync()));
            actions.Children.Add(Ui.Button("Stop game", () => _ = StopGameAsync()));
        }
        actions.Children.Add(live);
        page.Children.Add(PageHeading("Create", "Studio",
            _selectedPrepared is null ? "Choose a game in the library to begin." : $"{_selectedPrepared.Title} · ready to launch", actions));
        if (GettingStartedCard() is { } gettingStarted) page.Children.Add(gettingStarted);

        var left = Ui.Stack(15);
        var previewHeader = Ui.Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        Ui.Place(previewHeader, Ui.Subheading("Program preview"), 0);
        _studioPhasePill = Ui.Pill(_streaming ? "● Live" : _mediaStats?.PreviewReady == true ? "Preview ready" : "Waiting for game", _streaming);
        Ui.Place(previewHeader, _studioPhasePill, 1);
        left.Children.Add(previewHeader);

        var preview = new Grid { Height = _compact ? 270 : 365, ClipToBounds = true,
            Background = new SolidColorBrush(Color.Parse("#B7DCE3")) };
        double previewWidth = 0;
        preview.SizeChanged += (_, _) =>
        {
            if (Math.Abs(preview.Bounds.Width - previewWidth) < 1) return;
            previewWidth = preview.Bounds.Width;
            preview.Height = Math.Clamp(previewWidth * 9 / 16, 250, 470);
        };
        var hasNative = _gameSession is not null && OperatingSystem.IsWindows() && !NativePreviewHost.Unavailable &&
            _mediaDiagnostics is { RuntimeAvailable: true, IsSupportedPlatform: true };
        preview.Children.Add(hasNative ? new NativePreviewHost(_services.Media) : LandscapeIllustration.Create());
        var badge = new Border { Background = new SolidColorBrush(Color.FromArgb(175, 22, 52, 64)),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 4),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(13), Child = Ui.Text(hasNative ? _mediaStats?.PreviewReady == true ? "LOCAL PREVIEW" : "WAITING FOR GAME FRAMES" :
                _gameSession is not null && NativePreviewHost.Unavailable ? "PREVIEW CAN'T BE SHOWN ON THIS PC · THE GAME IS STILL CAPTURED" : "NO GAME PREVIEW · ILLUSTRATION", 10, true, Brushes.White) };
        preview.Children.Add(badge);
        var format = new Border { Background = new SolidColorBrush(Color.FromArgb(175, 22, 52, 64)),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 4),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(13), Child = Ui.Text("720p · 30 target", 10, true, Brushes.White) };
        preview.Children.Add(format);
        var bottom = Ui.Stack(4);
        bottom.Children.Add(Ui.Text(_selectedPrepared?.Title ?? "No game selected", 17, true, Brushes.White));
        bottom.Children.Add(Ui.Text(OperatingSystem.IsWindows() ?
            _gameSession is null ? "Prepare a game in the library" : "Waiting for real game frames" :
            "Windows preview required · Open the library to prepare a game", 11, false, Brushes.White));
        var bottomBand = new Border { Child = bottom, Padding = new Thickness(16, 10),
            VerticalAlignment = VerticalAlignment.Bottom,
            Background = new SolidColorBrush(Color.FromArgb(180, 25, 47, 55)) };
        preview.Children.Add(bottomBand);
        left.Children.Add(new Border { Child = preview, CornerRadius = new CornerRadius(16), ClipToBounds = true });
        _liveMetrics = Ui.Caption(""); left.Children.Add(_liveMetrics);
        var shotHeading = Ui.Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        Ui.Place(shotHeading, Ui.Subheading("Camera angles"), 0);
        Ui.Place(shotHeading, Ui.Button("Manage ↗", () => _ = ShowCameraSheetAsync()), 1);
        shotHeading.Margin = new Thickness(0, 25, 0, 0);
        left.Children.Add(shotHeading);
        var shotGrid = Ui.Columns(Enumerable.Repeat(new GridLength(1, GridUnitType.Star), _compact ? 2 : 4).ToArray());
        shotGrid.ColumnSpacing = 8;
        if (_compact) { shotGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); shotGrid.RowDefinitions.Add(new RowDefinition(GridLength.Auto)); shotGrid.RowSpacing = 9; }
        _studioDirectorButtons.Clear();
        var names = new[] { "Wide", "Follow", "Orbit", "CloseUp" };
        for (var i = 0; i < names.Length; i++)
        {
            var name = names[i];
            var card = Ui.Stack(4);
            card.Children.Add(new Border { Child = LandscapeIllustration.Create(), Height = _compact ? 140 : 112,
                CornerRadius = new CornerRadius(7), ClipToBounds = true });
            card.Children.Add(Ui.Text(name, 11, true));
            var button = new Button { Content = card, Background = Ui.Surface,
                BorderBrush = _telemetry?.Shot == name ? Ui.InkBrush : new SolidColorBrush(Ui.Line),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(4),
                IsEnabled = !_busy };
            button.Click += (_, _) =>
            {
                if (_telemetry is not { Connected: true, Ready: true })
                    _ = ShowMessageAsync("Director unavailable", "Launch a supported game before choosing a camera angle.");
                else _ = SendDirectorAsync(new DirectorCommand(DirectorCommandKind.LockShot, name));
            };
            ToolTip.SetTip(button, $"Lock {name} camera");
            _studioDirectorButtons.Add(button);
            Ui.Place(shotGrid, button, _compact ? i % 2 : i, _compact ? i / 2 : 0);
        }
        shotGrid.Margin = new Thickness(0, 0, 0, 27);
        left.Children.Add(shotGrid);
        var stats = Ui.Columns(new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star));
        stats.ColumnSpacing = 12;
        Ui.Place(stats, Metric("Output", "720p / 30 fps target"), 0);
        Ui.Place(stats, Metric("Local delay", _telemetry?.LocalLatencyMs is { } latency && double.IsFinite(latency) ? $"{latency:0} ms" : "Unverified"), 1);
        Ui.Place(stats, Metric("Headset", HeadsetSummary()), 2);
        var statsCard = Ui.Card(stats, new Thickness(16), solid: _preferences.ReduceTransparency);
        left.Children.Add(statsCard);
        left.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(153, 224, 238, 246)),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(23), MinHeight = _compact ? 60 : 87,
            Child = Ui.Text("✧  Let the moment lead. The director selects a program angle after a verified game connects.", 12, false, Ui.InkBrush) });

        var right = Ui.Stack(13);
        right.Children.Add(StudioDirectorInspector());
        right.Children.Add(StudioDestinationInspector());
        right.Children.Add(StudioAudioInspector());
        var columns = Ui.Columns(new GridLength(1, GridUnitType.Star), _compact ? new GridLength(0) : new GridLength(.38, GridUnitType.Star));
        columns.ColumnSpacing = _compact ? 0 : 27;
        Ui.Place(columns, left, 0);
        if (!_compact) Ui.Place(columns, right, 1);
        page.Children.Add(columns);
        if (_compact) page.Children.Add(right);
        return page;
    }

    private static Control Metric(string label, string value)
    {
        var stack = Ui.Stack(5);
        stack.Children.Add(Ui.Caption(label));
        stack.Children.Add(Ui.Text(value, 13, true));
        return stack;
    }

    private Control StudioDirectorInspector()
    {
        var stack = Ui.Stack(20);
        var header = Ui.Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        Ui.Place(header, Ui.Subheading("AI director"), 0);
        Ui.Place(header, Ui.Icon("director", Ui.InkBrush, 17), 1);
        stack.Children.Add(header);
        _studioDirectorStatus = Ui.Caption(_telemetry is { Connected: true, Ready: true } ? "Connected and ready" : "Waiting for director");
        stack.Children.Add(_studioDirectorStatus);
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
        _studioAutoToggle = auto;
        var autoRow = Ui.Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        Ui.Place(autoRow, Ui.Text("Automatic direction", 12), 0);
        Ui.Place(autoRow, auto, 1);
        stack.Children.Add(autoRow);
        stack.Children.Add(Ui.Divider());
        var styles = new ComboBox { ItemsSource = new[] { "Balanced", "Action", "Calm" },
            SelectedItem = _telemetry?.Style is "Balanced" or "Action" or "Calm" ? _telemetry.Style : "Balanced",
            IsEnabled = !_busy, MinWidth = 125, Background = Ui.Surface,
            BorderBrush = new SolidColorBrush(Ui.Line), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(9, 6) };
        var revertingStyle = false;
        styles.SelectionChanged += (_, _) =>
        {
            if (revertingStyle || styles.SelectedItem is not string style) return;
            if (_telemetry is not { Connected: true, Ready: true })
            {
                revertingStyle = true;
                styles.SelectedItem = _telemetry?.Style is "Balanced" or "Action" or "Calm" ? _telemetry.Style : "Balanced";
                revertingStyle = false;
                _ = ShowMessageAsync("Director unavailable", "Launch a supported game before changing style.");
                return;
            }
            _ = SendDirectorAsync(new DirectorCommand(DirectorCommandKind.SetStyle, style));
        };
        var styleRow = Ui.Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        Ui.Place(styleRow, Ui.Text("Style", 12), 0); Ui.Place(styleRow, styles, 1);
        stack.Children.Add(styleRow);
        stack.Children.Add(Ui.Caption($"Current angle   {_telemetry?.Shot ?? "Unavailable"}"));
        stack.Children.Add(Ui.Caption("Subject visibility   Unverified"));
        stack.Children.Add(Ui.Divider());
        stack.Children.Add(Ui.Caption(_telemetry?.Warning ?? "The director connects after a supported game launches."));
        var card = Ui.Card(stack, solid: _preferences.ReduceTransparency);
        return card;
    }

    private Control StudioDestinationInspector()
    {
        var stack = Ui.Stack(20);
        stack.Children.Add(Ui.Subheading("Destination"));
        stack.Children.Add(Ui.Text("YouTube RTMPS", 13, true));
        stack.Children.Add(Ui.Caption(_hasStreamKey ? "Stream key saved locally" : "Paste a stream key in Broadcast"));
        stack.Children.Add(Ui.Divider());
        var button = Ui.Button("Broadcast settings", () => Navigate("broadcast"));
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        stack.Children.Add(button);
        var card = Ui.Card(stack, solid: _preferences.ReduceTransparency);
        return card;
    }

    private Control StudioAudioInspector()
    {
        var stack = Ui.Stack(20);
        stack.Children.Add(Ui.Subheading("Audio"));
        stack.Children.Add(AudioMini("Game", _mediaStats?.GameAudioLevel));
        stack.Children.Add(AudioMini("Microphone", _mediaStats?.MicrophoneLevel));
        var button = Ui.Button("Open mixer", () => Navigate("audio"));
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        stack.Children.Add(button);
        var card = Ui.Card(stack, solid: _preferences.ReduceTransparency);
        return card;
    }

    private static Control AudioMini(string label, float? level)
    {
        var stack = Ui.Stack(6);
        var row = Ui.Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        Ui.Place(row, Ui.Text(label, 11), 0);
        Ui.Place(row, Ui.Caption(UiReadiness.Measured(level)), 1);
        stack.Children.Add(row);
        stack.Children.Add(new ProgressBar { Minimum = 0, Maximum = 1,
            Value = level is { } v && float.IsFinite(v) ? Math.Clamp(v, 0, 1) : 0,
            Height = 5, IsEnabled = level is { } x && float.IsFinite(x) });
        return stack;
    }
}
