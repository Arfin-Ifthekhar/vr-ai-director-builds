using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VRAIDetector.Core;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private async Task ShowCameraSheetAsync()
    {
        var body = Ui.Stack(15);
        body.Children.Add(Ui.Subheading("Camera angles"));
        body.Children.Add(Ui.Caption("Choose a program angle for the connected game. Your headset view remains independent."));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 10, RowSpacing = 10 };
        var dialog = Dialog("Camera angles", body, 590);
        var names = new[] { "Wide", "Follow", "Orbit", "CloseUp" };
        for (var i = 0; i < names.Length; i++)
        {
            var name = names[i];
            var content = Ui.Stack(8);
            content.Children.Add(new Border { Child = LandscapeIllustration.Create(), Height = 100, CornerRadius = new CornerRadius(9), ClipToBounds = true });
            content.Children.Add(Ui.Text(name, 12, true));
            var card = new Button
            {
                Content = content, Background = Ui.Surface, BorderBrush = new SolidColorBrush(Ui.Line),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(13), Padding = new Thickness(6),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            card.Click += (_, _) =>
            {
                dialog.Close();
                if (_telemetry is not { Connected: true, Ready: true })
                    _ = ShowMessageAsync("Director unavailable", "Launch a supported game before choosing a camera angle.");
                else _ = SendDirectorAsync(new DirectorCommand(DirectorCommandKind.LockShot, name));
            };
            Grid.SetColumn(card, i % 2); Grid.SetRow(card, i / 2); grid.Children.Add(card);
        }
        body.Children.Add(grid);
        body.Children.Add(InfoBanner("Profile controlled geometry", "Field of view, camera distance and wall avoidance are supplied by the verified game integration."));
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        row.Children.Add(Ui.Button("Close", () => dialog.Close()));
        row.Children.Add(Ui.Button("Automatic direction", () =>
        {
            dialog.Close();
            if (_telemetry is not { Connected: true, Ready: true })
                _ = ShowMessageAsync("Director unavailable", "Launch a supported game before enabling automatic direction.");
            else _ = SendDirectorAsync(new DirectorCommand(DirectorCommandKind.Automatic));
        }, primary: true));
        body.Children.Add(row);
        await dialog.ShowDialog(this);
    }
}
