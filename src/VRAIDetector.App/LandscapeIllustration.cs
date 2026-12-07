using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;

namespace VRAIDetector.App;

/// <summary>Decorative vector artwork used only while no game footage is available.</summary>
internal static class LandscapeIllustration
{
    public static Control Create()
    {
        var canvas = new Canvas { Width = 900, Height = 510, Background = Brush("#B7DCE3"), ClipToBounds = true };
        var sun = new Ellipse { Width = 84, Height = 84, Fill = Brush("#FFF1C7") };
        Canvas.SetLeft(sun, 710); Canvas.SetTop(sun, 48); canvas.Children.Add(sun);
        AddPolygon(canvas, "#9CBFBB", (0, 245), (105, 145), (160, 180), (295, 80), (415, 220), (530, 125), (650, 230), (750, 110), (900, 235), (900, 510), (0, 510));
        AddPolygon(canvas, "#7CA9A0", (0, 300), (100, 220), (215, 270), (350, 160), (495, 290), (600, 210), (720, 265), (805, 190), (900, 265), (900, 510), (0, 510));
        AddPolygon(canvas, "#6D9B8C", (0, 370), (130, 285), (260, 330), (390, 230), (530, 335), (665, 275), (760, 330), (900, 290), (900, 510), (0, 510));
        AddPolygon(canvas, "#83AA8C", (0, 430), (190, 355), (315, 400), (470, 310), (610, 375), (760, 315), (900, 385), (900, 510), (0, 510));
        AddPolygon(canvas, "#F5EFC8", (310, 510), (490, 285), (535, 285), (825, 510));
        AddPolygon(canvas, "#677E7B", (330, 510), (500, 286), (525, 286), (805, 510));
        canvas.Children.Add(new Line { StartPoint = new Point(499, 510), EndPoint = new Point(515, 290),
            Stroke = Brush("#EAE4BC"), StrokeThickness = 4, StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 18, 16 } });
        for (var i = 0; i < 7; i++)
        {
            var x = 36 + i * 105;
            var y = 360 + (i % 3) * 35;
            Tree(canvas, x, y, 42 + (i % 3) * 11);
            Tree(canvas, 870 - x / 2, y + 15, 33 + (i % 2) * 12);
        }
        return new Viewbox { Stretch = Stretch.Fill, Child = canvas };
    }

    private static void Tree(Canvas canvas, double x, double y, double size)
    {
        canvas.Children.Add(new Line { StartPoint = new Point(x, y), EndPoint = new Point(x, y + size * .75), Stroke = Brush("#466E65"), StrokeThickness = 3 });
        AddPolygon(canvas, "#3D8073", (x, y - size), (x - size * .32, y + size * .45), (x + size * .32, y + size * .45));
    }

    private static void AddPolygon(Canvas canvas, string color, params (double X, double Y)[] points)
    {
        var shape = new Polygon { Fill = Brush(color), Points = new Avalonia.Collections.AvaloniaList<Point>(points.Select(p => new Point(p.X, p.Y))) };
        canvas.Children.Add(shape);
    }

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
}
