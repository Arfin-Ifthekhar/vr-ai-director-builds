using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VRAIDetector.Core;

namespace VRAIDetector.App;

/// <summary>The game setup pipeline as the player sees it: each step, overall progress, size and time left, and a
/// notice when the game is ready to launch.</summary>
public sealed partial class MainWindow
{
    private sealed class PipelineRun(string title, bool steam, bool localArchive)
    {
        public string Title { get; } = title;
        public bool Steam { get; } = steam;
        public bool LocalArchive { get; } = localArchive;
        public DateTimeOffset StartedAt { get; } = DateTimeOffset.UtcNow;
        public DateTimeOffset StageStartedAt { get; set; } = DateTimeOffset.UtcNow;
        public PreparationStage Stage { get; set; } = PreparationStage.Validating;
        public double? StageFraction { get; set; }
        public string Message { get; set; } = "Starting…";
        public long Done { get; set; }
        public long? Total { get; set; }
        public string? Failed { get; set; }
        public bool Finished { get; set; }
    }

    private PipelineRun? _pipeline;
    private ContentControl? _pipelineHost;
    private readonly List<(DateTimeOffset At, string Title, string Message, bool Error)> _notifications = [];
    private int _unreadNotifications;
    private Button? _bell;

    private static (PreparationStage Stage, string Label, double Weight)[] PipelineSteps(PipelineRun run) => run.Steam
        ? [(PreparationStage.Validating, "Find the game in Steam", .1), (PreparationStage.Downloading, "Download the AI director", .45), (PreparationStage.InstallingDirector, "Add the AI director to the game", .45)]
        : [(PreparationStage.Validating, "Check game details", .02), (PreparationStage.Downloading, run.LocalArchive ? "Copy the game ZIP" : "Download the game", .55),
           (PreparationStage.Verifying, "Verify the download", .08), (PreparationStage.Extracting, "Unpack the game", .2),
           (PreparationStage.InstallingDirector, "Add the AI director", .12), (PreparationStage.Exporting, "Finish", .03)];

    private static double PipelineFraction(PipelineRun run)
    {
        if (run.Stage == PreparationStage.Complete) return 1;
        var steps = PipelineSteps(run);
        var index = Array.FindIndex(steps, s => s.Stage == run.Stage);
        if (index < 0) return 0;
        return Math.Clamp(steps.Take(index).Sum(s => s.Weight) + steps[index].Weight * (run.StageFraction ?? 0), 0, 1);
    }

    private void OnPipelineProgress(PreparationProgress p)
    {
        if (_pipeline is not { } run) return;
        if (p.Stage != run.Stage) { run.Stage = p.Stage; run.StageStartedAt = DateTimeOffset.UtcNow; }
        run.StageFraction = p.Fraction is { } f && double.IsFinite(f) ? Math.Clamp(f, 0, 1) : null;
        run.Message = p.Message;
        run.Done = p.BytesCompleted;
        run.Total = p.TotalBytes;
        _status.Text = $"Setting up {run.Title} · {PipelineFraction(run):P0}";
        if (_pipelineHost is not null) _pipelineHost.Content = BuildPipelineView(run);
    }

    private static string Size(long bytes) => bytes >= 1024L * 1024 * 1024 ? $"{bytes / 1024d / 1024 / 1024:0.0} GB" : $"{Math.Max(0, bytes) / 1024d / 1024:0} MB";

    /// <summary>Size and time left while bytes are moving, from this stage's average speed.</summary>
    private static string? PipelineDetail(PipelineRun run)
    {
        if (run.Total is not > 0 || run.Stage is not (PreparationStage.Downloading or PreparationStage.Verifying) || run.Done <= 0 || run.Done > run.Total) return null;
        var text = $"{Size(run.Done)} of {Size(run.Total.Value)}";
        var elapsed = DateTimeOffset.UtcNow - run.StageStartedAt;
        if (elapsed < TimeSpan.FromSeconds(3) || run.Done == run.Total) return text;
        var left = TimeSpan.FromSeconds((run.Total.Value - run.Done) / (run.Done / elapsed.TotalSeconds));
        return text + (left.TotalMinutes >= 1 ? $" · about {Math.Ceiling(left.TotalMinutes):0} min left" : " · less than a minute left");
    }

    private Control BuildPipelineView(PipelineRun run)
    {
        var panel = Ui.Stack(10);
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };
        var fraction = PipelineFraction(run);
        Ui.Place(head, Ui.Text(run.Failed is not null ? $"Setting up {run.Title} stopped" : run.Finished ? $"{run.Title} is ready" : $"Setting up {run.Title}", 15, true), 0);
        Ui.Place(head, Ui.Text(run.Failed is not null ? "" : run.Finished ? "100%" : $"{fraction:P0} overall", 15, true, run.Finished ? new SolidColorBrush(Color.Parse("#1F7A4D")) : Ui.InkBrush), 1);
        panel.Children.Add(head);
        var bar = new ProgressBar { Minimum = 0, Maximum = 1, Value = fraction, Height = 8, MinHeight = 8 };
        if (run.Failed is not null) bar.Foreground = Ui.RedBrush;
        Avalonia.Automation.AutomationProperties.SetName(bar, $"Setup progress {fraction:P0}");
        panel.Children.Add(bar);
        var detail = PipelineDetail(run);
        panel.Children.Add(Ui.Caption(run.Failed ?? (run.Finished ? "Ready to launch." : detail is null ? run.Message : $"{run.Message} · {detail}")));

        var steps = PipelineSteps(run);
        var current = run.Stage == PreparationStage.Complete ? steps.Length : Array.FindIndex(steps, s => s.Stage == run.Stage);
        var list = Ui.Stack(6);
        for (var i = 0; i < steps.Length; i++)
        {
            var done = i < current || run.Finished;
            var active = i == current && !run.Finished;
            var failed = active && run.Failed is not null;
            var mark = failed ? "✕" : done ? "✓" : active ? "●" : "○";
            var color = failed ? Ui.RedBrush : done ? new SolidColorBrush(Color.Parse("#1F7A4D")) : active ? Ui.InkBrush : Ui.MutedBrush;
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("22,*,Auto") };
            Ui.Place(row, Ui.Text(mark, 13, true, color), 0);
            Ui.Place(row, Ui.Text(steps[i].Label, 13, active, done || active ? Ui.InkBrush : Ui.MutedBrush), 1);
            if (active && !failed && run.StageFraction is { } stageFraction) Ui.Place(row, Ui.Caption($"{stageFraction:P0} of this step"), 2);
            list.Children.Add(row);
        }
        panel.Children.Add(list);
        return panel;
    }

    /// <summary>The setup card on the Library page while a game is being set up, and after it finishes or stops.</summary>
    private Control? PipelineCard()
    {
        if (_pipeline is null || _selectedGame is null || _pipeline.Title != _selectedGame.Title) { _pipelineHost = null; return null; }
        _pipelineHost = new ContentControl { Content = BuildPipelineView(_pipeline) };
        return _pipelineHost;
    }

    private void Notify(string title, string message, bool error = false)
    {
        _notifications.Insert(0, (DateTimeOffset.Now, title, message, error));
        if (_notifications.Count > 50) _notifications.RemoveAt(_notifications.Count - 1);
        _unreadNotifications++;
        UpdateBell();
    }

    private void UpdateBell()
    {
        if (_bell is null) return;
        var icon = new Grid { Width = 20, Height = 20 };
        icon.Children.Add(Ui.Icon("bell", Ui.MutedBrush, 17));
        if (_unreadNotifications > 0)
            icon.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), Background = Ui.RedBrush, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top });
        _bell.Content = icon;
        var label = _unreadNotifications > 0 ? $"Notifications, {_unreadNotifications} new" : "Notifications";
        ToolTip.SetTip(_bell, label);
        Avalonia.Automation.AutomationProperties.SetName(_bell, label);
    }

    /// <summary>Shown when setup finishes: the game can be launched straight away.</summary>
    private async Task ShowGameReadyAsync(PreparedGame prepared)
    {
        var body = Ui.Stack(14);
        body.Children.Add(Ui.Subheading($"{prepared.Title} is ready"));
        body.Children.Add(Ui.Text(prepared.SteamAppId is null
            ? $"The game and its AI director are set up in:\n{prepared.ExportDirectory}"
            : $"VR AI Director was added to your Steam copy of {prepared.Title}.", 13));
        body.Children.Add(Ui.Caption("Connect your headset, then launch. The AI director starts with the game, and Studio shows its program camera."));
        var dialog = Dialog("Game ready", body, 480);
        var row = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 8 };
        row.Children.Add(Ui.Button("Later", () => dialog.Close(false)));
        row.Children.Add(Ui.Button("Launch now", () => dialog.Close(true), primary: true));
        body.Children.Add(row);
        if (await dialog.ShowDialog<bool>(this) && _selectedPrepared?.ExportDirectory == prepared.ExportDirectory) await LaunchGameAsync();
    }
}
