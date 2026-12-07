using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private Control BuildBroadcastReferencePage()
    {
        var page = Ui.Stack(24);
        var goLive = Ui.Button(_streaming ? "End stream" : "Review & go live", () => _ = ToggleStreamingAsync(), danger: true);
        goLive.IsEnabled = !_busy;
        page.Children.Add(PageHeading("Create", "Broadcast", "Paste your YouTube stream key and go live.", goLive));
        page.Children.Add(Tabs(["Stream key", "Output"], _broadcastTab,
            name => { _broadcastTab = name; RenderPage(); }));
        if (_broadcastTab == "Output")
        {
            page.Children.Add(BroadcastOutputCard());
            return page;
        }
        page.Children.Add(TwoCards(BroadcastKeyCard(), BroadcastSummaryCard()));
        return page;
    }

    private Control BroadcastKeyCard()
    {
        var stream = Ui.Stack(14);
        stream.Children.Add(Ui.Subheading("YouTube stream key"));
        var steps = Ui.Stack(8);
        foreach (var (number, text) in new[]
        {
            ("1", "Open YouTube Studio in a web browser and choose Create → Go live → Stream. The YouTube phone app doesn't show stream keys."),
            ("2", "Set the title and visibility there, keep Auto-start on, and copy the Stream key."),
            ("3", "Paste the key below and select Save stream key. Then select Review & go live."),
        })
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10 };
            Ui.Place(row, new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Ui.Soft, VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = number, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Ui.InkBrush,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            }, 0);
            Ui.Place(row, Ui.Text(text, 13), 1);
            steps.Children.Add(row);
        }
        stream.Children.Add(steps);
        stream.Children.Add(Ui.Button("Open YouTube Studio ↗", () => OpenInBrowser(YouTubeStudioLiveUrl)));
        stream.Children.Add(Ui.Divider());
        var key = Ui.SecretInput(_hasStreamKey ? "Paste a new key to replace the saved one" : "Paste stream key");
        stream.Children.Add(Labeled("Stream key", key, _hasStreamKey ? "A key is saved in Windows protected storage. It's never shown again." : "No key saved yet."));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var save = Ui.Button("Save stream key", () => _ = RunAsync("Save stream key", async ct =>
        {
            var value = key.Text?.Trim() ?? "";
            Log.AddSecret(value);
            if (value.Length == 0) throw new ArgumentException("Paste the stream key from YouTube Studio first.");
            if (value.Length < 8 || value.Any(char.IsWhiteSpace) || value.StartsWith("rtmp", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("That doesn't look like a stream key. Copy the Stream key field in YouTube Studio, not the Stream URL.");
            await _services.Settings.SaveStreamKeyAsync(value, ct);
            _hasStreamKey = true;
            key.Text = "";
        }), primary: true);
        save.IsEnabled = !_busy;
        actions.Children.Add(save);
        if (_hasStreamKey)
        {
            var remove = Ui.Button("Remove saved key", () => _ = RunAsync("Remove stream key", async ct =>
            {
                await _services.Settings.SaveStreamKeyAsync(null, ct);
                _hasStreamKey = false;
            }));
            remove.IsEnabled = !_busy && !_streaming;
            actions.Children.Add(remove);
        }
        stream.Children.Add(actions);
        stream.Children.Add(Labeled("Server", Ui.ReadOnlyField(_preferences.StreamServerUrl), "Filled in for you. It's YouTube's secure (RTMPS) address for the same key."));
        return Ui.Card(stream, solid: _preferences.ReduceTransparency);
    }

    private Control BroadcastSummaryCard()
    {
        var summary = Ui.Stack(13);
        summary.Children.Add(Ui.Subheading("Your broadcast"));
        var art = new Grid { Height = 200 };
        art.Children.Add(LandscapeIllustration.Create());
        art.Children.Add(new Border { Background = new SolidColorBrush(Color.FromArgb(170, 25, 47, 55)),
            VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(10),
            Child = Ui.Text("NO PROGRAM FOOTAGE", 10, true, Brushes.White) });
        summary.Children.Add(new Border { Child = art, CornerRadius = new CornerRadius(12), ClipToBounds = true });
        summary.Children.Add(Ui.Text(_selectedPrepared?.Title ?? "No game selected", 14, true));
        summary.Children.Add(Ui.Caption(_hasStreamKey ? "YouTube · stream key saved" : "YouTube · paste a stream key to go live"));
        summary.Children.Add(Ui.Divider());
        summary.Children.Add(HealthRow("Output", "720p · 30 fps target", false));
        summary.Children.Add(HealthRow("Local delay", _telemetry?.LocalLatencyMs is { } latency && double.IsFinite(latency) ? $"{latency:0} ms" : "Unverified", false));
        summary.Children.Add(HealthRow("Viewer delay", "Platform managed", false));
        summary.Children.Add(Ui.Caption(CanStartOutput() ? "Preview and hardware encoder are ready. Output starts when you go live." :
            OperatingSystem.IsWindows() ? "Start a game preview and check hardware encoding before streaming." : "Streaming needs Windows capture and encoding."));
        return Ui.Card(summary, solid: _preferences.ReduceTransparency);
    }

    private Control BroadcastOutputCard()
    {
        var output = Ui.Stack(13);
        output.Children.Add(Ui.Subheading("Local output"));
        output.Children.Add(Ui.Caption("Embedded capture and encoding are part of VR AI Director. Recording files remain on this PC."));
        output.Children.Add(HealthRow("Video", "1280 × 720 · 30 fps target", false));
        output.Children.Add(HealthRow("Encoder", UiReadiness.EncoderSummary(_mediaDiagnostics, _mediaStats), _mediaDiagnostics?.HardwareEncoderAvailable != true));
        output.Children.Add(HealthRow("Preview", _mediaStats?.PreviewReady == true ? "Ready" : "Unavailable", _mediaStats?.PreviewReady != true));
        output.Children.Add(Ui.Caption($"Recording folder: {_preferences.RecordingDirectory}"));
        if (_recordingPath is not null) output.Children.Add(Ui.Caption($"Last file: {_recordingPath}"));
        var record = Ui.Button(_recording ? "Stop recording" : "Start recording", () => _ = ToggleRecordingAsync(), danger: _recording);
        record.IsEnabled = !_busy && (_recording || CanStartOutput());
        output.Children.Add(record);
        return Ui.Card(output, solid: _preferences.ReduceTransparency);
    }
}
