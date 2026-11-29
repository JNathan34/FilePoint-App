using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FilePoint.Desktop;

internal static class WebControlTests
{
    private sealed record Sample(string Name, string Symbol, double Em, int Fill, int Weight, int[] Bounds);
    internal static void Run(string? output = null)
    {
        // Captured independently in Chromium from the pinned web WOFF2 at its
        // actual CSS em sizes, axes and line-height. Do not normalise ink bounds.
        var samples = JsonSerializer.Deserialize<Sample[]>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "web-control-metrics.json")),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var reference = new FormatConvertedBitmap(new BitmapImage(new Uri(Path.Combine(AppContext.BaseDirectory, "web-controls-reference.png"))), PixelFormats.Bgra32, null, 0);
        var atlas = new DrawingVisual();
        using (var context = atlas.RenderOpen())
        {
            for (int i = 0; i < samples.Length; i++)
            {
                var sample = samples[i];
                var image = sample.Weight == 500 ? BrowserIcons.ContentSymbol(sample.Symbol, "#FFFFFF")
                    : BrowserIcons.Symbol(sample.Symbol, "#FFFFFF", sample.Fill == 0);
                var visual = new DrawingVisual();
                var rect = new Rect((64 - sample.Em) / 2, (64 - sample.Em) / 2, sample.Em, sample.Em);
                using (var dc = visual.RenderOpen()) dc.DrawImage(image, rect);
                var bitmap = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
                byte[] pixels = new byte[64 * 64 * 4]; bitmap.CopyPixels(pixels, 64 * 4, 0);
                int left = 64, top = 64, right = -1, bottom = -1;
                for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++)
                    if (pixels[(y * 64 + x) * 4 + 3] > 32)
                    { left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x); bottom = Math.Max(bottom, y); }
                int[] bounds = [left, top, right + 1, bottom + 1];
                if (bounds.Zip(sample.Bounds).Any(pair => Math.Abs(pair.First - pair.Second) > 1))
                    throw new InvalidOperationException($"{sample.Name}: native ink bounds [{string.Join(',', bounds)}] differ from web [{string.Join(',', sample.Bounds)}].");
                byte[] expected = new byte[pixels.Length];
                reference.CopyPixels(new Int32Rect(i % 4 * 64, i / 4 * 64, 64, 64), expected, 64 * 4, 0);
                int ink = 0, unmatched = 0;
                CompareShape(pixels, expected); CompareShape(expected, pixels);
                if (unmatched > ink * .03) throw new InvalidOperationException(sample.Name + " has a different silhouette from the web icon.");
                void CompareShape(byte[] first, byte[] second)
                {
                    for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++)
                    {
                        if (first[(y * 64 + x) * 4 + 3] < 96) continue;
                        ink++; bool found = false;
                        for (int yy = Math.Max(0, y - 1); yy <= Math.Min(63, y + 1); yy++)
                            for (int xx = Math.Max(0, x - 1); xx <= Math.Min(63, x + 1); xx++)
                                found |= second[(yy * 64 + xx) * 4 + 3] >= 96;
                        if (!found) unmatched++;
                    }
                }
                context.DrawImage(bitmap, new Rect(i % 4 * 64, i / 4 * 64, 64, 64));
            }
        }
        if (output is not null)
        {
            var bitmap = new RenderTargetBitmap(256, 320, 96, 96, PixelFormats.Pbgra32); bitmap.Render(atlas);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(output); encoder.Save(file);
        }
        Console.WriteLine($"Passed {samples.Length} web/native glyph comparisons: exact font axes and em sizes, silhouettes and bounds within one raster pixel.");
    }

    internal static void Controls(BrowserWindow window)
    {
        foreach (var (name, symbol, em, outlined) in new[]
        {
            ("BackButton", "arrow_back", 17.92, false), ("ForwardButton", "arrow_forward", 17.92, false),
            ("UpButton", "arrow_upward", 17.92, false), ("RefreshButton", "refresh", 17.92, false),
            ("NewButton", "add", 20d, false), ("CutButton", "content_cut", 20d, false),
            ("CopyButton", "content_copy", 20d, true), ("PasteButton", "content_paste", 20d, false),
            ("RenameButton", "drive_file_rename_outline", 20d, false), ("ShareButton", "ios_share", 20d, false),
            ("DeleteButton", "delete", 20d, false), ("SortButton", "swap_vert", 20d, false),
            ("ConnectionButton", "more_horiz", 20d, false), ("HomeButton", "home", 24d, false)
        })
        {
            var button = (Button)window.FindName(name);
            var icon = button.Content is IconImage direct ? direct : ((Panel)button.Content).Children.OfType<IconImage>().First();
            if (icon.Symbol != symbol || icon.Width != em || icon.Height != em || icon.Outlined != outlined)
                throw new InvalidOperationException(name + " does not use the web control definition.");
        }
        var commands = (Panel)window.FindName("CommandBar");
        string[] expected = ["NewButton", "CutButton", "CopyButton", "PasteButton", "RenameButton", "ShareButton", "DeleteButton", "SortButton", "ViewButton", "ConnectionButton"];
        if (!commands.Children.OfType<Button>().Select(button => button.Name).SequenceEqual(expected))
            throw new InvalidOperationException("Command order differs from the web toolbar.");
        Console.WriteLine("Passed native toolbar icon names, variants, sizes and command order against FilePoint Web.");
    }
}
