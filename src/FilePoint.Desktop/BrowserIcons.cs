using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FilePoint.Desktop;

internal static class BrowserIcons
{
    private static readonly ConcurrentDictionary<string, ImageSource> Cache = new();
    private static readonly Lazy<GlyphTypeface> Typeface = new(() => new GlyphTypeface(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "MaterialSymbolsOutlined.ttf"))));
    private static readonly Lazy<System.Collections.Generic.Dictionary<string, int>> CodePoints = new(() =>
        File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Assets", "MaterialSymbolsOutlined.codepoints"))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(parts => parts.Length == 2)
            .GroupBy(parts => parts[0]).ToDictionary(group => group.Key, group => int.Parse(group.First()[1], NumberStyles.HexNumber)));

    internal static ImageSource Symbol(string name, string color = "#2196F3") => Cache.GetOrAdd(name + color, _ =>
    {
        Geometry geometry;
        if (name == "folder") geometry = Geometry.Parse("M1,4 L9,4 12,7 23,7 23,21 1,21 Z");
        else
        {
            if (!CodePoints.Value.TryGetValue(name, out int point) || !Typeface.Value.CharacterToGlyphMap.TryGetValue(point, out ushort glyph))
                return Symbol("folder", color);
            geometry = Typeface.Value.GetGlyphOutline(glyph, 100, 100);
        }
        Rect bounds = geometry.Bounds;
        double scale = 28 / Math.Max(bounds.Width, bounds.Height);
        var group = new DrawingGroup();
        using (var drawing = group.Open())
        {
            drawing.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 32, 32));
            drawing.PushTransform(new TranslateTransform((32 - bounds.Width * scale) / 2 - bounds.X * scale, (32 - bounds.Height * scale) / 2 - bounds.Y * scale));
            drawing.PushTransform(new ScaleTransform(scale, scale));
            drawing.DrawGeometry((Brush)new BrushConverter().ConvertFromString(color)!, null, geometry);
            drawing.Pop(); drawing.Pop();
        }
        var image = new DrawingImage(group); image.Freeze(); return image;
    });

    internal static ImageSource For(BrowserEntry entry)
    {
        if (entry.IsDirectory) return Symbol("folder");
        string symbol = Path.GetExtension(entry.Name).ToLowerInvariant() switch
        {
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".svg" => "image",
            ".pdf" => "picture_as_pdf",
            ".xlsx" or ".xls" or ".csv" => "table_chart",
            ".zip" or ".7z" or ".rar" or ".gz" => "folder_zip",
            ".mp3" or ".wav" or ".flac" => "audio_file",
            ".mp4" or ".mkv" or ".webm" => "video_file",
            ".js" or ".ts" or ".cs" or ".py" or ".html" or ".json" => "code",
            _ => "description"
        };
        return Symbol(symbol, entry.IconColor);
    }

    internal static ImageSource Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var image = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames
            .OrderBy(frame => Math.Abs(frame.PixelWidth - 48)).First();
        image.Freeze(); return image;
    }
}
