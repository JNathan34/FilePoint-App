using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FilePoint.Desktop;

internal sealed record FileIconSpec(string? Material, string? Color, string? Asset, string? Fallback, bool DocumentBadge, string? Accent);
internal sealed record IconAsset(string Name, string Url, string Sha256);
internal sealed record IconManifestFile(Dictionary<string, FileIconSpec> Extensions, Dictionary<string, FileIconSpec> Names, IconAsset[] Assets);

internal static class BrowserIcons
{
    private static readonly ConcurrentDictionary<string, ImageSource> Cache = new();
    private static readonly ConcurrentDictionary<ImageSource, bool> ContentSymbols = new();
    private static readonly string AssetsPath = Path.Combine(AppContext.BaseDirectory, "Assets");
    private static readonly Lazy<GlyphTypeface> ContentTypeface = new(() => new GlyphTypeface(new Uri(Path.Combine(AssetsPath, "MaterialSymbolsFilled.ttf"))));
    private static readonly Lazy<GlyphTypeface> ToolbarTypeface = new(() => new GlyphTypeface(new Uri(Path.Combine(AssetsPath, "MaterialToolbarFilled.ttf"))));
    private static readonly Lazy<GlyphTypeface> ToolbarOutlineTypeface = new(() => new GlyphTypeface(new Uri(Path.Combine(AssetsPath, "MaterialToolbarOutlined.ttf"))));
    private static readonly Lazy<Dictionary<string, Dictionary<string, ushort>>> WebGlyphs = new(() =>
        JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, ushort>>>(File.ReadAllText(Path.Combine(AssetsPath, "Web-symbols.json")))!);
    private static readonly Lazy<IconManifestFile> Manifest = new(() =>
    {
        try { return JsonSerializer.Deserialize<IconManifestFile>(File.ReadAllText(Path.Combine(AssetsPath, "Icon-manifest.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? new([], [], []); }
        catch (Exception error) when (error is IOException or JsonException) { return new([], [], []); }
    });
    internal static IconManifestFile FileTypes => Manifest.Value;

    // The web uses FILL=1, weight 400 for controls, except outlined Copy.
    internal static ImageSource Symbol(string name, string color = "#2196F3", bool outlined = false) => RenderSymbol(name, color, false, outlined);
    internal static ImageSource ContentSymbol(string name, string color = "#2196F3")
    {
        var image = RenderSymbol(name, color, true); ContentSymbols.TryAdd(image, true); return image;
    }

    internal static ImageSource FitSymbol(ImageSource source, double slot, double em)
    {
        if (!ContentSymbols.ContainsKey(source)) return source;
        return Draw(slot, drawing =>
        {
            drawing.PushClip(new RectangleGeometry(new Rect(0, 0, slot, slot)));
            drawing.DrawImage(source, new Rect((slot - em) / 2, (slot - em) / 2, em, em));
            drawing.Pop();
        });
    }
    private static ImageSource RenderSymbol(string name, string color, bool content, bool outlined = false) => Cache.GetOrAdd("symbol:" + content + outlined + name + color, _ =>
    {
        var typeface = content ? ContentTypeface.Value : outlined ? ToolbarOutlineTypeface.Value : ToolbarTypeface.Value;
        var glyphs = WebGlyphs.Value[content ? "content" : outlined ? "outlined" : "filled"];
        if (!glyphs.TryGetValue(name, out ushort glyph)) glyph = glyphs["help_outline"];
        const double em = 32;
        var geometry = typeface.GetGlyphOutline(glyph, em, em);
        Rect bounds = geometry.Bounds;
        if (bounds.IsEmpty || bounds.Width == 0 || bounds.Height == 0) return PlainDocument();
        return Draw(32, drawing =>
        {
            // CSS line-height:1 centres the font's em box, not each glyph's ink.
            // Retain the real advance/baseline so arrows, dots, folders and people
            // keep exactly the proportions of the web font.
            double baseline = em * (typeface.Baseline - (typeface.Height - 1) / 2);
            drawing.PushTransform(new TranslateTransform((em - typeface.AdvanceWidths[glyph] * em) / 2, baseline));
            drawing.DrawGeometry(Brush(color), null, geometry);
            drawing.Pop();
        });
    });

    // Place images fill the web preview box; do not add a second layer of padding.
    internal static ImageSource Place(string name) => name switch
    {
        "computer" or "phone" or "camera" or "printer" or "device" => PlaceAsset("Icon-device-" + name + ".ico"),
        "network_drive" or "dns" or "optical_drive" or "hard_drive" => PlaceAsset("Place-drive.ico"),
        "article" => PlaceAsset("Place-documents.ico"),
        "download" => PlaceAsset("Place-downloads.ico"),
        "image" => PlaceAsset("Place-gallery.ico"),
        "backup" => PlaceAsset("Place-backup.ico"),
        "usb" => PlaceAsset("Icon-device-usb.ico"),
        "video" => PlaceAsset("Place-media.ico"),
        _ => ContentSymbol(name)
    };

    private static ImageSource PlaceAsset(string name) => Cache.GetOrAdd("place:" + name, _ => ReadAsset(name));

    internal static string DriveSymbol(DriveType type) => type switch
    { DriveType.Network => "network_drive", DriveType.Removable => "usb", DriveType.CDRom => "optical_drive", _ => "hard_drive" };

    internal static FileIconSpec? SpecFor(string rawName)
    {
        string name = Path.GetFileName(rawName).ToLowerInvariant();
        if (Manifest.Value.Names.TryGetValue(name, out var exact)) return exact;
        string? special = name.StartsWith("dockerfile.", StringComparison.Ordinal)
            || Regex.IsMatch(name, @"^(docker-compose|compose)(\..+)?\.ya?ml$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking) ? "dockerfile"
            : name.StartsWith(".env.", StringComparison.Ordinal) ? ".env"
            : name.EndsWith(".gradle.kts", StringComparison.Ordinal) ? "build.gradle.kts" : null;
        if (special is not null && Manifest.Value.Names.TryGetValue(special, out var pattern)) return pattern;
        return Manifest.Value.Extensions.GetValueOrDefault(Path.GetExtension(name).TrimStart('.'));
    }

    internal static ImageSource For(BrowserEntry entry)
    {
        if (entry.IsDirectory) return Folder(entry.Path);
        var spec = SpecFor(entry.Name);
        if (spec?.Asset is { } asset)
        {
            if (spec.DocumentBadge) return Cache.GetOrAdd("office:" + asset, _ => OfficeDocument(asset, spec.Accent ?? "#185ABD"));
            return AssetImage(asset, 34, spec.Fallback ?? "description");
        }
        if (spec?.Material is { } material) return ContentSymbol(material, string.IsNullOrWhiteSpace(spec.Color) ? "#2196F3" : spec.Color);
        string ext = Path.GetExtension(entry.Name).ToLowerInvariant();
        return ext switch
        {
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp" or ".avif" or ".heic" or ".ico" => ContentSymbol("image", "#68BBE8"),
            ".mp3" or ".wav" or ".flac" or ".ogg" or ".m4a" => ContentSymbol("audio_file", "#CA8FEF"),
            ".mp4" or ".mkv" or ".webm" or ".avi" or ".mov" or ".wmv" => ContentSymbol("video_file", "#A88BED"),
            _ => ContentSymbol("description")
        };
    }

    private static readonly (string Path, string Symbol)[] KnownFolders =
    [
        (Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "article"),
        (Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "image"),
        (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"), "download")
    ];

    internal static ImageSource Folder(string address)
    {
        if (Path.IsPathRooted(address))
        {
            string path = Path.TrimEndingDirectorySeparator(address);
            foreach (var (folder, symbol) in KnownFolders)
                if (path.Equals(Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase)) return Place(symbol);
        }
        return Place("folder");
    }

    private static ImageSource AssetImage(string name, double size, string fallback = "description") => Cache.GetOrAdd("asset:" + name + size, _ =>
    {
        try
        {
            var image = ReadAsset(name);
            return Draw(48, d => d.DrawImage(image, new Rect((48 - size) / 2, (48 - size) / 2, size, size)));
        }
        catch (Exception error) when (error is IOException or NotSupportedException or ArgumentException)
        { return Symbol(fallback, "#AAB5BB"); }
    });

    private static ImageSource OfficeDocument(string asset, string accent)
    {
        ImageSource badge;
        try { badge = ReadAsset(asset); }
        catch (Exception error) when (error is IOException or NotSupportedException or ArgumentException) { return Symbol("description", accent); }
        Color tint = ((SolidColorBrush)Brush(accent)).Color;
        return Draw(48, d =>
        {
            d.PushTransform(new TranslateTransform(2, 2)); d.PushTransform(new ScaleTransform(.9, .9));
            d.DrawRoundedRectangle(new LinearGradientBrush(Colors.White, Color.FromRgb(235, 240, 245), 90), new Pen(Brush("#8C99A5"), .8), new Rect(14, 1, 31, 36), 3, 3);
            d.DrawRoundedRectangle(new LinearGradientBrush(Mix(tint, Colors.White, .4), tint, 90), null, new Rect(21, 9, 19, 17), 2, 2);
            d.DrawRoundedRectangle(Brush(accent), null, new Rect(31, 24, 10, 9), 1, 1);
            d.DrawImage(badge, new Rect(1, 23, 24, 24));
            d.Pop(); d.Pop();
        });
    }

    private static ImageSource PlainDocument() => Draw(48, d =>
    {
        d.DrawGeometry(new LinearGradientBrush(Colors.White, Color.FromRgb(217, 228, 237), 90), new Pen(Brush("#8294A4"), .8), Geometry.Parse("M11,4 L30,4 39,13 39,44 11,44 Z"));
        d.DrawGeometry(Brush("#BDC9D2"), null, Geometry.Parse("M30,4 L30,13 39,13 Z"));
        for (int line = 0; line < 3; line++) d.DrawRoundedRectangle(Brush("#8397A8"), null, new Rect(17, 22 + line * 5, line == 2 ? 10 : 16, 2), 1, 1);
    });

    private static DrawingImage Draw(double size, Action<DrawingContext> draw)
    {
        var group = new DrawingGroup();
        using (var context = group.Open()) { context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, size, size)); draw(context); }
        var image = new DrawingImage(group); image.Freeze(); return image;
    }
    private static Brush Brush(string color) => (Brush)new BrushConverter().ConvertFromString(color)!;
    private static Color Mix(Color first, Color second, double amount) => Color.FromRgb((byte)(first.R * (1 - amount) + second.R * amount), (byte)(first.G * (1 - amount) + second.G * amount), (byte)(first.B * (1 - amount) + second.B * amount));
    private static ImageSource ReadAsset(string name)
    {
        if (Path.GetFileName(name) != name) throw new IOException("Invalid bundled icon name.");
        return Decode(File.ReadAllBytes(Path.Combine(AssetsPath, name)));
    }
    internal static ImageSource Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var image = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames.OrderByDescending(frame => frame.PixelWidth).First();
        image.Freeze(); return image;
    }
}
