using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VRAIDetector.Core;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private Control BuildSessionsReferencePage()
    {
        var page = Ui.Stack(30);
        page.Children.Add(PageHeading("Workspace", "Sessions", "A record of every perspective.",
            Ui.Button("Open recordings", () => _ = OpenFolderAsync(_preferences.RecordingDirectory))));
        page.Children.Add(HistorySyncStrip());
        page.Children.Add(Tabs(["All sessions", "Recorded", "Active"], _sessionsTab,
            name => { _sessionsTab = name; RenderPage(); }));
        var list = _sessions.OrderByDescending(s => s.StartedAt).AsEnumerable();
        if (_sessionsTab == "Recorded") list = list.Where(s => s.RecordingPath is not null);
        // Only the session running now is active; an unfinished record from another PC or an earlier crash is not.
        if (_sessionsTab == "Active") list = list.Where(s => s.Id == _sessionRecord?.Id);
        var sessions = list.Take(100).ToArray();
        if (sessions.Length == 0)
        {
            var empty = Ui.Stack(12);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.VerticalAlignment = VerticalAlignment.Center;
            empty.Children.Add(Ui.Icon("sessions", Ui.MutedBrush, 31));
            empty.Children.Add(Ui.Text("Your next session starts here", 19, true));
            empty.Children.Add(Ui.Caption(_sessionsTab == "All sessions" ?
                "Prepare a verified game, then launch it to start a real session." :
                $"No {_sessionsTab.ToLowerInvariant()} sessions yet."));
            var open = Ui.Button("Open game library", () => Navigate("library"), primary: true);
            open.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Children.Add(open);
            var card = Ui.Stack(18);
            card.Children.Add(Ui.Subheading("Recent sessions"));
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,1*,1*,1*,Auto"), ColumnSpacing = 12 };
            Ui.Place(header, Ui.Caption("Session"), 0); Ui.Place(header, Ui.Caption("Duration"), 1);
            Ui.Place(header, Ui.Caption("Output"), 2); Ui.Place(header, Ui.Caption("Status"), 3);
            card.Children.Add(header);
            card.Children.Add(Ui.Divider());
            card.Children.Add(new Grid { MinHeight = 170, Children = { empty } });
            var surface = Ui.Card(card, solid: _preferences.ReduceTransparency);
            page.Children.Add(surface);
        }
        else
        {
            var card = Ui.Stack(10);
            card.Children.Add(Ui.Subheading("Recent sessions"));
            var header = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,1*,1*,1*"), ColumnSpacing = 12 };
            Ui.Place(header, Ui.Caption("Session"), 0); Ui.Place(header, Ui.Caption("Duration"), 1);
            Ui.Place(header, Ui.Caption("Output"), 2); Ui.Place(header, Ui.Caption("Status"), 3);
            card.Children.Add(header);
            foreach (var session in sessions)
            {
                card.Children.Add(Ui.Divider());
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,1*,1*,1*,Auto"), ColumnSpacing = 12 };
                var title = Ui.Stack(3); title.Children.Add(Ui.Text(session.GameTitle, 12, true));
                title.Children.Add(Ui.Caption(session.StartedAt.ToLocalTime().ToString("g") + (session.Device is { Length: > 0 } device ? $" · on {device}" : "")));
                Ui.Place(row, title, 0);
                var duration = session.EndedAt is { } end ? end - session.StartedAt : session.Id == _sessionRecord?.Id ? DateTimeOffset.UtcNow - session.StartedAt : (TimeSpan?)null;
                Ui.Place(row, Ui.Text(duration is { } d ? d.ToString(@"hh\:mm\:ss") : "—", 12), 1);
                Ui.Place(row, Ui.Caption(session.RecordingPath is null ? "No recording" : "Local file"), 2);
                Ui.Place(row, Ui.Pill(session.Status, session.Error is not null || session.Status == "Failed"), 3);
                Ui.Place(row, Ui.Button("Details ↗", () => _ = ShowSessionReportAsync(session)), 4);
                card.Children.Add(row);
                if (session.Error is not null) card.Children.Add(Ui.Text(session.Error, 11, false, Ui.RedBrush));
            }
            page.Children.Add(Ui.Card(card, solid: _preferences.ReduceTransparency));
        }
        page.Children.Add(InfoBanner("Local recordings stay with you.",
            "Manage recording and storage folders in Settings.", () => { _settingsTab = "Storage"; Navigate("settings"); }, "Storage"));
        return page;
    }

    private async Task ShowSessionReportAsync(SessionRecord session)
    {
        var body = Ui.Stack(14);
        body.Children.Add(Ui.Subheading("Session report"));
        body.Children.Add(Ui.Text(session.GameTitle, 16, true));
        body.Children.Add(Ui.Caption($"Started {session.StartedAt.ToLocalTime():f}" + (session.Device is { Length: > 0 } device ? $" on {device}" : "")));
        body.Children.Add(HealthRow("Status", session.Status, session.Error is not null));
        body.Children.Add(HealthRow("Duration", session.EndedAt is { } end ?
            (end - session.StartedAt).ToString(@"hh\:mm\:ss") : session.Id == _sessionRecord?.Id ? "Still active" : "Didn't finish (the app closed first)", false));
        body.Children.Add(HealthRow("Recording", session.RecordingPath is null ? "No local recording" : session.RecordingPath, false));
        if (session.Error is not null) body.Children.Add(Ui.Text(session.Error, 12, false, Ui.RedBrush));
        body.Children.Add(Ui.Caption("Performance measurements are shown only when reported by the running media and director services."));
        var dialog = Dialog("Session report", body, 530);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        actions.Children.Add(Ui.Button("Close", () => dialog.Close()));
        if (session.EndedAt is not null)
            actions.Children.Add(Ui.Button("Delete session record", () => { dialog.Close(); _ = DeleteSessionRecordAsync(session); }, danger: true));
        body.Children.Add(actions);
        await dialog.ShowDialog(this);
    }

    private async Task DeleteSessionRecordAsync(SessionRecord session)
    {
        if (!await ConfirmAsync("Delete session record",
            $"Remove the history record for {session.GameTitle}?{(_player is null ? "" : "\n\nIt's also removed from your Google account's history.")}\n\nRecording files and game exports stay on disk.")) return;
        await RunAsync("Delete session record", async ct =>
        {
            // The account copy goes first: if the server can't be reached, the record stays here too, instead of coming
            // back at the next history sync.
            if (_player is not null && Account is not null) await Account.DeleteSessionAsync(session.Id, ct);
            await _services.Settings.DeleteSessionAsync(session.Id, ct);
            _sessions = await _services.Settings.GetSessionsAsync(ct);
        });
    }
}
