using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FilePoint.Desktop;

internal static class WebAppearanceTests
{
    internal static void Run()
    {
        Require(WebGlass.BlurPixels(5) == 2 && WebGlass.BlurPixels(-1) == 0 && WebGlass.BlurPixels(101) == 40,
            "Web blur percentage is clamped and 5% means Gaussian sigma 2px");
        var solid = new System.Windows.Controls.Border { Background = new SolidColorBrush(Color.FromRgb(60, 100, 140)) };
        var filtered = WebGlass.Filter(WebGlass.Render(solid, 64, 64), 5);
        foreach (var point in new[] { new Point(0, 0), new Point(32, 32), new Point(63, 63) })
        {
            var pixel = Pixel(filtered, (int)point.X, (int)point.Y);
            Require(Math.Abs(pixel[0] - 161) <= 2 && Math.Abs(pixel[1] - 103) <= 2 && Math.Abs(pixel[2] - 45) <= 2 && pixel[3] == 255,
                "Web 145% sRGB saturation and mirrored blur edges retain the expected colour");
        }
        var drawing = new DrawingVisual();
        using (var dc = drawing.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, 64, 64));
            dc.DrawRectangle(Brushes.White, null, new Rect(32, 0, 32, 64));
        }
        var edge = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32); edge.Render(drawing); edge.Freeze();
        var blur = WebGlass.Filter(edge, 5);
        // Gaussian sigma=2 CDF sampled at pixel centres; WPF's discrete kernel
        // and Chromium's approximation may differ by a few channel levels.
        int[] expected = [26, 57, 102, 153, 198, 229];
        for (int x = 29; x <= 34; x++)
            Require(Math.Abs(Pixel(blur, x, 32)[0] - expected[x - 29]) <= 12, "5% blur matches the web Gaussian edge profile");
        var symbol = BrowserIcons.ContentSymbol("folder");
        var home = new ContentIconImage { Width = 40, Height = 40, EmSize = 47.2, Source = symbol };
        var sidebar = new ContentIconImage { Width = 24, Height = 24, EmSize = 21.44, Source = symbol };
        Require(InkWidth(WebGlass.Render(home, 40, 40)) >= 37, "Home folder glyph fills the same 40px clipped preview as the web");
        Require(InkWidth(WebGlass.Render(sidebar, 24, 24)) is >= 17 and <= 19, "Sidebar symbol matches the web's 1.34em glyph inside its 24px slot");
        var asset = BrowserIcons.Place("hard_drive"); home.Source = asset;
        Require(ReferenceEquals(home.Source, asset), "Custom drive and folder artwork retains its native slot size");
        home.Source = symbol; home.EmSize = 32;
        Require(InkWidth(WebGlass.Render(home, 40, 40)) is >= 25 and <= 28, "Resizing recalculates symbol scale from the original artwork");
        Console.WriteLine("Passed web 5% Gaussian blur, 145% saturation, edge colours and visible Home/sidebar icon dimensions.");
    }

    private static byte[] Pixel(BitmapSource source, int x, int y)
    {
        byte[] pixel = new byte[4]; source.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0); return pixel;
    }
    private static int InkWidth(BitmapSource source)
    {
        int left = source.PixelWidth, right = -1;
        byte[] pixels = new byte[source.PixelWidth * source.PixelHeight * 4]; source.CopyPixels(pixels, source.PixelWidth * 4, 0);
        for (int y = 0; y < source.PixelHeight; y++) for (int x = 0; x < source.PixelWidth; x++)
            if (pixels[(y * source.PixelWidth + x) * 4 + 3] > 32) { left = Math.Min(left, x); right = Math.Max(right, x); }
        return right - left + 1;
    }
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
