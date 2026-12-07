using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private async Task ShowWorkspaceGuideAsync()
    {
        var body = Ui.Stack(18);
        body.Children.Add(Ui.Caption("VR AI DIRECTOR"));
        var title = Ui.Subheading("");
        body.Children.Add(title);
        var steps = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 8 };
        body.Children.Add(steps);
        var content = new ContentControl();
        body.Children.Add(content);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        body.Children.Add(actions);
        var dialog = Dialog("Workspace guide", body, 660);
        var step = 0;
        void Draw()
        {
            title.Text = step switch { 0 => "A fresh perspective.", 1 => "Pick a game and connect.", _ => "Go live." };
            steps.Children.Clear();
            for (var i = 0; i < 3; i++)
            {
                var bar = new Border { Height = 5, CornerRadius = new CornerRadius(3),
                    Background = i <= step ? Ui.InkBrush : new SolidColorBrush(Ui.Line) };
                Ui.Place(steps, bar, i);
            }
            var page = Ui.Stack(16);
            var hero = new Border
            {
                Height = 112, CornerRadius = new CornerRadius(17),
                Background = new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                    GradientStops = [new GradientStop(Color.Parse("#D6EAF8"), 0), new GradientStop(Color.Parse("#E9E7F5"), 1)]
                },
                Child = Ui.Icon(step == 0 ? "director" : step == 1 ? "library" : "broadcast", Ui.InkBrush, 46)
            };
            page.Children.Add(hero);
            page.Children.Add(Ui.Text(step switch
            {
                0 => "You play. VR AI Director directs.",
                1 => "Set up a game, then connect your headset.",
                _ => "Add your stream key, launch and go live."
            }, 17, true));
            page.Children.Add(Ui.Caption(step switch
            {
                0 => "The director controls a separate spectator view. Your headset view stays yours.",
                1 => "Steam games use your own copy and get the director added; other games download with it built in. Then start Meta Quest Link, SteamVR or Virtual Desktop on the Headset page.",
                _ => "Paste your YouTube stream key in Broadcast, launch the game and check the program preview in Studio. Viewers see the AI-directed camera, not your headset view."
            }));
            page.Children.Add(InfoBanner(step == 0 ? "Native 720p30 target" : step == 1 ? "Unverified games" : "No simulated readiness",
                step == 0 ? "Frame rate and latency appear only when measured." :
                step == 1 ? "A game marked Unverified hasn't been tested with the director yet. Developers can install it to test it." :
                "Open System health to inspect actual service and device status."));
            content.Content = page;
            actions.Children.Clear();
            actions.Children.Add(Ui.Button(step == 0 ? "Explore on my own" : "Back", () =>
            {
                if (step == 0) dialog.Close(); else { step--; Draw(); }
            }));
            actions.Children.Add(Ui.Button(step == 2 ? "Open game library" : "Continue", () =>
            {
                if (step == 2) { dialog.Close(); Navigate("library"); }
                else { step++; Draw(); }
            }, primary: true));
        }
        Draw();
        await dialog.ShowDialog(this);
    }
}
