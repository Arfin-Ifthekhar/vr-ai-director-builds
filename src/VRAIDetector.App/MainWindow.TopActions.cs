using Avalonia.Controls;
using Avalonia.Layout;
using VRAIDetector.Core;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private async Task ShowSearchAsync()
    {
        var panel = Ui.Stack(15);
        panel.Children.Add(Ui.Subheading("Search VR AI Director"));
        var input = Ui.Input("", "Search pages and published games");
        panel.Children.Add(input);
        var results = Ui.Stack(8);
        panel.Children.Add(new ScrollViewer { Content = results, MaxHeight = 390 });
        var dialog = Dialog("Search", panel, 540);
        void Draw()
        {
            results.Children.Clear();
            var query = input.Text?.Trim() ?? "";
            var pages = Pages.Where(p => query.Length == 0 || p.Label.Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
            var games = (_catalog?.Games ?? []).Where(g => query.Length > 0 &&
                (g.Title.Contains(query, StringComparison.OrdinalIgnoreCase) || g.Id.Contains(query, StringComparison.OrdinalIgnoreCase))).Take(8).ToArray();
            if (pages.Length > 0)
            {
                results.Children.Add(Ui.Caption("PAGES"));
                foreach (var (id, label) in pages)
                {
                    var button = Ui.Button(label, () => { dialog.Close(); Navigate(id); });
                    button.HorizontalAlignment = HorizontalAlignment.Stretch;
                    results.Children.Add(button);
                }
            }
            if (games.Length > 0)
            {
                results.Children.Add(Ui.Caption("PUBLISHED GAMES"));
                foreach (var game in games)
                {
                    var button = Ui.Button(game.Title, () =>
                    {
                        _selectedGame = game;
                        dialog.Close();
                        Navigate("library");
                    });
                    button.HorizontalAlignment = HorizontalAlignment.Stretch;
                    results.Children.Add(button);
                }
            }
            if (pages.Length == 0 && games.Length == 0)
                results.Children.Add(Ui.Caption(_catalog?.Games.Length > 0 ? "No matching page or published game." : "No matching page. The shared game catalog is empty."));
        }
        input.TextChanged += (_, _) => Draw();
        Draw();
        panel.Children.Add(Ui.Button("Close", () => dialog.Close()));
        await dialog.ShowDialog(this);
    }

    private async Task ShowNotificationsAsync()
    {
        var panel = Ui.Stack(14);
        panel.Children.Add(Ui.Subheading("Notifications"));
        _unreadNotifications = 0;
        UpdateBell();
        var count = 0;
        foreach (var (at, title, message, error) in _notifications.Take(10))
        {
            var item = Ui.Stack(2);
            item.Children.Add(Ui.Text(title, 13, true, error ? Ui.RedBrush : Ui.InkBrush));
            item.Children.Add(Ui.Caption($"{at:t} · {message}"));
            panel.Children.Add(item);
            count++;
        }
        foreach (var (service, error) in _serviceErrors)
        {
            panel.Children.Add(InfoBanner(service + " needs attention", error));
            count++;
        }
        if (_mediaDiagnostics is not null)
            foreach (var message in _mediaDiagnostics.Messages)
            {
                panel.Children.Add(Ui.Caption(message));
                count++;
            }
        if (count == 0) panel.Children.Add(Ui.Caption("No notifications or service alerts yet."));
        var dialog = Dialog("Notifications", panel, 440);
        panel.Children.Add(Ui.Button("Open system health", () => { dialog.Close(); Navigate("health"); }));
        panel.Children.Add(Ui.Button("Close", () => dialog.Close()));
        await dialog.ShowDialog(this);
    }

    private async Task ShowProfileAsync()
    {
        var panel = Ui.Stack(15);
        panel.Children.Add(Ui.Subheading("Account"));
        Window? dialog = null;
        panel.Children.Add(GoogleAccountCard(() => dialog?.Close()));
        panel.Children.Add(Ui.Divider());
        var developer = Ui.Stack(6);
        developer.Children.Add(Ui.Text("Developer access", 13, true));
        developer.Children.Add(Ui.Caption(_creator is null ? "Not logged in. Developers log in to publish games to the shared library." :
            $"Logged in · session expires {_creator.ExpiresAt.ToLocalTime():g}"));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (_creator is null)
            buttons.Children.Add(Ui.Button("Developer login", () => { dialog?.Close(); _ = LoginCreatorAsync(); }));
        else buttons.Children.Add(Ui.Button("Log out", () => { dialog?.Close(); _ = LogoutCreatorAsync(); }));
        buttons.Children.Add(Ui.Button("Open settings", () => { dialog?.Close(); _settingsTab = "Developer access"; Navigate("settings"); }));
        developer.Children.Add(buttons);
        panel.Children.Add(developer);
        dialog = Dialog("Account", panel, 430);
        var close = Ui.Button("Close", () => dialog.Close());
        close.HorizontalAlignment = HorizontalAlignment.Right;
        panel.Children.Add(close);
        await dialog.ShowDialog(this);
    }
}
