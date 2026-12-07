using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using VRAIDetector.Core;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private Control BuildUpdateControls()
    {
        var installedVersion = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "unknown";
        var downloadUri = UiReadiness.UpdateDownloadUri(_updateInfo);
        var details = Ui.Stack(5);
        details.Children.Add(Ui.Text($"VR AI Director · Version {installedVersion}", 12, true));
        var status = _checkingUpdates ? "Checking for updates…" :
            _updateCheckError is not null ? $"Update check failed: {_updateCheckError}" :
            _services.Updates is null ? "Update checks are unavailable in this build." :
            _updateInfo is null ? "Check for the latest published version." :
            !_updateInfo.IsNewer ? $"Up to date · Latest version {_updateInfo.Version}." :
            downloadUri is not null ? $"Version {_updateInfo.Version} is available." :
            _updateInfo.DownloadUrl is null ? $"Version {_updateInfo.Version} is announced; its installer is not published yet." :
            $"Version {_updateInfo.Version} is available, but its download link could not be verified.";
        details.Children.Add(Ui.Text(status, 12, false, _updateCheckError is null ? Ui.MutedBrush : Ui.RedBrush));

        var row = Ui.Columns(new GridLength(1, GridUnitType.Star), GridLength.Auto);
        row.ColumnSpacing = 12;
        Ui.Place(row, details, 0);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var check = Ui.Button(_checkingUpdates ? "Checking…" : "Check for updates", () => _ = CheckForUpdatesAsync());
        check.IsEnabled = _services.Updates is not null && !_busy && !_checkingUpdates;
        actions.Children.Add(check);
        if (downloadUri is not null)
        {
            var download = Ui.Button("Download update", () => _ = OpenUpdateDownloadAsync(), primary: true);
            download.IsEnabled = !_busy && !_checkingUpdates;
            actions.Children.Add(download);
        }
        Ui.Place(row, actions, 1);
        return row;
    }

    private async Task CheckForUpdatesAsync()
    {
        if (_busy || _checkingUpdates) return;
        if (_services.Updates is null)
        {
            _updateCheckError = "The update service is unavailable in this build.";
            RenderPage();
            return;
        }
        _updateInfo = null;
        _updateCheckError = null;
        _checkingUpdates = true;
        var cancellation = new CancellationTokenSource();
        _updateCheckCancellation = cancellation;
        if (_page == "settings" && _settingsTab == "General") RenderPage();
        try
        {
            _updateCheckTask = _services.Updates.CheckAsync(cancellation.Token);
            _updateInfo = await _updateCheckTask;
        }
        catch (OperationCanceledException) { _updateCheckError = "The check was canceled."; }
        catch (Exception ex) { _updateCheckError = ex.Message; }
        finally
        {
            _updateCheckTask = null;
            if (ReferenceEquals(_updateCheckCancellation, cancellation)) _updateCheckCancellation = null;
            cancellation.Dispose();
            _checkingUpdates = false;
            if (!_shutdownStarted && _page == "settings" && _settingsTab == "General") RenderPage();
        }
    }

    private async Task OpenUpdateDownloadAsync()
    {
        var uri = UiReadiness.UpdateDownloadUri(_updateInfo);
        if (uri is null)
        {
            await ShowMessageAsync("Download unavailable", "The update service did not provide a verified public HTTPS installer link.");
            return;
        }
        try { Process.Start(new ProcessStartInfo { FileName = uri.AbsoluteUri, UseShellExecute = true }); }
        catch (Exception ex) { await ShowMessageAsync("Could not open download", ex.Message); }
    }
}
