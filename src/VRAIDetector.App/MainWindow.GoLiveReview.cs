using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private async Task<bool> ConfirmGoLiveAsync()
    {
        var body = Ui.Stack(15);
        body.Children.Add(Ui.Subheading("Let's check your setup."));
        body.Children.Add(Ui.Caption("Review the actual program and destination before your audience joins."));
        var directorRow = new ContentControl { Content = DirectorPreflightRow() };
        _directorPreflightRow = directorRow;
        body.Children.Add(directorRow);
        var previewRow = new ContentControl { Content = PreviewPreflightRow() };
        _previewPreflightRow = previewRow;
        body.Children.Add(previewRow);
        var encoderRow = new ContentControl { Content = EncoderPreflightRow() };
        _encoderPreflightRow = encoderRow;
        body.Children.Add(encoderRow);
        body.Children.Add(PreflightRow("Video output", "1280 × 720 · 30 fps target", true, "Target"));
        body.Children.Add(PreflightRow("YouTube stream key", _hasStreamKey ?
            "Saved in Windows protected storage" : "Stream key required", _hasStreamKey));
        var latencyRow = new ContentControl { Content = LocalDelayPreflightRow() };
        _latencyPreflightRow = latencyRow;
        body.Children.Add(latencyRow);
        body.Children.Add(Ui.Caption("Title and visibility are set in YouTube Studio. With Auto-start on there, YouTube goes live as soon as the program arrives."));
        var dialog = Dialog("Go live review", body, 545);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(Ui.Button("Not yet", () => dialog.Close(false)));
        var goLive = Ui.Button("Go live", () =>
        {
            if (CanStartOutput() && !_streaming) dialog.Close(true);
        }, danger: true);
        goLive.IsEnabled = CanStartOutput() && !_streaming;
        _preflightGoLiveButton = goLive;
        actions.Children.Add(goLive);
        body.Children.Add(actions);
        try { return await dialog.ShowDialog<bool>(this); }
        finally
        {
            if (ReferenceEquals(_directorPreflightRow, directorRow)) _directorPreflightRow = null;
            if (ReferenceEquals(_previewPreflightRow, previewRow)) _previewPreflightRow = null;
            if (ReferenceEquals(_encoderPreflightRow, encoderRow)) _encoderPreflightRow = null;
            if (ReferenceEquals(_latencyPreflightRow, latencyRow)) _latencyPreflightRow = null;
            if (ReferenceEquals(_preflightGoLiveButton, goLive)) _preflightGoLiveButton = null;
        }
    }

    private Control DirectorPreflightRow() => PreflightRow("Game & director",
        _telemetry is { Connected: true, Ready: true } ? "Connected and ready" : "Not verified",
        _telemetry is { Connected: true, Ready: true });

    private Control PreviewPreflightRow() => PreflightRow("Program preview",
        _mediaStats?.PreviewReady == true ? "Captured frames ready" : "No captured frames",
        _mediaStats?.PreviewReady == true);

    private Control LocalDelayPreflightRow() => InfoBanner("Local delay", LocalDelayText(_telemetry?.LocalLatencyMs));

    private static string LocalDelayText(double? measuredLatency) =>
        measuredLatency is { } latency && double.IsFinite(latency) ?
            $"Director-reported local latency: {latency:0} ms. Viewer delay is platform managed." :
            "End-to-end local latency is unverified. Viewer delay is platform managed.";

    private Control EncoderPreflightRow()
    {
        var detected = _mediaDiagnostics is { HardwareEncoderAvailable: true } &&
            !string.IsNullOrWhiteSpace(_mediaDiagnostics.EncoderName);
        var active = detected && _mediaStats is { IsStreaming: true } or { IsRecording: true };
        return PreflightRow("Hardware encoder", UiReadiness.EncoderSummary(_mediaDiagnostics, _mediaStats),
            detected, active ? "Active" : "Initialized");
    }

    private static Control PreflightRow(string title, string detail, bool ready, string? positiveLabel = null)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("31,*,Auto"), ColumnSpacing = 10 };
        var marker = new Border
        {
            Width = 28, Height = 28, CornerRadius = new CornerRadius(14),
            Background = ready ? new SolidColorBrush(Color.FromArgb(153, 229, 246, 237)) :
                new SolidColorBrush(Color.FromArgb(153, 255, 230, 237)),
            Child = Ui.Text(ready ? "✓" : "!", 13, true, ready ?
                new SolidColorBrush(Color.Parse("#16764D")) : Ui.RedBrush)
        };
        Ui.Place(row, marker, 0);
        var copy = Ui.Stack(3);
        copy.Children.Add(Ui.Text(title, 12, true)); copy.Children.Add(Ui.Caption(detail));
        Ui.Place(row, copy, 1);
        Ui.Place(row, Ui.Pill(ready ? positiveLabel ?? "Ready" : "Check", !ready), 2);
        return row;
    }
}
