using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace VRAIDetector.App;

internal static class Ui
{
    public static double Scale { get; set; } = 1;
    public static bool ReduceTransparency { get; set; }
    public static readonly Color Ink = Color.Parse("#192135");
    public static readonly Color Muted = Color.Parse("#626E81");
    public static readonly Color Red = Color.Parse("#C82442");
    public static readonly Color Line = Color.Parse("#D8E1EB");
    public static readonly Color White = Color.Parse("#FFFFFF");
    public static readonly IBrush InkBrush = new SolidColorBrush(Ink);
    public static readonly IBrush MutedBrush = new SolidColorBrush(Muted);
    public static readonly IBrush RedBrush = new SolidColorBrush(Red);
    public static readonly IBrush Surface = new SolidColorBrush(Color.FromArgb(153, 255, 255, 255));
    public static readonly IBrush SurfaceSolid = new SolidColorBrush(White);
    public static readonly IBrush Soft = new SolidColorBrush(Color.FromArgb(153, 229, 237, 243));

    public static TextBlock Text(string value, double size = 13, bool bold = false, IBrush? color = null)
        => new()
        {
            Text = value, FontSize = size * Scale, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
            Foreground = color ?? InkBrush, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };

    public static TextBlock Title(string value) => Text(value, 28, true);
    public static TextBlock Subheading(string value) => Text(value, 17, true);
    public static TextBlock Caption(string value) => Text(value, 12, false, MutedBrush);

    public static Border Card(Control content, Thickness? padding = null, bool solid = false)
        => new()
        {
            Child = content,
            Background = solid || ReduceTransparency ? SurfaceSolid : Surface,
            BorderBrush = new SolidColorBrush(Line),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(19),
            Padding = padding ?? new Thickness(19),
            BoxShadow = new BoxShadows(new BoxShadow { Blur = 23, OffsetY = 7, Color = Color.FromArgb(15, 40, 64, 105) })
        };

    public static StackPanel Stack(double spacing = 12) => new() { Spacing = spacing };

    public static Button Button(string label, Action action, bool primary = false, bool danger = false)
    {
        var button = new Button
        {
            Content = Text(label, 12, true, primary ? new SolidColorBrush(White) : danger ? RedBrush : InkBrush),
            Background = primary ? new SolidColorBrush(Color.Parse("#141B29")) :
                danger ? new SolidColorBrush(Color.FromArgb(ReduceTransparency ? (byte)255 : (byte)153, 255, 229, 235)) : ReduceTransparency ? SurfaceSolid : Surface,
            BorderBrush = new SolidColorBrush(primary ? Color.Parse("#141B29") : danger ? Color.Parse("#EAB6C1") : Line),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(13, 8),
            MinHeight = 36,
            HorizontalAlignment = HorizontalAlignment.Left,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)
        };
        button.Click += (_, _) => action();
        // A disabled button gets the theme's light grey background, so a primary button's white label would vanish.
        // Show the label in grey while it's disabled.
        if (button.Content is TextBlock caption)
        {
            var normal = caption.Foreground;
            button.PropertyChanged += (_, e) =>
            {
                if (e.Property == Avalonia.Input.InputElement.IsEnabledProperty || e.Property == Avalonia.Input.InputElement.IsEffectivelyEnabledProperty)
                    caption.Foreground = button.IsEffectivelyEnabled ? normal : MutedBrush;
            };
        }
        return button;
    }

    public static PillSwitch ToggleSwitch(bool value, string accessibleName)
    {
        var toggle = new PillSwitch(value);
        AutomationProperties.SetName(toggle, accessibleName);
        return toggle;
    }

    public static TextBox Input(string? value, string watermark = "")
        => new()
        {
            Text = value ?? "", Watermark = watermark, MinHeight = 38,
            Background = SurfaceSolid, BorderBrush = new SolidColorBrush(Line),
            CornerRadius = new CornerRadius(10), FontSize = 13 * Scale,
            VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(11, 8)
        };

    /// <summary>Masked text box with the same look as <see cref="Input"/>.</summary>
    public static TextBox SecretInput(string watermark)
    {
        var box = Input("", watermark);
        box.PasswordChar = '•';
        box.RevealPassword = false;
        return box;
    }

    /// <summary>Read-only value shown in the same frame as an input, for settings the app fills in.</summary>
    public static Border ReadOnlyField(string value)
        => new()
        {
            Child = Text(value, 13, false, InkBrush), MinHeight = 38, Padding = new Thickness(11, 8),
            Background = Soft, BorderBrush = new SolidColorBrush(Line), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10)
        };

    public static Border Divider() => new() { Height = 1, Background = new SolidColorBrush(Line), Margin = new Thickness(0, 2) };

    public static Border Pill(string label, bool warning = false)
    {
        var pill = new Border
        {
            CornerRadius = new CornerRadius(14), Padding = new Thickness(9, 4),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        SetPill(pill, label, warning);
        return pill;
    }

    public static void SetPill(Border pill, string label, bool warning)
    {
        pill.Background = warning ? new SolidColorBrush(Color.FromArgb(ReduceTransparency ? (byte)255 : (byte)153, 255, 229, 235)) : Soft;
        pill.Child = Text(label, 11, true, warning ? RedBrush : InkBrush);
    }

    public static Grid Columns(params GridLength[] widths)
    {
        var grid = new Grid();
        foreach (var width in widths) grid.ColumnDefinitions.Add(new ColumnDefinition(width));
        return grid;
    }

    public static void Place(Grid grid, Control control, int column, int row = 0)
    {
        Grid.SetColumn(control, column);
        Grid.SetRow(control, row);
        grid.Children.Add(control);
    }

    public static Control Icon(string name, IBrush? stroke = null, double size = 18)
    {
        var data = name switch
        {
            "studio" => "M4 4 H15 A2 2 0 0 1 17 6 V18 A2 2 0 0 1 15 20 H4 A2 2 0 0 1 2 18 V6 A2 2 0 0 1 4 4 Z M17 10 L22 7 V17 L17 14",
            "library" => "M6 12 H10 M8 10 V14 M15 13 L15.01 13 M18 11 L18.01 11 M17.32 6 H6.68 A4 4 0 0 0 2.71 9.5 L2 15 A3 3 0 0 0 6.3 18.06 L9 16.5 H15 L17.7 18.06 A3 3 0 0 0 22 15 L21.29 9.5 A4 4 0 0 0 17.32 6 Z",
            "director" => "M12 2 A10 10 0 1 1 11.99 2 M14.31 8 L20.05 17.94 M9.69 8 H21.17 M7.38 12 L13.12 2.06 M9.69 16 L3.95 6.06 M14.31 16 H2.83 M16.62 12 L10.88 21.94",
            "audio" => "M2 10 V14 M6 6 V18 M10 3 V21 M14 8 V16 M18 5 V19 M22 10 V14",
            "broadcast" => "M12 13 A1 1 0 1 1 11.99 13 M7 7 A8 8 0 0 0 7 17 M17 7 A8 8 0 0 1 17 17 M4 4 A12 12 0 0 0 4 20 M20 4 A12 12 0 0 1 20 20",
            "sessions" => "M4 11 V4 A2 2 0 0 1 6 2 H18 A2 2 0 0 1 20 4 V20 A2 2 0 0 1 18 22 H6 A2 2 0 0 1 4 20 Z M4 11 H20 M8 2 L4 11 M14 2 L10 11 M20 3 L16 11",
            "health" => "M2 12 L6 12 L9 5 L13 19 L16 10 L18 12 L22 12",
            "settings" => "M4 7 H14 M18 7 H20 M4 17 H6 M10 17 H20 M14 4 V10 M10 14 V20 M17 7 A3 3 0 1 1 16.99 7 M7 17 A3 3 0 1 1 6.99 17",
            "headset" => "M5 7 H19 A3 3 0 0 1 22 10 V14 A3 3 0 0 1 19 17 H15.5 L14 14.8 A2.3 2.3 0 0 0 10 14.8 L8.5 17 H5 A3 3 0 0 1 2 14 V10 A3 3 0 0 1 5 7 M7.5 10.5 H9.5 M14.5 10.5 H16.5",
            "search" => "M11 3 A8 8 0 1 1 10.99 3 M17 17 L22 22",
            "bell" => "M6 9 A6 6 0 0 1 18 9 L18 15 L20 18 L4 18 L6 15 Z M10 21 L14 21",
"profile" => "M12 3 A4 4 0 1 1 11.99 3 M4 21 A8 8 0 0 1 20 21",
            "mic" => "M9 5 A3 3 0 0 1 15 5 L15 12 A3 3 0 0 1 9 12 Z M6 11 A6 6 0 0 0 18 11 M12 17 L12 21 M8 21 L16 21",
            _ => "M4 12 L20 12"
        };
        return new Viewbox
        {
            Width = size, Height = size,
            Child = new Avalonia.Controls.Shapes.Path
            {
                Data = StreamGeometry.Parse(data), Stroke = stroke ?? InkBrush,
                StrokeThickness = 1.75, StrokeLineCap = PenLineCap.Round,
                Width = 24, Height = 24,
                Fill = Brushes.Transparent
            }
        };
    }
}

internal sealed class PillSwitch : Button
{
    private bool _checked;

    public PillSwitch(bool value)
    {
        _checked = value;
        Width = 51; Height = 29; Padding = new Thickness(0);
        Background = Brushes.Transparent; BorderBrush = Brushes.Transparent;
        Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
        Click += (_, _) => IsChecked = !IsChecked;
        Paint();
    }

    public event EventHandler? IsCheckedChanged;

    public bool IsChecked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            Paint();
            IsCheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void Paint()
    {
        AutomationProperties.SetHelpText(this, _checked ? "On" : "Off");
        Content = new Border
        {
            Width = 49, Height = 27, CornerRadius = new CornerRadius(14),
            Background = new SolidColorBrush(_checked ? Color.Parse("#171B24") : Color.Parse("#C5CFDB")),
            Child = new Ellipse
            {
                Width = 21, Height = 21, Fill = Brushes.White, Margin = new Thickness(3),
                HorizontalAlignment = _checked ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
    }
}
