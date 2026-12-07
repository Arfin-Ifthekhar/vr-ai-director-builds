using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using VRAIDetector.GameIntegration;

namespace VRAIDetector.App;

/// <summary>The Headset page: which headset apps are on this PC, starting them, and how to connect each kind of headset.</summary>
public sealed partial class MainWindow
{
    /// <summary>Replaced in tests with a simulated PC.</summary>
    internal HeadsetLinks Headsets { get; set; } = new();
    private HeadsetStatus? _headset;
    private string _headsetSignature = "";
    private DispatcherTimer? _headsetTimer;
    private string _headsetGuide = "Quest · cable";

    private static readonly (string Tab, string Title, string[] Steps)[] HeadsetGuides =
    [
        ("Quest · cable", "Meta Quest with a USB cable (Quest Link)", [
            "Install the Meta Quest Link app on this PC and sign in with your Meta account.",
            "Connect the headset to a USB 3 port with a USB-C cable.",
            "In the Meta Quest Link app, choose Devices → Add headset, then Quest Link.",
            "In the headset, open Quick Settings and choose Quest Link → Launch.",
            "Back here, the status above shows Meta Quest Link is running."]),
        ("Quest · Air Link", "Meta Quest over Wi-Fi (Air Link)", [
            "Install the Meta Quest Link app on this PC. Connect the PC by Ethernet to a 5 GHz or Wi-Fi 6 router.",
            "In the Meta Quest Link app, open Settings → Beta and turn on Air Link if it's shown.",
            "In the headset, open Quick Settings → Quest Link, turn on Use Air Link, choose this PC and select Launch.",
            "Keep the headset on the same Wi-Fi network as the PC, close to the router."]),
        ("Quest · Virtual Desktop", "Meta Quest or Pico with Virtual Desktop", [
            "Buy and install Virtual Desktop in the headset's store.",
            "Install the free Virtual Desktop Streamer on this PC and sign in with the same account as the headset.",
            "Start the Streamer (Start below), then open Virtual Desktop in the headset and connect to this PC.",
            "For OpenXR games, choose VDXR as the OpenXR runtime in the Streamer, or use SteamVR."]),
        ("Quest · Steam Link", "Meta Quest with Steam Link", [
            "Install SteamVR on this PC (Get SteamVR below opens Steam).",
            "Install the free Steam Link app in the headset's store.",
            "Open Steam on the PC, then open Steam Link in the headset and choose this PC.",
            "For OpenXR games, open SteamVR → Settings → OpenXR and choose Set SteamVR as OpenXR runtime."]),
        ("Other headsets", "Valve Index, HTC Vive, Pico and Windows Mixed Reality", [
            "Install the headset maker's software first (for example VIVE Console or PICO Connect).",
            "Install SteamVR (Get SteamVR below) and start it.",
            "Plug in the headset and its base stations or sensors, and finish SteamVR's room setup.",
            "For OpenXR games, open SteamVR → Settings → OpenXR and choose Set SteamVR as OpenXR runtime."]),
    ];

    /// <summary>A quick check without asking the runtime for the headset; the watch timer fills that in.</summary>
    private HeadsetStatus CheckHeadset()
    {
        try { _headset = Headsets.Check(HeadsetCheck.NoProbe); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { _headset = new HeadsetStatus(null, []); }
        return _headset;
    }

    private static string Signature(HeadsetStatus status) =>
        status.OpenXrRuntimeName + "|" + status.Presence + "|" + string.Join(",", status.Links.Select(l => $"{l.Kind}:{l.Installed}:{l.Running}:{l.IsActiveOpenXr}"));

    /// <summary>Checks the headset apps every few seconds and updates the sidebar, and the Headset page when it is open.
    /// The headset itself is checked every 20 seconds, and not while a game is running so the check can't disturb it.</summary>
    private void StartHeadsetWatch()
    {
        if (_headsetTimer is not null) return;
        CheckHeadset();
        _headsetSignature = Signature(_headset!);
        _headsetTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _headsetTimer.Tick += async (_, _) =>
        {
            if (_shutdownStarted) return; // skip while closing; a close that fails keeps the headset watch running
            await RefreshHeadsetAsync(_gameSession is null ? HeadsetCheck.Cached : HeadsetCheck.NoProbe);
        };
        _headsetTimer.Start();
        _ = RefreshHeadsetAsync(HeadsetCheck.Cached);
    }

    private Task _headsetRefresh = Task.CompletedTask;

    /// <summary>Checks off the UI thread and redraws what shows the headset when anything changed. A timer check while
    /// another is running is dropped; Check again waits for it and then asks the runtime itself.</summary>
    private async Task RefreshHeadsetAsync(HeadsetCheck check)
    {
        if (!_headsetRefresh.IsCompleted)
        {
            if (check != HeadsetCheck.Fresh) return;
            await _headsetRefresh;
        }
        _headsetRefresh = RefreshHeadsetCoreAsync(check);
        await _headsetRefresh;
    }

    private async Task RefreshHeadsetCoreAsync(HeadsetCheck check)
    {
        try
        {
            var status = await Task.Run(() => Headsets.Check(check));
            _headset = status;
            var signature = Signature(status);
            if (signature == _headsetSignature) return;
            _headsetSignature = signature;
            RenderNavigation();
            if (_page == "headset") RenderPage(); // Studio holds the live preview, so it picks this up on its next draw.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { }
    }

    private async Task CheckHeadsetAgainAsync()
    {
        _status.Text = "Checking the headset…";
        _headsetSignature = "";
        await RefreshHeadsetAsync(_gameSession is null ? HeadsetCheck.Fresh : HeadsetCheck.NoProbe);
        _status.Text = HeadsetSummary();
    }

    private string HeadsetSummary()
    {
        if (!OperatingSystem.IsWindows()) return "Windows PC required";
        var status = _headset ?? CheckHeadset();
        if (status.Running is not { } running) return "No headset app running";
        return status.Presence switch
        {
            HeadsetPresence.Connected => $"{running.Name} · headset connected",
            HeadsetPresence.NotFound => $"{running.Name} running · no headset found",
            _ => $"{running.Name} running",
        };
    }

    private Control BuildHeadsetPage()
    {
        var status = _headset ?? CheckHeadset();
        var page = Ui.Stack(24);
        var refresh = Ui.Button("Check again", () => _ = CheckHeadsetAgainAsync());
        page.Children.Add(PageHeading("Create", "Headset", "Connect your VR headset to this PC before you launch a game.", refresh));
        if (!OperatingSystem.IsWindows())
            page.Children.Add(InfoBanner("Windows PC required", "Headsets connect to Windows PCs. These steps work once VR AI Director runs on your Windows PC."));

        var summary = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 14 };
        var running = status.Running is not null;
        var ready = running && !status.HeadsetMissing;
        Ui.Place(summary, new Border
        {
            Width = 46, Height = 46, CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(Color.Parse(ready ? "#DDF3E6" : "#E7EDF5")),
            Child = Ui.Icon("headset", ready ? new SolidColorBrush(Color.Parse("#1F7A4D")) : Ui.MutedBrush, 24)
        }, 0);
        var text = Ui.Stack(3);
        var app = status.Running?.Name;
        text.Children.Add(Ui.Text(
            status.HeadsetConnected ? $"{app} is running and your headset is connected"
            : status.HeadsetMissing ? $"{app} is running, but no headset is connected"
            : running ? $"{app} is running"
            : "No headset app is running", 17, true));
        text.Children.Add(Ui.Caption(
            status.HeadsetConnected ? "Put on the headset and check you can see the PC VR home, then launch your game."
            : status.HeadsetMissing ? $"Turn on the headset and connect it to {app} (see How to connect below). This updates by itself within 20 seconds, or choose Check again."
            : running ? "Put on the headset and check you can see the PC VR home, then launch your game. The headset itself can only be checked when this app is the OpenXR runtime."
            : "Start the app for your headset below, then connect the headset."));
        text.Children.Add(Ui.Caption($"OpenXR games open in: {status.OpenXrRuntimeName ?? "no OpenXR runtime set"}"));
        Ui.Place(summary, text, 1);
        var pill = Ui.Pill(status.HeadsetConnected ? "Ready" : status.HeadsetMissing ? "Headset not found" : running ? "App running" : "Not connected", !ready);
        pill.VerticalAlignment = VerticalAlignment.Center;
        Ui.Place(summary, pill, 2);
        page.Children.Add(Ui.Card(summary, solid: _preferences.ReduceTransparency));

        if (status.RuntimeMismatch is { } mismatch)
            page.Children.Add(InfoBanner($"OpenXR games will open in {status.OpenXrRuntimeName}, not {mismatch.Name}",
                mismatch.Kind switch
                {
                    HeadsetLinkKind.MetaQuestLink => "To play OpenXR games such as First Hand or North Star over Quest Link, open the Meta Quest Link app → Settings → General and choose to set Meta Quest Link as the active OpenXR runtime.",
                    HeadsetLinkKind.SteamVR => "To use SteamVR for OpenXR games, open SteamVR → Settings → OpenXR and choose Set SteamVR as OpenXR runtime.",
                    _ => "To use Virtual Desktop for OpenXR games, choose VDXR as the OpenXR runtime in the Virtual Desktop Streamer.",
                }));

        var apps = Ui.Stack(12);
        apps.Children.Add(Ui.Subheading("Headset apps on this PC"));
        foreach (var link in status.Links)
        {
            apps.Children.Add(Ui.Divider());
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 12 };
            var name = Ui.Stack(3);
            name.Children.Add(Ui.Text(link.Name, 14, true));
            name.Children.Add(Ui.Caption(link.Headsets));
            Ui.Place(row, name, 0);
            var state = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 6, LineSpacing = 6, VerticalAlignment = VerticalAlignment.Center };
            state.Children.Add(Ui.Pill(link.Running ? "Running" : link.Installed ? "Installed" : "Not installed", !link.Installed));
            if (link.IsActiveOpenXr) state.Children.Add(Ui.Pill("OpenXR runtime"));
            Ui.Place(row, state, 1);
            Button action = link.Running ? Ui.Button("Open", () => StartHeadsetApp(link))
                : link.Installed ? Ui.Button("Start", () => StartHeadsetApp(link), primary: true)
                : Ui.Button($"Get {link.Name} ↗", () => _ = InstallHeadsetAppAsync(link));
            action.VerticalAlignment = VerticalAlignment.Center;
            action.IsEnabled = OperatingSystem.IsWindows() || !link.Installed;
            Ui.Place(row, action, 2);
            apps.Children.Add(row);
        }
        if (status.Links.Count == 0) apps.Children.Add(Ui.Caption("Headset apps couldn't be checked on this PC."));
        page.Children.Add(Ui.Card(apps, solid: _preferences.ReduceTransparency));

        var guide = Ui.Stack(14);
        guide.Children.Add(Ui.Subheading("How to connect"));
        guide.Children.Add(Tabs(HeadsetGuides.Select(g => g.Tab).ToArray(), _headsetGuide, tab => { _headsetGuide = tab; RenderPage(); }));
        var selected = HeadsetGuides.FirstOrDefault(g => g.Tab == _headsetGuide);
        if (selected.Steps is null) selected = HeadsetGuides[0];
        guide.Children.Add(Ui.Text(selected.Title, 15, true));
        for (var i = 0; i < selected.Steps.Length; i++)
        {
            var step = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10 };
            Ui.Place(step, new Border
            {
                Width = 24, Height = 24, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1.5), BorderBrush = Ui.InkBrush,
                Child = new TextBlock { Text = (i + 1).ToString(), FontSize = 11, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            }, 0);
            var line = Ui.Text(selected.Steps[i], 13);
            line.TextWrapping = TextWrapping.Wrap;
            line.VerticalAlignment = VerticalAlignment.Center;
            Ui.Place(step, line, 1);
            guide.Children.Add(step);
        }
        page.Children.Add(Ui.Card(guide, solid: _preferences.ReduceTransparency));
        page.Children.Add(InfoBanner("Steam games start SteamVR for you",
            "Games in the library that run through Steam open SteamVR when they start. Quest players still need Quest Link, Air Link, Virtual Desktop or Steam Link connected first."));
        return page;
    }

    private void StartHeadsetApp(HeadsetLink link)
    {
        if (!Headsets.Start(link.Kind)) _ = ShowMessageAsync($"Couldn't start {link.Name}", $"{link.Name} didn't open. Start it from the Windows Start menu instead.");
        else _status.Text = $"Starting {link.Name}…";
    }

    private async Task InstallHeadsetAppAsync(HeadsetLink link)
    {
        if (!Headsets.Install(link)) await ShowMessageAsync($"Get {link.Name}", $"Your browser couldn't be opened. Get {link.Name} from {link.InstallUrl}");
    }

    /// <summary>Before a launch: when no headset app is running, offer the Headset page. Returns false to stop the launch.</summary>
    private async Task<bool> ConfirmHeadsetBeforeLaunchAsync()
    {
        if (!OperatingSystem.IsWindows()) return true;
        _status.Text = "Checking the headset…";
        var status = await Task.Run(() => Headsets.Check(HeadsetCheck.Fresh));
        _headset = status;
        _headsetSignature = Signature(status);
        RenderNavigation();
        if (status.AnyRunning && !status.HeadsetMissing) return true;
        var stack = Ui.Stack(16);
        var title = status.AnyRunning ? "No headset found" : "Connect your headset first";
        stack.Children.Add(Ui.Subheading(title));
        stack.Children.Add(Ui.Text(status.AnyRunning
            ? $"{status.Running!.Name} is running, but it can't find a headset. Turn on the headset and connect it, or the game may open without VR."
            : "No headset app is running. Start Meta Quest Link, SteamVR or Virtual Desktop and connect your headset, or the game may open without VR.", 13));
        var window = Dialog(title, stack);
        var row = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 8 };
        row.Children.Add(Ui.Button("Cancel", () => window.Close("cancel")));
        row.Children.Add(Ui.Button("Launch anyway", () => window.Close("launch")));
        row.Children.Add(Ui.Button("Open Headset page", () => window.Close("headset"), primary: true));
        stack.Children.Add(row);
        var choice = await window.ShowDialog<string?>(this);
        if (choice == "headset") Navigate("headset");
        return choice == "launch";
    }
}
