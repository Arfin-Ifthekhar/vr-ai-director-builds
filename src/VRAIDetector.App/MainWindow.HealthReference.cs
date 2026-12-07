using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private Control BuildHealthReferencePage()
    {
        var page = Ui.Stack(30);
        page.Children.Add(PageHeading("Workspace", "System health", "A calm view of what's working.",
            Ui.Button("Refresh devices", () => _ = RefreshDevicesAsync())));
        var kpis = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 13 };
        Ui.Place(kpis, HealthMetricCard("Local delay", out _healthLatencyValue,
            _telemetry?.LocalLatencyMs is { } latency && double.IsFinite(latency) ? $"{latency:0} ms" : "Unverified",
            "Requirement ≤ 500 ms · Windows measurement pending"), 0);
        Ui.Place(kpis, HealthMetricCard("Program output", out _healthFpsValue,
            FormatDouble(_mediaStats?.FramesPerSecond, " fps"), "Native 1280 × 720 target"), 1);
        var headset = OperatingSystem.IsWindows() ? (_headset ?? CheckHeadset()) : null;
        Ui.Place(kpis, HealthMetricCard("Headset", out _, headset is null || headset.Running is null ? "Not connected" : headset.HeadsetConnected ? "Headset connected" : headset.HeadsetMissing ? "No headset found" : "Headset app running",
            headset is null ? "Headsets connect on Windows PCs" : headset.Running is { } app ? $"{app.Name} · OpenXR: {headset.OpenXrRuntimeName ?? "not set"}" : "Start Meta Quest Link, SteamVR or Virtual Desktop"), 2);
        page.Children.Add(kpis);

        var latencyCard = Ui.Stack(13);
        latencyCard.Children.Add(Ui.Subheading("Local preview delay"));
        latencyCard.Children.Add(Ui.Pill(_telemetry?.LocalLatencyMs is { } l && double.IsFinite(l) ? "Measured" : "Unverified",
            _telemetry?.LocalLatencyMs is not { } value || !double.IsFinite(value)));
        var graph = new Border { Height = 165, CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(153, 236, 242, 247)),
            Child = Ui.Caption(_telemetry?.LocalLatencyMs is null ?
                "No end-to-end delay samples collected on Windows hardware." :
                "The director reported one local latency value. Continuous sampling is not available.") };
        latencyCard.Children.Add(graph);
        latencyCard.Children.Add(HealthRow("Measured value", _telemetry?.LocalLatencyMs is { } latencyValue && double.IsFinite(latencyValue) ? $"{latencyValue:0} ms" : "Unverified", false));
        latencyCard.Children.Add(HealthRow("Requirement", "≤ 500 ms", false));
        var pipeline = Ui.Stack(12);
        pipeline.Children.Add(Ui.Subheading("Pipeline status"));
        pipeline.Children.Add(PipelineItem("Headset app", HeadsetSummary()));
        pipeline.Children.Add(PipelineItem("Game adapter", _telemetry is { Connected: true, Ready: true } ? "Director ready" : "Waiting for supported game"));
        bool waitingForEngine = _mediaDiagnostics is { IsSupportedPlatform: true, RuntimeAvailable: false };
        pipeline.Children.Add(PipelineItem("Video engine", _mediaDiagnostics?.RuntimeAvailable == true ? "Ready" :
            _mediaDiagnostics is null ? "Checking" : "See Diagnostics"));
        pipeline.Children.Add(PipelineItem("Program renderer", waitingForEngine ? "Waiting for video engine" : _mediaStats?.PreviewReady == true ? "Preview ready" : "No captured frames"));
        pipeline.Children.Add(PipelineItem("Audio capture", waitingForEngine && _devices.Count == 0 ? "Waiting for video engine" : _devices.Count == 0 ? "No devices discovered" : $"{_devices.Count} device(s) discovered"));
        pipeline.Children.Add(PipelineItem("Hardware encoder", waitingForEngine ? "Waiting for video engine" : UiReadiness.EncoderSummary(_mediaDiagnostics, _mediaStats)));
        pipeline.Children.Add(PipelineItem("YouTube RTMPS", _streaming ? "Live" : _hasStreamKey ? "Key saved · off air" : "Key required · off air"));
        var latencySurface = Ui.Card(latencyCard, solid: _preferences.ReduceTransparency);
        var pipelineSurface = Ui.Card(pipeline, solid: _preferences.ReduceTransparency);
        page.Children.Add(TwoCards(latencySurface, pipelineSurface));
        page.Children.Add(InfoBanner("Actual measurements only.",
            "Unavailable FPS, CPU, audio and local delay values are never shown as measured zero."));
        var recovery = Ui.Stack(16);
        recovery.Children.Add(Ui.Subheading("Recovery actions"));
        recovery.Children.Add(Ui.Caption("Open the relevant workspace to check a missing connection or configure a real device."));
        var actions = new WrapPanel { Orientation = Orientation.Horizontal, ItemHeight = 46 };
        actions.Children.Add(Ui.Button("Game library", () => Navigate("library")));
        actions.Children.Add(Ui.Button("Headset", () => Navigate("headset")));
        actions.Children.Add(Ui.Button("Audio devices", () => { _audioTab = "Devices"; Navigate("audio"); }));
        actions.Children.Add(Ui.Button("Broadcast setup", () => { _broadcastTab = "Stream key"; Navigate("broadcast"); }));
        foreach (var action in actions.Children.OfType<Button>()) action.Margin = new Thickness(0, 0, 8, 0);
        recovery.Children.Add(actions);
        var recoveryCard = Ui.Card(recovery, solid: _preferences.ReduceTransparency);
        page.Children.Add(recoveryCard);
        var diagnostics = Ui.Stack(9);
        diagnostics.Children.Add(Ui.Subheading("Diagnostics"));
        foreach (var (name, error) in _serviceErrors)
            diagnostics.Children.Add(Ui.Text($"{name}: {error}", 12, false, Ui.RedBrush));
        if (_mediaDiagnostics is not null)
            foreach (var message in _mediaDiagnostics.Messages) diagnostics.Children.Add(Ui.Caption(message));
        diagnostics.Children.Add(Ui.Button("Copy diagnostics", () => _ = CopyDiagnosticsAsync()));
        page.Children.Add(Ui.Card(diagnostics, solid: _preferences.ReduceTransparency));
        return page;
    }

    private async Task CopyDiagnosticsAsync()
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
        {
            await ShowMessageAsync("Clipboard unavailable", "Open Settings → Log history → Open log folder to find libobs-startup.txt.");
            return;
        }

        try
        {
            var summary = _serviceErrors.Select(pair => $"{pair.Key}: {pair.Value}")
                .Concat(_mediaDiagnostics?.Messages ?? []).ToArray();
            await clipboard.SetTextAsync(await Log.ExportStartupDiagnosticsAsync(LogHeader(), summary));
            _status.Text = "Diagnostics copied";
        }
        catch (Exception)
        {
            await ShowMessageAsync("Couldn't copy diagnostics", "Open Settings → Log history → Open log folder to find libobs-startup.txt.");
        }
    }

    private Control HealthMetricCard(string title, out TextBlock valueControl, string value, string detail)
    {
        var card = Ui.Stack(10);
        card.Children.Add(Ui.Subheading(title));
        valueControl = Ui.Text(value, 25, true);
        card.Children.Add(valueControl);
        card.Children.Add(Ui.Caption(detail));
        var surface = Ui.Card(card, solid: _preferences.ReduceTransparency);
        return surface;
    }

    private static Control PipelineItem(string name, string state)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        row.Children.Add(new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4),
            Background = new SolidColorBrush(Color.Parse("#9CBADB")), VerticalAlignment = VerticalAlignment.Center });
        var text = Ui.Stack(3); text.Children.Add(Ui.Text(name, 12, true)); text.Children.Add(Ui.Caption(state));
        row.Children.Add(text);
        return row;
    }
}
