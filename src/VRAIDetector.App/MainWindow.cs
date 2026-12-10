using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using System.Diagnostics;
using VRAIDetector.Core;

namespace VRAIDetector.App;

public sealed partial class MainWindow : Window
{
    private readonly AppServices _services;
    private readonly Border _sidebar = new();
    private readonly Grid _topbar = new();
    private readonly ContentControl _content = new();
    /// <summary>Which page the content area shows, so re-drawing the same page keeps its scroll position.</summary>
    private string? _renderedPage;
    /// <summary>False until settings, prepared games and the stream key have loaded: the Get started checklist
    /// would otherwise show a fresh install's state for a moment.</summary>
    private bool _startupLoaded;
    private StackPanel? _pageRoot;
    private readonly TextBlock _status = Ui.Caption("Starting services…");
    private readonly Dictionary<string, string> _serviceErrors = [];
    private AppPreferences _preferences = new();
    private CatalogSnapshot? _catalog;
    private IReadOnlyList<PreparedGame> _prepared = [];
    private IReadOnlyList<SessionRecord> _sessions = [];
    private IReadOnlyList<CaptureTarget> _targets = [];
    private IReadOnlyList<AudioDevice> _devices = [];
    private GameManifest? _selectedGame;
    private PreparedGame? _selectedPrepared;
    private GameSession? _gameSession;
    private SessionRecord? _sessionRecord;
    private CreatorSession? _creator;
    private DirectorTelemetry? _telemetry;
    private MediaStatistics? _mediaStats;
    private MediaDiagnostics? _mediaDiagnostics;
    private bool _audioProcessingApplied;
    private CancellationTokenSource? _work;
    private TaskCompletionSource? _workCompletion;
    private string _page = "studio";
    private string _phase = "Idle";
    private string? _lastError;
    private string? _recordingPath;
    private bool _busy;
    private bool _compact;
    private bool _narrow;
    private bool _shutdownStarted;
    private bool _allowClose;
    private string _librarySearch = "";
    private string _libraryTab = "All games";
    private string _directorTab = "Overview";
    private string _audioTab = "Mixer";
    private string _broadcastTab = "Stream key";
    private string _settingsTab = "General";
    private string _sessionsTab = "All sessions";
    private readonly List<(DateTimeOffset At, string Scene, string Shot)> _directorHistory = [];
    private bool _autoDirector = true;
    private string _requestedStyle = "Balanced";
    private float _gameVolume = 1, _micVolume = 1;
    private bool _gameMuted, _micMuted;
    private bool _streaming, _recording;
    private bool _hasStreamKey;
    private AppUpdateInfo? _updateInfo;
    private string? _updateCheckError;
    private bool _checkingUpdates;
    private CancellationTokenSource? _updateCheckCancellation;
    private Task<AppUpdateInfo>? _updateCheckTask;
    private double _smoothingSeconds = 0.6, _minimumShotSeconds = 2.5;
    private TextBlock? _liveMetrics;
    private TextBlock? _directorMetrics;
    private TextBlock? _studioDirectorStatus;
    private Border? _studioPhasePill;
    private Border? _studioOnAirPill;
    private TextBlock? _directorPageTelemetry;
    private TextBlock? _healthProgramMetrics;
    private TextBlock? _healthCpuMetrics;
    private TextBlock? _healthAudioMetrics;
    private TextBlock? _healthFpsValue;
    private TextBlock? _healthLatencyValue;
    private ContentControl? _directorPreflightRow;
    private ContentControl? _previewPreflightRow;
    private ContentControl? _encoderPreflightRow;
    private ContentControl? _latencyPreflightRow;
    private Button? _preflightGoLiveButton;
    private readonly List<Button> _studioDirectorButtons = [];
    private PillSwitch? _studioAutoToggle;

    private static readonly (string Id, string Label)[] Pages =
    [
        ("studio", "Studio"), ("library", "Game library"), ("headset", "Headset"), ("director", "AI director"),
        ("audio", "Audio mixer"), ("broadcast", "Broadcast"), ("sessions", "Sessions"),
        ("health", "System health"), ("settings", "Settings")
    ];

    public MainWindow(AppServices services)
    {
        _services = services;
        Title = "VR AI Director";
        Icon = AppIcon();
        Width = 1200;
        Height = 900;
        MinWidth = 560;
        MinHeight = 560;
        Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops =
            [
                new GradientStop(Color.Parse("#DDEBF5"), 0),
                new GradientStop(Color.Parse("#EDEAF6"), 0.52),
                new GradientStop(Color.Parse("#E1F1F3"), 1)
            ]
        };
        BuildShell();
        RenderNavigation();
        RenderPage();
        // Shown only once its first frame is drawn: before that, Windows showed an empty or see-through window
        // (whatever was behind it) for a second or two. The timer makes sure it can never stay hidden.
        Opacity = 0;
        Opened += (_, _) =>
        {
            RequestAnimationFrame(_ => RequestAnimationFrame(_ => Opacity = 1));
            DispatcherTimer.RunOnce(() => Opacity = 1, TimeSpan.FromSeconds(1.5));
            _ = InitializeAsync();
        };
        Closing += OnClosing;
        SizeChanged += (_, _) => UpdateCompactMode();
        KeyDown += OnKeyDown;
        _services.Director.TelemetryChanged += DirectorOnTelemetryChanged;
        _services.Log.Added += LogOnAdded;
        NativePreviewHost.PreviewFailed += OnPreviewFailed;
        _services.Media.StatisticsChanged += MediaOnStatisticsChanged;
    }

    private void BuildShell()
    {
        var root = new Grid { RowDefinitions = new RowDefinitions("66,*") };
        var topbar = _topbar;
        topbar.Height = 66; topbar.ColumnDefinitions = new ColumnDefinitions("*,Auto");
        topbar.Background = new SolidColorBrush(Color.FromArgb(153, 255, 255, 255));
        var brand = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(35, 0), VerticalAlignment = VerticalAlignment.Center };
        brand.Children.Add(new Border
        {
            Width = 31, Height = 31, CornerRadius = new CornerRadius(9),
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = [new GradientStop(Color.Parse("#89C5FF"), 0), new GradientStop(Color.Parse("#426CE9"), 0.62), new GradientStop(Color.Parse("#896BE8"), 1)]
            },
            Child = Ui.Icon("director", Brushes.White, 23)
        });
        brand.Children.Add(Ui.Text("VR AI", 15, true));
        brand.Children.Add(Ui.Text("Director", 15, false, Ui.MutedBrush));
        Ui.Place(topbar, brand, 0);
        var topRight = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 11, Margin = new Thickness(0, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center };
        _status.MaxWidth = 245; _status.TextTrimming = TextTrimming.CharacterEllipsis;
        topRight.Children.Add(_status);
        topRight.Children.Add(TopIconButton("search", "Search pages and games", () => _ = ShowSearchAsync()));
        _bell = TopIconButton("bell", "Notifications", () => _ = ShowNotificationsAsync());
        topRight.Children.Add(_bell);
        // Fixed square, zero padding and centred content keep the glyph on the circle's centre.
        var avatar = new Button
        {
            Content = Ui.Icon("profile", Ui.InkBrush, 17), Width = 32, Height = 32, Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.Parse("#D7E3F2")), BorderBrush = Brushes.Transparent,
            CornerRadius = new CornerRadius(16), VerticalAlignment = VerticalAlignment.Center
        };
        avatar.Click += (_, _) => _ = ShowProfileAsync();
        _avatar = avatar;
        UpdateAvatar();
        topRight.Children.Add(avatar);
        Ui.Place(topbar, topRight, 1);
        Ui.Place(root, topbar, 0, 0);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("188,*") };
        _sidebar.Background = new SolidColorBrush(Color.FromArgb(153, 234, 241, 248));
        _sidebar.BorderBrush = new SolidColorBrush(Ui.Line);
        _sidebar.BorderThickness = new Thickness(0, 0, 1, 0);
        Ui.Place(body, _sidebar, 0);
        Ui.Place(body, _content, 1);
        Ui.Place(root, body, 0, 1);
        Content = new Border
        {
            Child = root, Margin = new Thickness(17), ClipToBounds = true,
            CornerRadius = new CornerRadius(27), Background = new SolidColorBrush(Color.FromArgb(153, 248, 250, 254)),
            BorderBrush = Brushes.White, BorderThickness = new Thickness(1),
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 50, OffsetY = 17, Color = Color.FromArgb(30, 38, 63, 99) })
        };
    }

    private Button TopIconButton(string icon, string label, Action action)
    {
        var button = new Button { Content = Ui.Icon(icon, Ui.MutedBrush, 17), Width = 32, Height = 32,
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Padding = new Thickness(0), CornerRadius = new CornerRadius(16) };
        button.Click += (_, _) => action();
        ToolTip.SetTip(button, label);
        AutomationProperties.SetName(button, label);
        return button;
    }

    private void UpdateCompactMode()
    {
        var compact = Bounds.Width < 880;
        var narrow = Bounds.Width < 650;
        var width = Math.Max(Bounds.Width, Width);
        if (Content is Border frame) frame.Margin = new Thickness(Math.Clamp((width - 1200) / 34 + 17, 10, 27));
        if (_pageRoot is not null) _pageRoot.Margin = PageMargin(width, compact);
        if (_sidebar.Parent is Grid body)
            body.ColumnDefinitions[0].Width = new GridLength(narrow ? 0 : compact ? 62 : Math.Clamp(Bounds.Width * .151, 188, 232));
        _sidebar.IsVisible = !narrow;
        if (_topbar.Parent is Grid shell)
        {
            var topHeight = Math.Clamp(Bounds.Width * .055, 66, 85);
            shell.RowDefinitions[0].Height = new GridLength(topHeight);
            _topbar.Height = topHeight;
        }
        if (_topbar.Children.FirstOrDefault() is StackPanel brand)
            brand.Margin = new Thickness(narrow ? 12 : 35, 0);
        if (_topbar.Children.LastOrDefault() is StackPanel topActions)
        {
            topActions.Margin = new Thickness(0, 0, narrow ? 10 : 24, 0);
            _status.IsVisible = !narrow;
            if (topActions.Children.Count > 1) topActions.Children[1].IsVisible = !narrow;
        }
        if (_compact == compact && _narrow == narrow) return;
        _compact = compact;
        _narrow = narrow;
        RenderNavigation();
        RenderPage();
    }

    private void RenderNavigation()
    {
        var panel = Ui.Stack(3);
        panel.Margin = new Thickness(_compact ? 6 : 12, _compact ? 25 : 41, _compact ? 6 : 12, 12);
        AddNavigationGroup(panel, "CREATE", Pages.Take(6));
        panel.Children.Add(new Border { Height = _compact ? 12 : 38 });
        AddNavigationGroup(panel, "WORKSPACE", Pages.Skip(6));
        var footer = Ui.Stack(5);
        footer.Margin = new Thickness(_compact ? 6 : 12, 8, _compact ? 6 : 12, 19);
        if (!_compact)
        {
            var headsetStatus = new Button
            {
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Ui.Icon("headset", Ui.MutedBrush, 17), Ui.Caption(HeadsetSummary()) } },
                HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                Background = Ui.Surface, BorderBrush = Brushes.White, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(10)
            };
            headsetStatus.Click += (_, _) => Navigate("headset");
            ToolTip.SetTip(headsetStatus, "Open Headset");
            AutomationProperties.SetName(headsetStatus, "Headset status: " + HeadsetSummary());
            footer.Children.Add(headsetStatus);
            footer.Children.Add(Ui.Caption(_gameSession is null ? "No game connected" : $"{_gameSession.Game.Title} · {PhaseLabel(_phase)}"));
        }
        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = panel,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        _sidebar.Child = root;
    }

    private void AddNavigationGroup(StackPanel panel, string group, IEnumerable<(string Id, string Label)> pages)
    {
        if (!_compact) panel.Children.Add(new TextBlock
        {
            Text = group, FontSize = 10, FontWeight = FontWeight.SemiBold, LetterSpacing = 1.5,
            Foreground = Ui.MutedBrush, Margin = new Thickness(10, 0, 0, 17)
        });
        foreach (var (id, label) in pages)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 11, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(Ui.Icon(id, _page == id ? Ui.InkBrush : Ui.MutedBrush, 19));
            if (!_compact) row.Children.Add(Ui.Text(label, 13, _page == id, _page == id ? Ui.InkBrush : Ui.MutedBrush));
            var button = new Button
            {
                Content = row, HorizontalContentAlignment = _compact ? HorizontalAlignment.Center : HorizontalAlignment.Left,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = _page == id ? Ui.Surface : Brushes.Transparent,
                BorderBrush = _page == id ? Brushes.White : Brushes.Transparent,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                Padding = new Thickness(_compact ? 12 : 11, _compact ? 10 : 14), MinHeight = _compact ? 40 : 54
            };
            ToolTip.SetTip(button, label);
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) => Navigate(id);
            panel.Children.Add(button);
        }
    }

    private void Navigate(string page)
    {
        _page = page;
        RenderNavigation();
        RenderPage();
        if (page == "library") _ = RefreshCatalogIfStaleAsync();
    }

    private bool _catalogRefreshing;

    /// <summary>The library is loaded when the app starts. Opening the Game library again reloads it when that copy is
    /// over a minute old, so games added since then appear without restarting. The current list stays on screen
    /// meanwhile, and a failed reload leaves it as it was.</summary>
    private async Task RefreshCatalogIfStaleAsync()
    {
        if (_catalogRefreshing || _busy || (_catalog is not null && !_catalog.IsCached && DateTimeOffset.UtcNow - _catalog.FetchedAt < TimeSpan.FromMinutes(1))) return;
        _catalogRefreshing = true;
        try
        {
            var fresh = await _services.Catalog.GetCatalogAsync();
            if (_shutdownStarted) return;
            var selectedId = _selectedGame?.Id;
            _catalog = fresh;
            _selectedGame = fresh.Games.FirstOrDefault(g => g.Id == selectedId) ?? fresh.Games.FirstOrDefault();
            _serviceErrors.Remove("Catalog");
            if (_page == "library") RenderPage();
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or System.Text.Json.JsonException or TaskCanceledException or IOException) { }
        finally { _catalogRefreshing = false; }
    }

    private void RenderPage()
    {
        _liveMetrics = null; _directorMetrics = null; _studioDirectorStatus = null;
        _studioPhasePill = null; _studioOnAirPill = null; _studioDirectorButtons.Clear(); _studioAutoToggle = null;
        _directorPageTelemetry = null; _directorDecisionList = null; _healthProgramMetrics = null; _healthCpuMetrics = null; _healthAudioMetrics = null;
        _healthFpsValue = null; _healthLatencyValue = null;
        var stack = Ui.Stack(19);
        stack.Margin = PageMargin(Math.Max(Bounds.Width, Width), _compact);
        _pageRoot = stack;
        stack.Children.Add(_page switch
        {
            "studio" => BuildStudioReferencePage(), "library" => BuildLibraryReferencePage(), "director" => BuildDirectorReferencePage(),
            "headset" => BuildHeadsetPage(),
            "audio" => BuildAudioReferencePage(), "broadcast" => BuildBroadcastReferencePage(), "sessions" => BuildSessionsReferencePage(),
            "health" => BuildHealthReferencePage(), _ => BuildSettingsReferencePage()
        });
        // Re-drawing the page the player is on (progress, a button that started work) keeps where they had scrolled;
        // it used to jump back to the top. A different page starts at the top.
        var keepOffset = _renderedPage == _page && _content.Content is ScrollViewer previous ? previous.Offset : (Vector?)null;
        var viewer = new ScrollViewer
        {
            Content = stack,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };
        try { _content.Content = viewer; }
        catch (Exception ex) when (NativePreviewHost.IsHostFailure(ex) && !NativePreviewHost.Unavailable)
        {
            // Draw the page again without the preview instead of letting the error close the app.
            DisableNativePreview(ex);
            RenderPage();
            return;
        }
        _renderedPage = _page;
        if (keepOffset is { } offset && offset != default)
            Dispatcher.UIThread.Post(() => { if (ReferenceEquals(_content.Content, viewer)) viewer.Offset = offset; }, DispatcherPriority.Loaded);
        UpdateLiveText();
    }

    private Control PageHeading(string eyebrow, string title, string description, Control? action = null)
    {
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 16 };
        var text = Ui.Stack(8);
        text.Children.Add(new TextBlock { Text = eyebrow.ToUpperInvariant(), FontSize = 10, FontWeight = FontWeight.SemiBold, LetterSpacing = 1.5, Foreground = Ui.MutedBrush });
        var heading = Ui.Title(title); heading.Margin = new Thickness(0, 4, 0, 0);
        var subtitle = Ui.Text(description, 14, false, Ui.MutedBrush); subtitle.Margin = new Thickness(0, 2, 0, 0);
        text.Children.Add(heading);
        text.Children.Add(subtitle);
        Ui.Place(header, text, 0);
        if (action is not null) { action.VerticalAlignment = VerticalAlignment.Center; Ui.Place(header, action, 1); }
        return header;
    }

    private static Thickness PageMargin(double width, bool compact)
    {
        if (compact) return new Thickness(17, 25, 17, 30);
        var t = Math.Clamp((width - 1200) / 336, 0, 1);
        return new Thickness(28 + 10 * t, 25 + 17 * t, 28 + 10 * t, 30);
    }

    private static Control Labeled(string label, Control control, string? help = null)
    {
        AutomationProperties.SetName(control, label);
        var stack = Ui.Stack(5);
        stack.Children.Add(Ui.Text(label, 12, true));
        stack.Children.Add(control);
        if (help is not null) stack.Children.Add(Ui.Caption(help));
        return stack;
    }

    private AppLog Log => _services.Log;

    private async Task InitializeAsync()
    {
        _status.Text = "Loading settings…";
        BeginRunRecord();
        Log.Info("App", $"VR AI Director {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)} started on {System.Runtime.InteropServices.RuntimeInformation.OSDescription} ({System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}).");
        try { _preferences = await _services.Settings.LoadAsync(); }
        catch (Exception ex) { _serviceErrors["Settings"] = ex.Message; }
        ApplyAppearance();
        try
        {
            _catalog = await _services.Catalog.GetCatalogAsync();
            _selectedGame = _catalog.Games.FirstOrDefault();
        }
        catch (Exception ex) { _serviceErrors["Catalog"] = ex.Message; }
        try { _prepared = await _services.Preparation.GetPreparedGamesAsync(_preferences.ExportDirectory); _selectedPrepared = _prepared.FirstOrDefault(); }
        catch (Exception ex) { _serviceErrors["Preparation"] = ex.Message; }
        try { _sessions = await _services.Settings.GetSessionsAsync(); }
        catch (Exception ex) { _serviceErrors["Sessions"] = ex.Message; }
        try
        {
            var savedKey = await _services.Settings.GetStreamKeyAsync();
            Log.AddSecret(savedKey);
            _hasStreamKey = !string.IsNullOrWhiteSpace(savedKey);
        }
        catch (PlatformNotSupportedException) { _hasStreamKey = false; }
        catch (Exception ex) { _serviceErrors["Stream key"] = ex.Message; }
        if (_shutdownStarted) return;
        _startupLoaded = true;
        if (_page == "studio") RenderPage();
        try
        {
            var configuration = MediaConfig();
            var diagnostics = await Task.Run(() => _services.Media.InitializeAsync(configuration));
            if (_shutdownStarted) return;
            _mediaDiagnostics = diagnostics;
            if (_mediaDiagnostics.IsSupportedPlatform && _mediaDiagnostics.RuntimeAvailable)
            {
                try
                {
                    var processing = _preferences.AudioProcessing ?? new AudioProcessingPreferences();
                    await Task.Run(() => _services.Media.SetAudioProcessingAsync(processing));
                    if (_shutdownStarted) return;
                    _audioProcessingApplied = true;
                }
                catch (Exception ex) { _serviceErrors["Audio processing"] = ex.Message; }
                if (_shutdownStarted) return;
                var discovered = await Task.Run(async () =>
                {
                    var targets = await _services.Media.GetCaptureTargetsAsync();
                    var devices = await _services.Media.GetAudioDevicesAsync();
                    return (targets, devices);
                });
                if (_shutdownStarted) return;
                _targets = discovered.targets;
                _devices = discovered.devices;
            }
        }
        catch (Exception ex) { _serviceErrors["Media"] = ex.Message; }
        if (_shutdownStarted) return;
        LogStartup();
        _status.Text = _serviceErrors.Count > 0 ? $"{_serviceErrors.Count} service issue(s)" : "Ready to prepare a game";
        RenderNavigation();
        RenderPage();
        _ = InitializeAccountAsync();
        StartHeadsetWatch();
        StartKeepAwake();
        RenderNavigation();
        await ShowUncleanExitReportAsync();
    }

    private MediaConfiguration MediaConfig() => new()
    {
        RecordingDirectory = _preferences.RecordingDirectory,
        RuntimeDirectory = _preferences.MediaRuntimeDirectory,
        MicrophoneDeviceId = _preferences.MicrophoneDeviceId,
        BitrateKbps = _preferences.BitrateKbps
    };

    private void ApplyAppearance()
    {
        Ui.Scale = (_preferences.LargeText ? 1.17 : 1) * Math.Clamp(Math.Max(Bounds.Width, Width) / 1138, 1, 1.35);
        Ui.ReduceTransparency = _preferences.ReduceTransparency;
        _topbar.Background = new SolidColorBrush(Color.FromArgb(_preferences.ReduceTransparency ? (byte)255 : (byte)153, 255, 255, 255));
        _sidebar.Background = new SolidColorBrush(Color.FromArgb(_preferences.ReduceTransparency ? (byte)255 : (byte)153, 234, 241, 248));
    }

    private string? _busyLabel;

    /// <summary>Actions that belong to the running game session: only these mark the session record as failed.</summary>
    private static readonly HashSet<string> SessionActions = ["Launch game", "Retry connection", "Stop game", "Go live", "End stream", "Start recording", "Stop recording"];

    /// <summary>Output controls that must work while a long task (preparing a game can take an hour) is running:
    /// ending a live stream or stopping the game can't wait behind a download.</summary>
    private static readonly HashSet<string> UrgentActions = ["End stream", "Stop game", "Stop recording", "Set audio levels", "Set microphone", "Director command"];

    /// <summary>Runs one action at a time. Returns true only when the action ran and finished without an error, so
    /// callers never report success for an action that was skipped or failed.</summary>
    private async Task<bool> RunAsync(string label, Func<CancellationToken, Task> action, bool refreshPage = true)
    {
        if (_busy)
        {
            if (_busyLabel == "Prepare game" && UrgentActions.Contains(label)) return await RunAlongsideAsync(label, action, refreshPage);
            Log.Warning(label, $"Not started: {_busyLabel} is still running.");
            _status.Text = $"{label} has to wait";
            await ShowMessageAsync($"{label} has to wait", $"{_busyLabel} is still running. Wait for it to finish, or cancel it, then try again.");
            return false;
        }
        _busy = true;
        _busyLabel = label;
        _lastError = null;
        _work = new CancellationTokenSource();
        _workCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _status.Text = label + "…";
        Log.Info(label, "Started.");
        if (refreshPage) RenderPage(); else UpdateLiveText();
        var succeeded = false;
        try
        {
            await action(_work.Token);
            succeeded = true;
            _status.Text = label + " complete";
            Log.Info(label, "Finished.");
        }
        catch (OperationCanceledException)
        {
            _status.Text = label + " canceled";
            Log.Warning(label, "Canceled.");
            if (_phase == "Preparing") _phase = _selectedPrepared is null ? "Idle" : "Exported";
        }
        catch (Exception ex)
        {
            await ReportFailureAsync(label, ex);
        }
        finally
        {
            _busy = false;
            _busyLabel = null;
            _work.Dispose();
            _work = null;
            _workCompletion?.TrySetResult();
            _workCompletion = null;
            RenderNavigation();
            if (refreshPage) RenderPage(); else UpdateLiveText();
        }
        return succeeded;
    }

    /// <summary>An urgent output control while a game is being prepared: it runs right away, beside the preparation,
    /// with its own cancellation, and leaves the preparation's state alone.</summary>
    private async Task<bool> RunAlongsideAsync(string label, Func<CancellationToken, Task> action, bool refreshPage)
    {
        using var work = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        Log.Info(label, $"Started while {_busyLabel} runs.");
        try
        {
            await action(work.Token);
            Log.Info(label, "Finished.");
            return true;
        }
        catch (OperationCanceledException) { Log.Warning(label, "Canceled."); return false; }
        catch (Exception ex) { await ReportFailureAsync(label, ex); return false; }
        finally
        {
            RenderNavigation();
            if (refreshPage) RenderPage(); else UpdateLiveText();
        }
    }

    private async Task ReportFailureAsync(string label, Exception ex)
    {
        _lastError = ex.Message;
        Log.Error(label, $"Failed: {ex.Message} ({ex.GetType().Name})");
        if (label is "Launch game" or "Retry connection" or "Stop game" || label == "Prepare game" && _gameSession is null) _phase = "Failed";
        _status.Text = label + " failed";
        if (_sessionRecord is not null && SessionActions.Contains(label))
        {
            _sessionRecord = _sessionRecord with { Error = ex.Message, Status = "Failed" };
            try { await _services.Settings.SaveSessionAsync(_sessionRecord); } catch (Exception saveError) { Log.Warning("Sessions", "Couldn't save the session record: " + saveError.Message); }
        }
        await ShowMessageAsync(label + " failed", ex.Message);
    }

    private void CancelWork() => _work?.Cancel();

    private async Task SaveSessionQuietlyAsync(SessionRecord record)
    {
        _sessionRecord = record;
        try { await _services.Settings.SaveSessionAsync(record); QueueHistorySync(); }
        catch (Exception ex) { Log.Warning("Sessions", "Couldn't save the session record: " + ex.Message); }
    }

    /// <summary>The launch stage in the player's words (the sidebar used to show internal names such as "PreviewReady").</summary>
    private static string PhaseLabel(string phase) => phase switch
    {
        "Launching" => "Starting",
        "ConnectingDirector" => "Connecting the AI director",
        "DirectorUnavailable" => "AI director not connected",
        "WaitingForCapture" => "Looking for the game window",
        "DirectorReady" => "AI director ready",
        "PreviewReady" => "Preview ready",
        "Recovering" => "Reconnecting",
        "Live" => "Live",
        "Recording" => "Recording",
        "Stopping" => "Stopping",
        "Failed" => "Problem: see Settings → Log history",
        _ => "Running",
    };

    /// <summary>Windows refused the preview's child window: log it once, and stop placing the preview.</summary>
    internal void DisableNativePreview(Exception ex)
    {
        NativePreviewHost.Unavailable = true;
        Log.Error("Preview", "Windows couldn't create the preview window, so Studio shows a message instead (the game is still captured): " + ex.Message);
    }

    /// <summary>An error escaped to the UI dispatcher. The app logs it and keeps running instead of closing; when the
    /// preview's window was the cause, the page is drawn again without it. Returns false when errors repeat so fast that
    /// carrying on would loop.</summary>
    internal bool RecoverFromUiError(Exception ex)
    {
        var now = DateTimeOffset.UtcNow;
        _uiErrors.Enqueue(now);
        while (_uiErrors.Count > 0 && now - _uiErrors.Peek() > TimeSpan.FromSeconds(10)) _uiErrors.Dequeue();
        if (_uiErrors.Count > 20) return false;
        if (NativePreviewHost.IsHostFailure(ex))
        {
            if (!NativePreviewHost.Unavailable) DisableNativePreview(ex);
        }
        else Log.Error("App", "Recovered from an error: " + ex);
        _status.Text = "Something went wrong · details in Settings → Log history";
        Dispatcher.UIThread.Post(() => { try { RenderPage(); } catch (Exception again) { Log.Error("App", "Couldn't redraw the page: " + again.Message); } });
        return true;
    }

    private readonly Queue<DateTimeOffset> _uiErrors = new();

    private void OnPreviewFailed(string message) => Log.Error("Preview", "libobs couldn't draw the preview: " + message);

    /// <summary>What start-up found, for the log history: problems with each service, and the video engine's report.</summary>
    private void LogStartup()
    {
        foreach (var (service, message) in _serviceErrors) Log.Error(service, message);
        Log.Info("Catalog", _catalog is null ? "No game library loaded." : $"{_catalog.Games.Length} games in the library{(_catalog.IsCached ? " (offline copy)" : "")}.");
        if (_mediaDiagnostics is { } media)
        {
            var ready = media.IsSupportedPlatform && media.RuntimeAvailable;
            Log.Write(ready && media.HardwareEncoderAvailable ? LogLevel.Info : LogLevel.Error, "Video engine",
                !media.IsSupportedPlatform ? "Not available on this platform." : !media.RuntimeAvailable ? "Didn't start." :
                media.HardwareEncoderAvailable ? $"Ready, encoder {media.EncoderName}." : "Started, but no hardware encoder is ready.");
            foreach (var message in media.Messages) Log.Write(ready ? LogLevel.Info : LogLevel.Error, "Video engine", message);
            Log.Info("Video engine", $"{_targets.Count} windows and {_devices.Count} audio devices found.");
        }
    }

    private void DirectorOnTelemetryChanged(object? sender, DirectorTelemetry telemetry)
        => Dispatcher.UIThread.Post(() =>
        {
            if (_shutdownStarted || _allowClose) return;
            var changed = _telemetry?.Connected != telemetry.Connected || _telemetry?.Ready != telemetry.Ready;
            if (changed)
                Log.Write(telemetry.Connected ? LogLevel.Info : LogLevel.Warning, "AI director",
                    !telemetry.Connected ? $"Not connected{(string.IsNullOrWhiteSpace(telemetry.Warning) ? "" : ": " + telemetry.Warning)}." :
                    telemetry.Ready ? $"Connected and ready · scene {telemetry.Scene} · shot {telemetry.Shot} · {telemetry.Width}×{telemetry.Height}." :
                    $"Connected, not ready yet{(string.IsNullOrWhiteSpace(telemetry.Warning) ? "" : ": " + telemetry.Warning)}.");
            var newShot = telemetry.Ready && telemetry.Connected && !string.IsNullOrWhiteSpace(telemetry.Shot) && _telemetry?.Shot != telemetry.Shot;
            var phaseBefore = _phase;
            var latencyChanged = _latencyPreflightRow is not null &&
                LocalDelayText(_telemetry?.LocalLatencyMs) != LocalDelayText(telemetry.LocalLatencyMs);
            _telemetry = telemetry;
            if (telemetry.Style is "Balanced" or "Action" or "Calm") _requestedStyle = telemetry.Style;
            if (newShot)
            {
                _directorHistory.Insert(0, (DateTimeOffset.Now, telemetry.Scene, telemetry.Shot));
                if (_directorHistory.Count > 10) _directorHistory.RemoveAt(10);
            }
            if (_gameSession is not null && !_streaming && !_recording)
                _phase = telemetry is { Connected: true, Ready: true }
                    ? _mediaStats?.PreviewReady == true ? "PreviewReady" : "DirectorReady"
                    : telemetry.Connected ? "ConnectingDirector" : "Recovering";
            UpdateLiveText();
            if (changed && _directorPreflightRow is not null) _directorPreflightRow.Content = DirectorPreflightRow();
            if (latencyChanged && _latencyPreflightRow is not null) _latencyPreflightRow.Content = LocalDelayPreflightRow();
            if (phaseBefore != _phase) RenderNavigation();
            if (changed && (_page is "director" or "health")) RenderPage();
            else if (newShot && _page == "director" && _directorDecisionList is not null) FillDirectorDecisions(_directorDecisionList);
        });

    private void MediaOnStatisticsChanged(object? sender, MediaStatistics stats)
        => Dispatcher.UIThread.Post(() =>
        {
            if (_shutdownStarted || _allowClose) return;
            var diagnosticsChanged = stats.Diagnostics is { } diagnostics &&
                !UiReadiness.SameDiagnostics(_mediaDiagnostics, diagnostics);
            if (diagnosticsChanged) _mediaDiagnostics = stats.Diagnostics;
            var stateChanged = _streaming != stats.IsStreaming || _recording != stats.IsRecording || _mediaStats?.PreviewReady != stats.PreviewReady;
            if (_mediaStats?.PreviewReady != stats.PreviewReady)
                Log.Write(stats.PreviewReady ? LogLevel.Info : LogLevel.Warning, "Video engine", stats.PreviewReady ? $"Game picture captured ({stats.FramesPerSecond:0} fps)." : "No picture from the game.");
            if (_streaming != stats.IsStreaming)
            {
                Log.Write(stats.IsStreaming ? LogLevel.Info : LogLevel.Warning, "Stream", stats.IsStreaming ? "Live on YouTube." : "Stream stopped.");
                // A stream that stops on its own (network drop, YouTube ended it) is recorded and announced, not just shown.
                if (!stats.IsStreaming && _busyLabel != "End stream" && _busyLabel != "Stop game")
                {
                    Notify("The stream stopped", stats.LastError ?? "The connection to YouTube ended. Check Settings → Log history.", error: true);
                    if (_sessionRecord is not null) _ = SaveSessionQuietlyAsync(_sessionRecord with { Status = _recording ? "Recording" : "Launched", Error = stats.LastError });
                }
            }
            if (_recording != stats.IsRecording) Log.Info("Recording", stats.IsRecording ? "Recording started." : "Recording stopped.");
            if (!string.IsNullOrWhiteSpace(stats.LastError) && stats.LastError != _mediaStats?.LastError) Log.Error("Video engine", stats.LastError);
            if (diagnosticsChanged && stats.Diagnostics is { } changedDiagnostics)
                foreach (var message in changedDiagnostics.Messages) Log.Info("Video engine", message);
            var phaseBefore = _phase;
            _mediaStats = stats;
            _streaming = stats.IsStreaming;
            _recording = stats.IsRecording;
            if (_gameSession is not null && !_streaming && !_recording && _telemetry is { Connected: true, Ready: true })
                _phase = stats.PreviewReady ? "PreviewReady" : "DirectorReady";
            UpdateLiveText();
            if (stateChanged && _previewPreflightRow is not null)
                _previewPreflightRow.Content = PreviewPreflightRow();
            if ((diagnosticsChanged || stateChanged) && _encoderPreflightRow is not null)
                _encoderPreflightRow.Content = EncoderPreflightRow();
            if (_preflightGoLiveButton is not null) _preflightGoLiveButton.IsEnabled = CanStartOutput() && !_streaming;
            if (phaseBefore != _phase) RenderNavigation();
            if ((stateChanged || diagnosticsChanged) && (_page is "broadcast" or "health")) RenderPage();
        });

    private void UpdateLiveText()
    {
        if (_liveMetrics is not null)
            _liveMetrics.Text = _mediaStats is null ? "Preview not measured" :
                $"{FormatDouble(_mediaStats.FramesPerSecond, " fps")} · {(_mediaStats.PreviewReady ? _mediaStats.DroppedFrames.ToString() : "Unavailable")} dropped · {(_mediaStats.PreviewReady ? "Preview ready" : "Preview unavailable")}";
        if (_directorMetrics is not null)
            _directorMetrics.Text = _telemetry is null ? "Director has not reported telemetry" :
                $"{_telemetry.Scene} · {_telemetry.Shot} · {FormatDouble(_telemetry.ProgramFps, " fps")} · {(_telemetry.LocalLatencyMs is { } latency && double.IsFinite(latency) ? $"{latency:0} ms local latency" : "Local latency unverified")}";
        if (_studioPhasePill is not null) Ui.SetPill(_studioPhasePill,
            _streaming ? "● Live" : _mediaStats?.PreviewReady == true ? "Preview ready" :
                _gameSession is null ? "Waiting for game" : _phase switch
                {
                    "ConnectingDirector" => "Connecting director",
                    "DirectorReady" => "Director ready",
                    "WaitingForCapture" => "Finding game window",
                    "DirectorUnavailable" => "Director not connected",
                    "Recovering" => "Reconnecting",
                    _ => "Waiting for preview"
                },
            _lastError is not null || _phase is "Failed" or "Recovering" or "DirectorUnavailable");
        if (_studioOnAirPill is not null) Ui.SetPill(_studioOnAirPill, _streaming ? "LIVE" : "OFF AIR", _streaming);
        if (_studioDirectorStatus is not null) _studioDirectorStatus.Text = _gameSession is null ? (_prepared.Count > 0 ? "Launch a game to start directing." : "Prepare a supported game in the library to begin.") :
            _telemetry is { Connected: true, Ready: true } ? "Director connected and ready" :
            _phase == "DirectorUnavailable" ? "AI director not connected yet. You can go live now; the app keeps trying, and camera switching starts when it connects." :
            "Connecting to the game's AI director…";
        foreach (var button in _studioDirectorButtons) button.IsEnabled = !_busy;
        if (_directorPageTelemetry is not null) _directorPageTelemetry.Text = _telemetry is null ? "No telemetry" :
            $"Scene: {_telemetry.Scene} · Shot: {_telemetry.Shot} · Style: {_telemetry.Style}";
        if (_healthProgramMetrics is not null) _healthProgramMetrics.Text =
            $"Program: {FormatDouble(_mediaStats?.FramesPerSecond, " fps")} · Dropped frames: {(_mediaStats?.PreviewReady == true ? _mediaStats.DroppedFrames.ToString() : "Unavailable")}";
        if (_healthCpuMetrics is not null) _healthCpuMetrics.Text =
            $"CPU: {FormatDouble(_mediaStats?.CpuUsagePercent, "%")} · Local latency: {(_telemetry?.LocalLatencyMs is { } latency && double.IsFinite(latency) ? $"{latency:0} ms" : "Unverified")}";
        if (_healthAudioMetrics is not null) _healthAudioMetrics.Text =
            $"Game audio: {FormatFloat(_mediaStats?.GameAudioLevel)} · Microphone: {FormatFloat(_mediaStats?.MicrophoneLevel)}";
        if (_healthFpsValue is not null) _healthFpsValue.Text = FormatDouble(_mediaStats?.FramesPerSecond, " fps");
        if (_healthLatencyValue is not null) _healthLatencyValue.Text = _telemetry?.LocalLatencyMs is { } measured && double.IsFinite(measured) ? $"{measured:0} ms" : "Unverified";
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _checkingUpdates) { _updateCheckCancellation?.Cancel(); e.Handled = true; return; }
        if (e.Key == Key.Escape && _busy) { CancelWork(); e.Handled = true; return; }
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.K)
        { _ = ShowSearchAsync(); e.Handled = true; return; }
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key is >= Key.D1 and <= Key.D8)
        {
            Navigate(Pages[(int)e.Key - (int)Key.D1].Id);
            e.Handled = true;
        }
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;
        if (_shutdownStarted) return;
        _shutdownStarted = true;
        _status.Text = "Stopping outputs and closing…";
        _work?.Cancel();
        _updateCheckCancellation?.Cancel();
        try
        {
            if (_updateCheckTask is not null)
                try { await _updateCheckTask.WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
            if (_workCompletion is not null)
                try { await _workCompletion.Task.WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            try
            {
                if (_streaming) { await _services.Media.StopStreamingAsync(timeout.Token); _streaming = false; }
                if (_recording) { await _services.Media.StopRecordingAsync(timeout.Token); _recording = false; }
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                _status.Text = "Output stop failed";
                _shutdownStarted = false;
                await ShowMessageAsync("Could not close safely", "An active output did not stop. " + ex.Message + "\n\nStop the output and try closing again.");
                return;
            }
            _services.Director.TelemetryChanged -= DirectorOnTelemetryChanged;
            _services.Log.Added -= LogOnAdded;
            NativePreviewHost.PreviewFailed -= OnPreviewFailed;
            _services.Media.StatisticsChanged -= MediaOnStatisticsChanged;
            await StopDirectorLinkAsync();
            try { await _services.Director.DisconnectAsync(timeout.Token); } catch { }
            if (_gameSession is not null)
            {
                try { await KillGameProcessAsync(timeout.Token); } catch (Exception ex) { Log.Warning("Stop game", "Couldn't stop the game while closing: " + ex.Message); }
                _gameSession = null;
            }
            try { await FinishSessionAsync("Stopped", null, timeout.Token); } catch { }
            try { await _services.Media.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
            try { await _services.Director.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)); } catch { }
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            _status.Text = "Close failed";
            _shutdownStarted = false;
            await ShowMessageAsync("Could not close", ex.Message);
            return;
        }
        _services.Log.EndRun();
        _allowClose = true;
        Close();
    }
}
