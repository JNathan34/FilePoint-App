using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FilePoint.Desktop;

internal static class IconTests
{
    internal static void Run(string? output)
    {
        int checks = 0;
        foreach (var asset in BrowserIcons.FileTypes.Assets)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Assets", asset.Name);
            Require(File.Exists(path) && Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path))) == asset.Sha256, "Bundled artwork matches its source manifest: " + asset.Name);
            Require(BrowserIcons.Decode(File.ReadAllBytes(path)) is { IsFrozen: true }, "Bundled artwork decodes: " + asset.Name);
        }
        Require(BrowserIcons.FileTypes.Extensions.Count >= 150, "Web extension mapping is bundled");
        Require(BrowserIcons.SpecFor("package.json")?.Asset?.Contains("nodejs", StringComparison.Ordinal) == true, "Special filenames take precedence over generic JSON");
        Require(BrowserIcons.SpecFor("Dockerfile.production")?.Asset?.Contains("docker", StringComparison.Ordinal) == true, "Dockerfile pattern");
        Require(BrowserIcons.SpecFor("compose.custom.yaml")?.Asset?.Contains("docker", StringComparison.Ordinal) == true, "Compose pattern");
        Require(BrowserIcons.SpecFor(".env.production")?.Material == "tune", "Environment file pattern");
        Require(BrowserIcons.SpecFor("REPORT.DOCX")?.DocumentBadge == true, "Case-insensitive Office document recognition");
        Require(BrowserIcons.SpecFor("private.key")?.Material == "slideshow" && BrowserIcons.SpecFor("Talk.key")?.Material == "slideshow", "KEY files follow the web mapping");

        string fixture = Path.Combine(AppContext.BaseDirectory, "web-icon-samples.json");
        foreach (var sample in System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, FileIconSpec>>(File.ReadAllText(fixture), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!)
        {
            var actual = BrowserIcons.SpecFor(sample.Key);
            Require(actual == sample.Value, "ZIP sample matches FilePoint Web: " + sample.Key);
        }
        Require(ReferenceEquals(BrowserIcons.Place("folder"), BrowserIcons.ContentSymbol("folder")), "Folders use the shared web content symbol");
        using (var policy = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "Content-icons.json"))))
        {
            var root = policy.RootElement;
            Require(root.GetProperty("axes").GetProperty("FILL").GetInt32() == 1 && root.GetProperty("axes").GetProperty("wght").GetInt32() == 500,
                "Content icons use the web filled, 500-weight variant");
            Require(Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", root.GetProperty("font").GetString()!)))) == root.GetProperty("sha256").GetString(),
                "Content font matches the shared Desktop/Lite manifest");
        }
        var filled = new DrawingVisual();
        using (var drawing = filled.RenderOpen()) drawing.DrawImage(BrowserIcons.Place("folder"), new Rect(0, 0, 32, 32));
        var folderBitmap = new RenderTargetBitmap(32, 32, 96, 96, PixelFormats.Pbgra32); folderBitmap.Render(filled);
        byte[] centre = new byte[4]; folderBitmap.CopyPixels(new Int32Rect(16, 18, 1, 1), centre, 4, 0);
        Require(centre[3] > 200, "The default folder has a filled body rather than a hollow outline");
        var samples = new List<(string Name, ImageSource Image)>();
        foreach (string symbol in new[] { "arrow_back", "arrow_forward", "arrow_upward", "refresh", "search", "add", "close", "content_copy", "content_paste", "drive_file_rename_outline", "upload", "delete", "sort", "view_list", "more_horiz", "home", "edit", "create_new_folder" })
            samples.Add((symbol.Replace('_', ' '), BrowserIcons.Symbol(symbol, "#D3DFE8")));
        foreach (string place in new[] { "folder", "article", "download", "image", "person", "hard_drive", "network_drive", "usb", "computer", "phone", "camera", "cloud" })
            samples.Add((place.Replace('_', ' '), BrowserIcons.Place(place)));
        foreach (string name in new[] { "Report.docx", "Budget.xlsx", "Slides.pptx", "Notes.one", "Database.accdb", "Handbook.pdf", "Readme.md", "Notes.txt", "App.py", "App.js", "App.ts", "Page.html", "Style.css", "View.tsx", "Program.cs", "Dockerfile", "package.json", "Settings.json", "Config.yaml", "Archive.zip", "Photo.jpg", "Movie.mp4", "Song.flac", "Setup.exe", "private.key", "Unknown.xyz" })
        {
            var entry = new BrowserEntry(name, "C:\\" + name, false, 1, DateTime.Now);
            var image = BrowserIcons.For(entry);
            Require(ReferenceEquals(image, BrowserIcons.For(entry)), "File icons reuse cached images: " + name);
            samples.Add((name, image));
        }
        foreach (var sample in samples)
        {
            Require(sample.Image.IsFrozen && sample.Image.Width > 0 && sample.Image.Height > 0, "Icon is reusable: " + sample.Name);
            foreach (int size in new[] { 16, 24, 32 })
            {
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen()) context.DrawImage(sample.Image, new Rect(0, 0, size, size));
                var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
                byte[] pixels = new byte[size * size * 4]; bitmap.CopyPixels(pixels, size * 4, 0);
                int count = 0; bool edge = false;
                for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
                    if (pixels[(y * size + x) * 4 + 3] > 32) { count++; if (x == 0 || y == 0 || x == size - 1 || y == size - 1) edge = true; }
                Require(count > 4 && !edge, $"Icon has visible artwork with clear bounds at {size}px: {sample.Name}");
            }
        }
        Require(BrowserIcons.Symbol("not_a_real_symbol").IsFrozen, "Unknown symbol fallback");
        if (output is not null)
        {
            const int columns = 7, cellWidth = 150, cellHeight = 88;
            int width = columns * cellWidth, height = 54 + (int)Math.Ceiling(samples.Count / (double)columns) * cellHeight;
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                context.DrawRectangle(new SolidColorBrush(Color.FromRgb(24, 35, 44)), null, new Rect(0, 0, width, height));
                Text(context, "FilePoint icons · 16 / 24 / 32 px", 18, 16, 18, Brushes.White);
                for (int index = 0; index < samples.Count; index++)
                {
                    int x = index % columns * cellWidth, y = 54 + index / columns * cellHeight;
                    context.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(45, 60, 71)), 1), new Point(x + 10, y), new Point(x + cellWidth - 10, y));
                    context.DrawImage(samples[index].Image, new Rect(x + 16, y + 18, 16, 16));
                    context.DrawImage(samples[index].Image, new Rect(x + 49, y + 14, 24, 24));
                    context.DrawImage(samples[index].Image, new Rect(x + 90, y + 10, 32, 32));
                    Text(context, samples[index].Name, x + 12, y + 54, 11, new SolidColorBrush(Color.FromRgb(189, 206, 219)));
                }
            }
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(output); encoder.Save(file);
        }
        Console.WriteLine($"Passed {checks} icon asset, recognition, cache and rendered-bound checks.");
        void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); checks++; }
    }
    private static void Text(DrawingContext context, string text, double x, double y, double size, Brush brush) => context.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, brush, 1), new Point(x, y));
}
