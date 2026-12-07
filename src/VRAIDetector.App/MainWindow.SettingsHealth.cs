using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using VRAIDetector.Core;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private static Control HealthRow(string title, string value, bool warning)
    {
        var row = Ui.Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        Ui.Place(row, Ui.Text(title, 12, true), 0);
        Ui.Place(row, Ui.Text(value, 12, false, warning ? Ui.RedBrush : Ui.MutedBrush), 1);
        return row;
    }

    private Task RefreshDevicesAsync() => RunAsync("Refresh devices", async ct =>
    {
        // libobs lists windows and devices synchronously; keep that off the UI thread.
        _targets = await Task.Run(() => _services.Media.GetCaptureTargetsAsync(ct), ct);
        _devices = await Task.Run(() => _services.Media.GetAudioDevicesAsync(ct), ct);
    });

    private Control EditableSetting(string label, string value, Func<string, Task> save, bool browse = false)
    {
        var field = Ui.Input(value);
        var row = Ui.Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto, browse ? GridLength.Auto : new GridLength(0));
        Ui.Place(row, field, 0);
        var button = Ui.Button("Save", () => _ = RunAsync("Save " + label, async _ =>
        {
            // A setting that couldn't be saved is put back, so the page never shows an unsaved value as saved.
            var before = _preferences;
            try { await save(field.Text?.Trim() ?? ""); }
            catch { _preferences = before; throw; }
        }));
        button.Margin = new Thickness(8, 0, 0, 0); Ui.Place(row, button, 1);
        if (browse)
        {
            var pick = Ui.Button("Browse", () => _ = BrowseFolderAsync(field));
            pick.Margin = new Thickness(8, 0, 0, 0); Ui.Place(row, pick, 2);
        }
        return Labeled(label, row);
    }

    private async Task BrowseFolderAsync(TextBox field)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose folder", AllowMultiple = false });
            var path = folders.FirstOrDefault()?.TryGetLocalPath();
            if (path is not null) field.Text = path;
        }
        catch (Exception ex) { await ShowMessageAsync("Cannot choose folder", ex.Message); }
    }

    private Control PreferenceToggle(string label, bool value, Action<bool> update)
    {
        var toggle = Ui.ToggleSwitch(value, label);
        toggle.IsCheckedChanged += (_, _) =>
        {
            if (toggle.IsChecked == value) return;
            if (_busy) { toggle.IsChecked = value; return; }
            _ = RunAsync("Save accessibility", async ct =>
            {
                var before = _preferences;
                update(toggle.IsChecked == true);
                try { await _services.Settings.SaveAsync(_preferences, ct); }
                catch { _preferences = before; throw; }
                ApplyAppearance();
            });
        };
        var row = Ui.Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        Ui.Place(row, Ui.Text(label, 12, true), 0);
        Ui.Place(row, toggle, 1);
        return row;
    }

    private Task SavePreferencesAsync() => _services.Settings.SaveAsync(_preferences);
}
