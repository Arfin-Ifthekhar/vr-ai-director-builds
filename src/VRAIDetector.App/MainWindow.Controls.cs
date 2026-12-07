using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Input;
using VRAIDetector.Core;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private Control DirectorSlider(string label, double min, double max, double initial, Func<double, DirectorCommand> command)
    {
        var slider = new Slider { Minimum = min, Maximum = max, Value = initial, MinWidth = 200, IsEnabled = _telemetry is { Ready: true } && !_busy };
        var value = Ui.Caption($"{initial:0.0}");
        value.Margin = new Thickness(12, 0, 0, 0); value.MinWidth = 30; value.TextAlignment = TextAlignment.Right;
        slider.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) value.Text = $"{slider.Value:0.0}"; };
        slider.PointerReleased += (_, _) => { if (_telemetry is { Ready: true }) _ = SendDirectorAsync(command(slider.Value)); };
        slider.KeyUp += (_, e) => { if (IsSliderKey(e.Key) && _telemetry is { Ready: true }) _ = SendDirectorAsync(command(slider.Value)); };
        var row = Ui.Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        Ui.Place(row, slider, 0); Ui.Place(row, value, 1);
        return Labeled(label, row);
    }

    private Control AudioSlider(string label, float initial, bool muted, Action<float, bool> update)
    {
        var row = Ui.Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        var slider = new Slider { Minimum = 0, Maximum = 100, Value = initial * 100, MinWidth = 170, IsEnabled = _mediaDiagnostics?.RuntimeAvailable == true && !_busy };
        slider.PointerReleased += (_, _) => { update((float)slider.Value / 100, muted); _ = SetAudioLevelsAsync(); };
        slider.KeyUp += (_, e) => { if (IsSliderKey(e.Key)) { update((float)slider.Value / 100, muted); _ = SetAudioLevelsAsync(); } };
        var toggle = new CheckBox { Content = "Mute", IsChecked = muted, Margin = new Thickness(12, 0, 0, 0), IsEnabled = slider.IsEnabled };
        toggle.IsCheckedChanged += (_, _) => { update((float)slider.Value / 100, toggle.IsChecked == true); muted = toggle.IsChecked == true; _ = SetAudioLevelsAsync(); };
        Ui.Place(row, slider, 0); Ui.Place(row, toggle, 1);
        return Labeled(label, row);
    }

    private Task SetAudioLevelsAsync() => RunAsync("Set audio levels", ct =>
        _services.Media.SetAudioLevelsAsync(_gameVolume, _gameMuted, _micVolume, _micMuted, ct), refreshPage: false);

    private bool CanStartOutput() => UiReadiness.CanStartOutput(OperatingSystem.IsWindows(), _mediaDiagnostics, _mediaStats);

    private async Task ToggleStreamingAsync()
    {
        if (_streaming)
        {
            if (!await ConfirmAsync("End stream", "End the live broadcast now?")) return;
            await RunAsync("End stream", async ct =>
            {
                await _services.Media.StopStreamingAsync(ct); _streaming = false;
                _phase = _recording ? "Recording" : "PreviewReady";
                await UpdateSessionStatusAsync(ct);
            });
            return;
        }
        if (!CanStartOutput()) { await ShowMessageAsync("Can't go live yet", UiReadiness.OutputBlocker(OperatingSystem.IsWindows(), _mediaDiagnostics, _mediaStats) ?? "Check System health."); return; }
        string? key;
        try { key = await _services.Settings.GetStreamKeyAsync(); Log.AddSecret(key); }
        catch (Exception ex) { await ShowMessageAsync("Stream key unavailable", ex.Message); return; }
        if (string.IsNullOrWhiteSpace(key))
        {
            _broadcastTab = "Stream key";
            Navigate("broadcast");
            await ShowMessageAsync("Stream key needed", "Copy your stream key from YouTube Studio (Create → Go live → Stream), paste it on the Broadcast page and select Save stream key.");
            return;
        }
        var destination = new StreamDestination(_preferences.StreamServerUrl, key);
        if (!await ConfirmGoLiveAsync()) return;
        if (!CanStartOutput()) { await ShowMessageAsync("Can't go live yet", "Something changed during the review. " + (UiReadiness.OutputBlocker(OperatingSystem.IsWindows(), _mediaDiagnostics, _mediaStats) ?? "Check System health and try again.")); return; }
        await RunAsync("Go live", async ct =>
        {
            await _services.Media.StartStreamingAsync(destination, ct);
            _streaming = true;
            _phase = "Live";
            await UpdateSessionStatusAsync(ct);
        });
    }

    private async Task ToggleRecordingAsync()
    {
        if (_recording)
            await RunAsync("Stop recording", async ct =>
            {
                await _services.Media.StopRecordingAsync(ct); _recording = false;
                _phase = _streaming ? "Live" : "PreviewReady";
                await UpdateSessionStatusAsync(ct);
            });
        else if (CanStartOutput())
            await RunAsync("Start recording", async ct =>
            {
                _recordingPath = await _services.Media.StartRecordingAsync(ct);
                _recording = true; _phase = "Recording";
                await UpdateSessionStatusAsync(ct);
            });
        else await ShowMessageAsync("Recording unavailable", "A ready Windows preview and hardware encoder are required. Check System health.");
    }

    private static string FormatFloat(float? value) => UiReadiness.Measured(value);
    private static string FormatDouble(double? value, string suffix = "") => UiReadiness.Measured(value, suffix);

    private static bool IsSliderKey(Key key) => key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown;

    private async Task UpdateSessionStatusAsync(CancellationToken ct)
    {
        if (_sessionRecord is null && (_streaming || _recording))
            _sessionRecord = new SessionRecord(Guid.NewGuid().ToString("N"), _selectedPrepared?.Title ?? "Capture session",
                DateTimeOffset.UtcNow, null, _streaming ? "Live" : "Recording", _recordingPath, null);
        else if (_sessionRecord is not null)
        {
            if (!_streaming && !_recording && _gameSession is null)
                _sessionRecord = _sessionRecord with { EndedAt = DateTimeOffset.UtcNow, Status = "Stopped", RecordingPath = _recordingPath };
            else
                _sessionRecord = _sessionRecord with { Status = _streaming ? "Live" : _recording ? "Recording" : "Launched", RecordingPath = _recordingPath };
        }
        if (_sessionRecord is not null)
        {
            await _services.Settings.SaveSessionAsync(_sessionRecord, ct);
            _sessions = await _services.Settings.GetSessionsAsync(ct);
            QueueHistorySync();
            if (_sessionRecord.EndedAt is not null) _sessionRecord = null;
        }
    }
}
