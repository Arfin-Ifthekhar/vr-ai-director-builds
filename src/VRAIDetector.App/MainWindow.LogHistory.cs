using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using VRAIDetector.Core;

namespace VRAIDetector.App;

/// <summary>Settings → Log history: what the app did and what went wrong, newest first, with Copy log so the player can
/// paste the whole history into a message to whoever is helping them.</summary>
public sealed partial class MainWindow
{
    private const int LogRowsShown = 300;
    private bool _logProblemsOnly;
    private StackPanel? _logList;
    private TextBlock? _logSummary;

    private bool _logRefreshQueued;

    /// <summary>A burst of log entries redraws the list once, half a second later, not once per entry.</summary>
    private void LogOnAdded(object? sender, LogEntry entry)
        => Dispatcher.UIThread.Post(() =>
        {
            if (_logRefreshQueued || _shutdownStarted || _allowClose || _page != "settings" || _settingsTab != "Log history") return;
            _logRefreshQueued = true;
            DispatcherTimer.RunOnce(() =>
            {
                _logRefreshQueued = false;
                if (!_shutdownStarted && !_allowClose && _page == "settings" && _settingsTab == "Log history") PopulateLogList();
            }, TimeSpan.FromMilliseconds(500));
        });

    private Control SettingsLogHistory()
    {
        var card = Ui.Stack(16);
        card.Children.Add(Ui.Subheading("Log history"));
        card.Children.Add(Ui.Caption("What the app did and what went wrong: starting the video engine, launching games, the AI director connection, capturing the game window and streaming. " +
            "If something doesn't work, choose Copy log and paste it into your message to whoever is helping you. Stream keys are never written to the log."));
        var actions = new WrapPanel { Orientation = Orientation.Horizontal };
        void Add(Button button) { button.Margin = new Thickness(0, 0, 8, 8); actions.Children.Add(button); }
        Add(Ui.Button("Copy log", () => _ = CopyLogAsync(), primary: true));
        Add(Ui.Button("Open log folder", () => _ = OpenLogFolderAsync()));
        Add(Ui.Button(_logProblemsOnly ? "Show everything" : "Problems only", () => { _logProblemsOnly = !_logProblemsOnly; RenderPage(); }));
        Add(Ui.Button("Clear log", () => _ = ClearLogAsync(), danger: true));
        card.Children.Add(actions);
        _logSummary = Ui.Caption("");
        card.Children.Add(_logSummary);
        _logList = Ui.Stack(6);
        card.Children.Add(_logList);
        PopulateLogList();
        return Ui.Card(card, solid: _preferences.ReduceTransparency);
    }

    private void PopulateLogList()
    {
        if (_logList is null || _logSummary is null) return;
        var all = Log.Recent(1000);
        var shown = all.Where(e => !_logProblemsOnly || e.Level != LogLevel.Info).Take(LogRowsShown).ToArray();
        var problems = all.Count(e => e.Level != LogLevel.Info);
        _logSummary.Text = all.Count == 0 ? "Nothing logged yet." :
            $"{all.Count} entries · {problems} {(problems == 1 ? "problem" : "problems")} · newest first{(shown.Length < all.Count ? $" · showing {shown.Length}" : "")}" +
            (Log.FilePath is null ? "" : $" · saved in {Log.FilePath}");
        _logList.Children.Clear();
        foreach (var entry in shown) _logList.Children.Add(LogRow(entry));
    }

    private static Control LogRow(LogEntry entry)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), ColumnSpacing = 10 };
        var time = Ui.Caption(entry.Time.ToLocalTime().ToString("MMM d HH:mm:ss"));
        time.MinWidth = 104;
        Ui.Place(row, time, 0);
        var level = Ui.Text(entry.Level switch { LogLevel.Error => "Error", LogLevel.Warning => "Warning", _ => "Info" }, 12, true,
            entry.Level switch { LogLevel.Error => Ui.RedBrush, LogLevel.Warning => new SolidColorBrush(Color.Parse("#A15C00")), _ => Ui.MutedBrush });
        level.MinWidth = 58;
        Ui.Place(row, level, 1);
        var message = new SelectableTextBlock
        {
            Text = $"{entry.Area}: {entry.Message}", TextWrapping = TextWrapping.Wrap, FontSize = 12,
            Foreground = entry.Level == LogLevel.Info ? Ui.InkBrush : Ui.RedBrush
        };
        Ui.Place(row, message, 2);
        return row;
    }

    private string LogHeader() =>
        $"VR AI Director {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)} log · {System.Runtime.InteropServices.RuntimeInformation.OSDescription} · copied {DateTimeOffset.Now:yyyy-MM-dd HH:mm zzz}";

    private async Task CopyLogAsync()
    {
        var text = Log.Export(LogHeader());
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null) { await ShowMessageAsync("Couldn't copy", "The clipboard isn't available. Choose Open log folder and send app-log.txt instead."); return; }
        await clipboard.SetTextAsync(text);
        _status.Text = "Log copied";
    }

    private async Task OpenLogFolderAsync()
    {
        var folder = Log.FilePath is null ? null : Path.GetDirectoryName(Log.FilePath);
        if (folder is null || !Directory.Exists(folder)) { await ShowMessageAsync("No log folder", "This log is kept in memory only. Choose Copy log instead."); return; }
        try { using (Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true })) { } }
        catch (Exception ex) { await ShowMessageAsync("Couldn't open the folder", ex.Message); }
    }

    private async Task ClearLogAsync()
    {
        if (!await ConfirmAsync("Clear log", "Delete the whole log history from this PC? Copy it first if someone needs it.")) return;
        Log.Clear();
        Log.Info("App", "Log cleared.");
        RenderPage();
    }
}
