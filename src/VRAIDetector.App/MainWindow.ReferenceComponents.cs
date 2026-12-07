using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private Control Tabs(string[] names, string selected, Action<string> select)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        foreach (var name in names)
        {
            var button = new Button
            {
                Content = Ui.Text(name, 12, name == selected, name == selected ? Ui.InkBrush : Ui.MutedBrush),
                Background = name == selected ? Ui.SurfaceSolid : Brushes.Transparent,
                BorderBrush = Brushes.Transparent, BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(9), Padding = new Thickness(13, 8), MinHeight = 34
            };
            button.Click += (_, _) => select(name);
            row.Children.Add(button);
        }
        return new ScrollViewer
        {
            Content = row,
            Margin = new Thickness(0, 15),
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
        };
    }

    private Control InfoBanner(string title, string message, Action? action = null, string actionLabel = "")
    {
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        var copy = Ui.Stack(4);
        copy.Children.Add(Ui.Text("◉  " + title, 12, true, new SolidColorBrush(Color.Parse("#496A98"))));
        copy.Children.Add(Ui.Caption(message));
        Ui.Place(content, copy, 0);
        if (action is not null) Ui.Place(content, Ui.Button(actionLabel, action), 1);
        return new Border
        {
            Child = content, Background = new SolidColorBrush(Color.FromArgb(Ui.ReduceTransparency ? (byte)255 : (byte)153, 227, 239, 247)),
            CornerRadius = new CornerRadius(15), Padding = new Thickness(16)
        };
    }

    private Control TwoCards(Control first, Control second)
    {
        if (_compact)
        {
            var stack = Ui.Stack(12); stack.Children.Add(first); stack.Children.Add(second); return stack;
        }
        var grid = Ui.Columns(new GridLength(1, GridUnitType.Star), new GridLength(1, GridUnitType.Star));
        grid.ColumnSpacing = 14;
        Ui.Place(grid, first, 0); Ui.Place(grid, second, 1);
        return grid;
    }
}
