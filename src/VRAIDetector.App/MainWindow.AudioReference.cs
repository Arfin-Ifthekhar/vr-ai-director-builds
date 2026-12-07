using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private Control BuildAudioReferencePage()
    {
        var page = Ui.Stack(30);
        page.Children.Add(PageHeading("Create", "Audio mixer", "Every moment, heard clearly.",
            Ui.Button("Sound check", () => _ = RefreshDevicesAsync())));
        page.Children.Add(Tabs(["Mixer", "Devices", "Processing"], _audioTab,
            name => { _audioTab = name; RenderPage(); }));
        if (_audioTab == "Devices")
        {
            page.Children.Add(AudioDevicesCard());
            return page;
        }
        if (_audioTab == "Processing")
        {
            page.Children.Add(AudioProcessingCard());
            return page;
        }
        var game = AudioSourceCard("Game audio", "Application audio", _mediaStats?.GameAudioLevel, _gameVolume, _gameMuted,
            (volume, muted) => { _gameVolume = volume; _gameMuted = muted; });
        var mic = AudioSourceCard("Microphone", _preferences.MicrophoneDeviceId is null ? "No microphone selected" :
            _devices.FirstOrDefault(d => d.Id == _preferences.MicrophoneDeviceId)?.Name ?? "Microphone disconnected",
            _mediaStats?.MicrophoneLevel, _micVolume, _micMuted,
            (volume, muted) => { _micVolume = volume; _micMuted = muted; });
        page.Children.Add(TwoCards(game, mic));
        var output = Ui.Stack(25);
        output.Children.Add(Ui.Subheading("Master output"));
        output.Children.Add(Ui.Caption(_mediaDiagnostics?.RuntimeAvailable == true ? "Embedded media engine initialized" :
            OperatingSystem.IsWindows() ? "Media runtime unavailable" : "Windows media runtime required"));
        var row = Ui.Columns(new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star));
        Ui.Place(row, Metric("Program format", "1280 × 720 · 30 fps target"), 0);
        Ui.Place(row, Metric("Device status", _devices.Count == 0 ? "No devices discovered" : $"{_devices.Count} device(s) discovered"), 1);
        output.Children.Add(row);
        var outputCard = Ui.Card(output, solid: _preferences.ReduceTransparency);
        page.Children.Add(outputCard);
        return page;
    }

    private Control AudioSourceCard(string title, string device, float? level, float volume, bool muted, Action<float, bool> update)
    {
        var card = Ui.Stack(21);
        card.Children.Add(Ui.Subheading(title));
        var badge = new Border
        {
            Width = 42, Height = 42, CornerRadius = new CornerRadius(11),
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = title == "Microphone" ?
                    [new GradientStop(Color.Parse("#D4B6F4"), 0), new GradientStop(Color.Parse("#8D72CA"), 1)] :
                    [new GradientStop(Color.Parse("#9ED8E9"), 0), new GradientStop(Color.Parse("#4E9ABB"), 1)]
            },
            Child = Ui.Icon(title == "Microphone" ? "mic" : "library", Brushes.White, 21)
        };
        card.Children.Add(badge);
        var row = Ui.Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        Ui.Place(row, Ui.Caption("Input level"), 0);
        Ui.Place(row, Ui.Caption(UiReadiness.Measured(level)), 1);
        card.Children.Add(row);
        card.Children.Add(new ProgressBar { Minimum = 0, Maximum = 1, Height = 7,
            Value = level is { } v && float.IsFinite(v) ? Math.Clamp(v, 0, 1) : 0,
            IsEnabled = level is { } x && float.IsFinite(x) });
        card.Children.Add(Ui.Caption("−60                       −30                       −12                        0"));
        card.Children.Add(AudioSlider("Output volume", volume, muted, update));
        card.Children.Add(Ui.Divider());
        card.Children.Add(Ui.Caption(device));
        var surface = Ui.Card(card, solid: _preferences.ReduceTransparency);
        return surface;
    }

    private Control AudioDevicesCard()
    {
        var card = Ui.Stack(12);
        card.Children.Add(Ui.Subheading("Audio devices"));
        if (_devices.Count == 0) card.Children.Add(Ui.Caption(OperatingSystem.IsWindows() ?
            "No audio devices were discovered. Check Windows sound settings or System health." :
            "Audio device enumeration requires Windows."));
        var inputs = _devices.Where(d => d.IsInput).ToArray();
        var mic = new ComboBox { ItemsSource = new[] { "None" }.Concat(inputs.Select(d => d.Name)).ToArray(),
            SelectedIndex = Math.Max(0, Array.FindIndex(inputs, d => d.Id == _preferences.MicrophoneDeviceId) + 1),
            MinWidth = 220, IsEnabled = inputs.Length > 0 && !_busy };
        mic.SelectionChanged += (_, _) =>
        {
            var id = mic.SelectedIndex <= 0 ? null : inputs[mic.SelectedIndex - 1].Id;
            _ = RunAsync("Set microphone", async ct =>
            {
                await _services.Media.SetMicrophoneAsync(id, ct);
                _preferences = _preferences with { MicrophoneDeviceId = id };
                await _services.Settings.SaveAsync(_preferences, ct);
            });
        };
        card.Children.Add(Labeled("Microphone", mic));
        foreach (var device in _devices)
            card.Children.Add(Ui.Caption($"{(device.IsInput ? "Input" : "Output")} · {device.Name}"));
        return Ui.Card(card, solid: _preferences.ReduceTransparency);
    }

    private Control AudioProcessingCard()
    {
        var savedOptions = _preferences.AudioProcessing ?? new VRAIDetector.Core.AudioProcessingPreferences();
        var options = _mediaDiagnostics?.RuntimeAvailable == true && !_audioProcessingApplied
            ? new VRAIDetector.Core.AudioProcessingPreferences() : savedOptions;
        var card = Ui.Stack(20);
        card.Children.Add(Ui.Subheading("Microphone processing"));
        card.Children.Add(ProcessingToggle("Noise suppression", "Reduce steady background noise from the selected microphone.",
            options, options.NoiseSuppression, (current, enabled) => current with { NoiseSuppression = enabled }));
        card.Children.Add(Ui.Divider());
        card.Children.Add(ProcessingToggle("Noise gate", "Mute quiet background sounds when you are not speaking.",
            options, options.NoiseGate, (current, enabled) => current with { NoiseGate = enabled }));
        card.Children.Add(Ui.Divider());
        card.Children.Add(ProcessingToggle("Compressor", "Reduce large changes in microphone loudness.",
            options, options.Compressor, (current, enabled) => current with { Compressor = enabled }));
        card.Children.Add(Ui.Divider());
        card.Children.Add(ProcessingToggle("Limiter", "Catch microphone peaks before they clip.",
            options, options.Limiter, (current, enabled) => current with { Limiter = enabled }));
        card.Children.Add(InfoBanner(_mediaDiagnostics?.RuntimeAvailable == true && !_audioProcessingApplied ?
            "Processing not applied" : "Microphone processing only",
            _mediaDiagnostics?.RuntimeAvailable == true && !_audioProcessingApplied ?
                "Saved filter choices could not be applied. Retry a switch or check System health for the error." :
                _mediaDiagnostics?.RuntimeAvailable == true ?
                    "Changes apply to the current microphone and are saved for future launches." :
                    "Selections are stored locally and apply when the Windows media engine starts with a microphone."));
        var surface = Ui.Card(card, solid: _preferences.ReduceTransparency);
        return surface;
    }

    /// <param name="shown">The choices the card displays. A change builds on these, not on saved choices that couldn't be
    /// applied, so switching one filter on never silently switches on others the card shows as off.</param>
    private Control ProcessingToggle(string title, string description, VRAIDetector.Core.AudioProcessingPreferences shown, bool value,
        Func<VRAIDetector.Core.AudioProcessingPreferences, bool, VRAIDetector.Core.AudioProcessingPreferences> update)
    {
        var row = Ui.Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        var copy = Ui.Stack(6);
        copy.Children.Add(Ui.Text(title, 12, true));
        copy.Children.Add(Ui.Caption(description));
        Ui.Place(row, copy, 0);
        var toggle = Ui.ToggleSwitch(value, title);
        toggle.IsCheckedChanged += (_, _) =>
        {
            if (toggle.IsChecked == value) return;
            if (_busy) { toggle.IsChecked = value; return; }
            var enabled = toggle.IsChecked;
            _ = RunAsync("Save audio processing", async ct =>
            {
                var previousProcessing = _preferences.AudioProcessing ?? new VRAIDetector.Core.AudioProcessingPreferences();
                var nextProcessing = update(shown, enabled);
                var next = _preferences with { AudioProcessing = nextProcessing };
                var runtimeAvailable = _mediaDiagnostics?.RuntimeAvailable == true;
                var previouslyApplied = _audioProcessingApplied;
                if (runtimeAvailable)
                {
                    await _services.Media.SetAudioProcessingAsync(nextProcessing, ct);
                    _audioProcessingApplied = true;
                }
                try
                {
                    await _services.Settings.SaveAsync(next, ct);
                    _preferences = next;
                    if (runtimeAvailable) _serviceErrors.Remove("Audio processing");
                }
                catch (Exception saveError)
                {
                    if (runtimeAvailable)
                    {
                        try
                        {
                            await _services.Media.SetAudioProcessingAsync(previousProcessing, CancellationToken.None);
                            _audioProcessingApplied = previouslyApplied;
                        }
                        catch (Exception rollbackError)
                        {
                            _audioProcessingApplied = false;
                            _serviceErrors["Audio processing"] = rollbackError.Message;
                            throw new InvalidOperationException("Audio settings could not be saved or restored to their previous state.",
                                new AggregateException(saveError, rollbackError));
                        }
                    }
                    throw;
                }
            });
        };
        Ui.Place(row, toggle, 1);
        return row;
    }
}
