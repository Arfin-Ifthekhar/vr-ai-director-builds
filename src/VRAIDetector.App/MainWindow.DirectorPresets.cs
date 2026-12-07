using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VRAIDetector.Core;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private Control BuildDirectorPresetsPage()
    {
        var area = Ui.Stack(20);
        var presets = _preferences.DirectorPresets ?? [];
        if (presets.Length == 0)
        {
            var empty = Ui.Stack(15);
            empty.Children.Add(Ui.Subheading("No presets saved"));
            empty.Children.Add(Ui.Icon("director", Ui.MutedBrush, 31));
            empty.Children.Add(Ui.Caption("Save the current style, smoothing and minimum shot length to make them easy to reuse."));
            empty.Children.Add(Ui.Button("Save current settings", () => _ = SaveDirectorPresetAsync(), primary: true));
            var intro = Ui.Stack(15);
            intro.Children.Add(Ui.Subheading("What gets saved"));
            intro.Children.Add(HealthRow("Style", _telemetry?.Style ?? _requestedStyle, false));
            intro.Children.Add(HealthRow("Smoothing", $"{_smoothingSeconds:0.0} s", false));
            intro.Children.Add(HealthRow("Minimum shot", $"{_minimumShotSeconds:0.0} s", false));
            var apply = Ui.Stack(15);
            apply.Children.Add(Ui.Subheading("Apply to a connected game"));
            apply.Children.Add(Ui.Caption("Apply your saved camera style, smoothing and shot length when a supported game is running."));
            apply.Children.Add(Ui.Pill(_telemetry is { Connected: true, Ready: true } ? "Director ready" : "Waiting for game"));
            var emptyCard = Ui.Card(empty, solid: _preferences.ReduceTransparency);
            var introCard = Ui.Card(intro, solid: _preferences.ReduceTransparency);
            var applyCard = Ui.Card(apply, solid: _preferences.ReduceTransparency);
            area.Children.Add(ThreeCards(emptyCard, introCard, applyCard));
        }
        else
        {
            for (var i = 0; i < presets.Length; i += 3)
            {
                var cards = presets.Skip(i).Take(3).Select(BuildPresetCard).ToArray();
                area.Children.Add(ThreeCards(cards));
            }
        }
        return area;
    }

    private Control ThreeCards(params Control[] cards)
    {
        if (_compact)
        {
            var stack = Ui.Stack(12);
            foreach (var card in cards) stack.Children.Add(card);
            return stack;
        }
        var grid = Ui.Columns(new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star));
        grid.ColumnSpacing = 14;
        for (var i = 0; i < cards.Length; i++) Ui.Place(grid, cards[i], i);
        return grid;
    }

    private Control BuildPresetCard(DirectorPreset preset)
    {
        var body = Ui.Stack(16);
        body.Children.Add(Ui.Subheading(preset.Name));
        body.Children.Add(Ui.Icon("director", Ui.InkBrush, 25));
        body.Children.Add(Ui.Caption($"{preset.Style} style · {preset.SmoothingSeconds:0.0} s smoothing · {preset.MinimumShotSeconds:0.0} s minimum shot"));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(Ui.Button("Apply preset", () => _ = ApplyDirectorPresetAsync(preset), primary: true));
        actions.Children.Add(Ui.Button("Delete", () => _ = DeleteDirectorPresetAsync(preset), danger: true));
        body.Children.Add(actions);
        var card = Ui.Card(body, solid: _preferences.ReduceTransparency);
        return card;
    }

    private async Task SaveDirectorPresetAsync()
    {
        if (_busy) return;
        var body = Ui.Stack(14);
        body.Children.Add(Ui.Subheading("Save a director preset"));
        var name = Ui.Input("", "Preset name");
        body.Children.Add(Labeled("Name", name));
        body.Children.Add(Ui.Caption($"Style: {_telemetry?.Style ?? _requestedStyle} · Smoothing: {_smoothingSeconds:0.0} s · Minimum shot: {_minimumShotSeconds:0.0} s"));
        var error = Ui.Text("", 12, false, Ui.RedBrush);
        body.Children.Add(error);
        var dialog = Dialog("Save preset", body, 500);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(Ui.Button("Cancel", () => dialog.Close()));
        var submitting = false;
        Button? save = null;
        save = Ui.Button("Save preset", async () =>
        {
            if (submitting) return;
            var trimmed = name.Text?.Trim() ?? "";
            if (trimmed.Length is < 1 or > 80) { error.Text = "Name must be 1–80 characters."; return; }
            if ((_preferences.DirectorPresets ?? []).Any(p => string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase)))
            { error.Text = "A preset with that name already exists."; return; }
            submitting = true; save!.IsEnabled = false;
            try
            {
                var preset = new DirectorPreset(trimmed, _telemetry?.Style is "Balanced" or "Action" or "Calm" ? _telemetry.Style : _requestedStyle,
                    _smoothingSeconds, _minimumShotSeconds);
                var next = _preferences with { DirectorPresets = [.. (_preferences.DirectorPresets ?? []), preset] };
                await _services.Settings.SaveAsync(next);
                _preferences = next;
                dialog.Close();
                _directorTab = "Presets";
                RenderPage();
            }
            catch (Exception ex) { error.Text = ex.Message; }
            finally { submitting = false; save!.IsEnabled = true; }
        }, primary: true);
        actions.Children.Add(save); body.Children.Add(actions);
        await dialog.ShowDialog(this);
    }

    private async Task ApplyDirectorPresetAsync(DirectorPreset preset)
    {
        if (_telemetry is not { Connected: true, Ready: true })
        { await ShowMessageAsync("Director unavailable", "Launch a supported game and wait for the director before applying a preset."); return; }
        await RunAsync("Apply preset", async ct =>
        {
            await _services.Director.SendAsync(new DirectorCommand(DirectorCommandKind.SetStyle, preset.Style), ct);
            await _services.Director.SendAsync(new DirectorCommand(DirectorCommandKind.SetSmoothing, Number: preset.SmoothingSeconds), ct);
            await _services.Director.SendAsync(new DirectorCommand(DirectorCommandKind.SetMinimumShotSeconds, Number: preset.MinimumShotSeconds), ct);
            _requestedStyle = preset.Style;
            _smoothingSeconds = preset.SmoothingSeconds;
            _minimumShotSeconds = preset.MinimumShotSeconds;
        });
    }

    private async Task DeleteDirectorPresetAsync(DirectorPreset preset)
    {
        if (!await ConfirmAsync("Delete preset", $"Delete the local preset '{preset.Name}'? This does not change the running director.")) return;
        await RunAsync("Delete preset", async ct =>
        {
            var next = _preferences with { DirectorPresets = _preferences.DirectorPresets.Where(p =>
                !string.Equals(p.Name, preset.Name, StringComparison.OrdinalIgnoreCase)).ToArray() };
            await _services.Settings.SaveAsync(next, ct);
            _preferences = next;
        });
    }
}
