using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VRAIDetector.Core;

namespace VRAIDetector.App;

/// <summary>If the app vanished last time (a crash, or Windows ended it), say so at the next start and show the last
/// log lines with Copy log, so the player can send the cause without hunting for files. A native crash inside the
/// video engine never reaches .NET's crash handler, so the log's last lines are the only record of the step that died.</summary>
public sealed partial class MainWindow
{
    private UncleanExit? _uncleanExit;

    private void BeginRunRecord()
    {
        _uncleanExit = Log.BeginRun(Environment.ProcessId, IsAppProcessRunning);
        if (_uncleanExit is not null)
            Log.Warning("App", "The previous run of the app didn't close normally" +
                (_uncleanExit.StartedAt is { } at ? $" (it started {at.ToLocalTime():yyyy-MM-dd HH:mm})." : "."));
    }

    private static bool IsAppProcessRunning(int processId)
    {
        try
        {
            using var other = Process.GetProcessById(processId);
            using var self = Process.GetCurrentProcess();
            return !other.HasExited && string.Equals(other.ProcessName, self.ProcessName, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    private async Task ShowUncleanExitReportAsync()
    {
        if (_uncleanExit is not { } report || _shutdownStarted) return;
        _uncleanExit = null;
        var lines = string.Join(Environment.NewLine, report.LastEntries.Select(e => e.ToLine()));
        var stack = Ui.Stack(14);
        stack.Children.Add(Ui.Subheading("VR AI Director closed unexpectedly"));
        stack.Children.Add(Ui.Text("Last time the app closed without warning" +
            (report.StartedAt is { } at ? $" (the run that started {at.ToLocalTime():d MMM HH:mm})" : "") +
            ". The lines below are the last things it did. Choose Copy report and send it to whoever is helping you.", 13));
        var box = new TextBox
        {
            Text = lines.Length == 0 ? "No log lines were saved." : lines, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Consolas, Menlo, monospace"), FontSize = 11, Height = 220,
            AcceptsReturn = true
        };
        ScrollViewer.SetVerticalScrollBarVisibility(box, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        stack.Children.Add(box);
        stack.Children.Add(Ui.Caption("If it keeps happening, Windows' Event Viewer → Windows Logs → Application also has an \"Application Error\" entry naming the part that crashed."));
        var window = Dialog("App closed unexpectedly", stack, 620);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(Ui.Button("Close", () => window.Close()));
        actions.Children.Add(Ui.Button("Copy report", () => _ = CopyCrashReportAsync(window, lines), primary: true));
        stack.Children.Add(actions);
        await window.ShowDialog(this);
    }

    private async Task CopyCrashReportAsync(Window window, string lines)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(window)?.Clipboard;
            if (clipboard is null) { _status.Text = "Clipboard unavailable: open Settings → Log history → Open log folder"; return; }
            await clipboard.SetTextAsync(LogHeader() + Environment.NewLine + "Previous run closed unexpectedly. Last log lines:" + Environment.NewLine + lines);
            _status.Text = "Crash report copied";
            window.Close();
        }
        catch (Exception ex) { Log.Warning("App", "Couldn't copy the crash report: " + ex.Message); }
    }
}
