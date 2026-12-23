using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class Brand
{
    const string Pink="#ffb1d4", Lilac="#c7adff", Ink="#201b2b";
    // Fit the painted cat to a square shell icon without changing the header logo.
    internal static BitmapSource IconImage(int size)
    {
        var logo = Cat();
        logo.Width = 56;
        logo.Height = 52;
        logo.Measure(new Size(56, 52));
        logo.Arrange(new Rect(0, 0, 56, 52));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var brush = new VisualBrush(logo) {
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(2.5, -2, 52, 52), Stretch = Stretch.Fill
            };
            dc.DrawRectangle(brush, null, new Rect(0, 0, size, size));
        }
        var image = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        return image;
    }

    internal static Viewbox Cat()
    {
        var canvas = new Canvas { Width = 56, Height = 52 };
        Action<string, string> layer = (shape, color) => canvas.Children.Add( new System.Windows.Shapes.Path { Data = Geometry.Parse(shape), Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)) });
        layer("M6 29 C3 0 51 -9 50 29 L46 29 C48 -2 8 2 10 29Z", Lilac);
        layer("M10 26 L11 11 Q12 7 16 10 L24 16 Q28 15 32 16 L40 10 Q44 7 45 12 L46 27 C54 53 2 53 10 26Z", Pink);
        layer("M14 20 L14 13 21 18Z M35 18 L42 13 42 20Z", "#d275aa");
        layer("M17 28 A2 2 0 1 1 21 28 A2 2 0 1 1 17 28 M35 28 A2 2 0 1 1 39 28 A2 2 0 1 1 35 28", Ink);
        layer("M14 34 Q17 30 21 34 Q18 37 14 34 M35 34 Q39 30 42 34 Q39 37 35 34", "#f17da7");
        canvas.Children.Add( new System.Windows.Shapes.Path { Data = Geometry.Parse("M24 32 Q25 36 28 33 Q31 36 32 32"), Stroke = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Ink)), StrokeThickness = 1.7 });
        layer("M3 27 Q3 24 7 24 L10 24 Q13 24 13 27 L13 37 Q13 40 9 40 L7 40 Q3 40 3 36Z M43 27 Q43 24 47 24 L49 24 Q53 24 53 27 L53 36 Q53 40 49 40 L47 40 Q43 40 43 37Z", Lilac);
        layer("M48 1 L50 5 L54 7 L50 9 L48 13 L46 9 L42 7 L46 5Z", "#ffdf93");
        return new Viewbox { Child = canvas, Width = 48, Height = 46 };
    }
}
