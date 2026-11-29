using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FilePoint.Desktop;

internal sealed class FolderIcons
{
    private readonly string assetPath = Path.Combine(AppContext.BaseDirectory, "Assets");
    private readonly Dictionary<string, int> codePoints;
    private readonly string? cachePath;
    private readonly ConcurrentDictionary<string, byte[]> material = new();
    private sealed record CachedIcon(DateTimeOffset Expires, Lazy<byte[]> Bytes);
    private readonly ConcurrentDictionary<string, CachedIcon> remote = new();

    internal FolderIcons(string? cachePath = null)
    {
        this.cachePath = cachePath;
        codePoints = File.ReadLines(Path.Combine(assetPath, "MaterialSymbolsOutlined.codepoints"))
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(parts => parts.Length == 2)
            .GroupBy(parts => parts[0], StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => int.Parse(group.First()[1], NumberStyles.HexNumber));
    }

    internal static string FileName(IconChoice choice)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(choice.Material is { } symbol ? "content-v1\n" + symbol : choice.Url ?? ""));
        return $".filepoint-icon-{Convert.ToHexStringLower(hash.AsSpan(0, 8))}.ico";
    }

    internal static byte[] DesktopIni(IconChoice choice) =>
        [.. Encoding.Unicode.GetPreamble(),
         .. Encoding.Unicode.GetBytes($"[.ShellClassInfo]\r\nIconResource={FileName(choice)},0\r\nIconFile={FileName(choice)}\r\nIconIndex=0\r\n")];

    internal byte[] Load(IconChoice choice, FilePointApi api)
    {
        if (choice.Material is { } name && codePoints.TryGetValue(name, out int codePoint))
            return material.GetOrAdd(name, _ => RenderMaterial(codePoint));

        if (choice.Url is not { } url)
            throw new FileNotFoundException("FilePoint does not recognize this folder icon.");

        // The URL includes the server's icon version. Explorer requests the same
        // icon through many handles; share both the download and conversion.
        if (remote.Count >= 128)
            remote.Clear();
        var now = DateTimeOffset.UtcNow;
        var cached = remote.AddOrUpdate(url, NewIcon, (link, previous) =>
            previous.Expires > now ? previous : NewIcon(link));
        try { return cached.Bytes.Value; }
        catch
        {
            remote.TryRemove(new KeyValuePair<string, CachedIcon>(url, cached));
            throw;
        }

        CachedIcon NewIcon(string link) => new(now.AddHours(24), new Lazy<byte[]>(() => LoadCached(link, api)));
    }

    private byte[] LoadCached(string url, FilePointApi api)
    {
        string? path = cachePath is null ? null : Path.Combine(cachePath,
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url))) + ".ico");
        if (path is not null)
        {
            try
            {
                var file = new FileInfo(path);
                if (file.Exists && file.Length is > 0 and <= 8 * 1024 * 1024
                    && file.LastWriteTimeUtc > DateTime.UtcNow.AddHours(-24))
                {
                    byte[] bytes = File.ReadAllBytes(path);
                    // A damaged cache must never prevent a fresh download.
                    _ = BrowserIcons.Decode(bytes);
                    return bytes;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { }
        }
        byte[] image = LoadRemote(url, api);
        _ = BrowserIcons.Decode(image);
        if (path is not null)
        {
            try
            {
                Directory.CreateDirectory(cachePath!);
                // Bound disk usage; oldest artwork is downloaded again when needed.
                var files = new DirectoryInfo(cachePath!).GetFiles("*.ico").OrderByDescending(file => file.LastWriteTimeUtc).ToArray();
                long total = image.Length;
                for (int index = 0; index < files.Length; index++)
                {
                    total += files[index].Length;
                    if (index >= 255 || total > 32 * 1024 * 1024) files[index].Delete();
                }
                string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try { File.WriteAllBytes(temporary, image); File.Move(temporary, path, true); }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return image;
    }

    private byte[] LoadRemote(string url, FilePointApi api)
    {
        var image = api.GetIcon(url);
        if (image.AsSpan().StartsWith(new byte[] { 0, 0, 1, 0 }))
            return image;

        using var data = new MemoryStream(image);
        var frame = BitmapDecoder.Create(data, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        if (frame.PixelWidth > 2048 || frame.PixelHeight > 2048)
            throw new InvalidDataException("The folder icon dimensions are too large.");
        return WriteIcon(size => Render(size, drawing =>
        {
            double scale = size / (double)Math.Max(frame.PixelWidth, frame.PixelHeight);
            double width = frame.PixelWidth * scale, height = frame.PixelHeight * scale;
            drawing.DrawImage(frame, new Rect((size - width) / 2, (size - height) / 2, width, height));
        }));
    }

    private byte[] RenderMaterial(int codePoint)
    {
        var typeface = new GlyphTypeface(new Uri(Path.Combine(assetPath, "MaterialSymbolsFilled.ttf")));
        if (!typeface.CharacterToGlyphMap.TryGetValue(codePoint, out ushort glyph))
            throw new FileNotFoundException("The bundled font does not contain this symbol.");

        return WriteIcon(size => Render(size, drawing =>
        {
            var geometry = typeface.GetGlyphOutline(glyph, 100, 100);
            Rect bounds = geometry.Bounds;
            double scale = size * .82 / Math.Max(bounds.Width, bounds.Height);
            drawing.PushTransform(new TranslateTransform((size - bounds.Width * scale) / 2 - bounds.X * scale,
                (size - bounds.Height * scale) / 2 - bounds.Y * scale));
            drawing.PushTransform(new ScaleTransform(scale, scale));
            drawing.DrawGeometry(new SolidColorBrush(Color.FromRgb(33, 150, 243)), null, geometry);
            drawing.Pop();
            drawing.Pop();
        }));
    }

    private static byte[] Render(int size, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
            draw(drawing);
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static byte[] WriteIcon(Func<int, byte[]> makeImage)
    {
        int[] sizes = [16, 32, 48, 256];
        byte[][] images = sizes.Select(makeImage).ToArray();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)sizes.Length);
        int offset = 6 + sizes.Length * 16;
        for (int index = 0; index < sizes.Length; index++)
        {
            writer.Write(unchecked((byte)sizes[index]));
            writer.Write(unchecked((byte)sizes[index]));
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(images[index].Length);
            writer.Write(offset);
            offset += images[index].Length;
        }
        foreach (var image in images)
            writer.Write(image);
        return stream.ToArray();
    }
}
