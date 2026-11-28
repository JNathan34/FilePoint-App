using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.ComponentModel;
using System.Windows.Media;

namespace FilePoint.Desktop;

internal sealed class BrowserEntry(string name, string path, bool isDirectory, long length, DateTime modified) : INotifyPropertyChanged
{
    public string Name { get; } = name;
    public string Path { get; } = path;
    public bool IsDirectory { get; } = isDirectory;
    public long Length { get; } = length;
    public DateTime Modified { get; } = modified;
    // WPF accessibility names cells through their row's ToString(). Never
    // format artwork or include mutable presentation state in row identity.
    public override string ToString() => DisplayName;
    private ImageSource? artwork;
    public ImageSource Artwork => artwork ?? BrowserIcons.For(this);
    internal void SetArtwork(ImageSource value) { artwork = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Artwork))); }
    public event PropertyChangedEventHandler? PropertyChanged;
    public string DisplayName => Name;
    public string Kind => IsDirectory ? "File folder" : System.IO.Path.GetExtension(Name).TrimStart('.').ToUpperInvariant() is { Length: > 0 } ext ? ext + " file" : "File";
    public string Size => IsDirectory ? "" : FormatSize(Length);
    public string Date => RelativeDate(Modified);
    public string FullDate => Modified == DateTime.MinValue ? "" : Modified.ToString("f");
    public string IconColor => IsDirectory ? "#EDC878" : System.IO.Path.GetExtension(Name).ToLowerInvariant() switch
    {
        ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".svg" => "#C0A3F5",
        ".pdf" => "#F29199",
        ".xlsx" or ".xls" or ".csv" => "#87CBAA",
        ".zip" or ".7z" or ".rar" or ".gz" => "#E8C381",
        ".mp4" or ".mkv" or ".mp3" or ".wav" => "#ECACCE",
        ".js" or ".ts" or ".cs" or ".py" or ".html" or ".json" => "#8CCCD6",
        _ => "#98BDFA"
    };

    private static string RelativeDate(DateTime modified)
    {
        if (modified == DateTime.MinValue) return "";
        var age = DateTime.Now - modified;
        if (age.TotalMinutes < 1) return "just now";
        if (age.TotalHours < 1) return $"{(int)age.TotalMinutes} minutes ago";
        if (age.TotalDays < 1) return $"{(int)age.TotalHours} hours ago";
        if (age.TotalDays < 2) return "yesterday";
        if (age.TotalDays < 7) return $"{(int)age.TotalDays} days ago";
        if (age.TotalDays < 14) return "last week";
        if (age.TotalDays < 30) return $"{(int)(age.TotalDays / 7)} weeks ago";
        if (age.TotalDays < 60) return "last month";
        if (age.TotalDays < 365) return $"{(int)(age.TotalDays / 30)} months ago";
        return modified.ToString("d MMM yyyy");
    }

    internal static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        int unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return $"{value:0.#} {units[unit]}";
    }
}

internal sealed record CopyProgress(string Name, long Bytes, int Completed);

internal static class BrowserFiles
{
    internal static IEnumerable<BrowserEntry> Enumerate(string path, bool showHidden, CancellationToken cancellation)
    {
        // FileSystemEnumerable uses the directory enumeration's metadata. No FileInfo.Stat
        // or file opens per row, including on remote FilePoint and SMB drives.
        var options = new EnumerationOptions
        {
            AttributesToSkip = showHidden ? 0 : FileAttributes.Hidden | FileAttributes.System,
            IgnoreInaccessible = false, ReturnSpecialDirectories = false
        };
        var entries = new FileSystemEnumerable<BrowserEntry>(path, (ref FileSystemEntry item) =>
            new(item.FileName.ToString(), item.ToFullPath(), item.IsDirectory,
                item.IsDirectory ? 0 : item.Length, item.LastWriteTimeUtc.LocalDateTime), options);
        foreach (var entry in entries)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!showHidden && entry.Name.StartsWith('.')) continue;
            if (entry.Name is ".plexpoint-recycle-bin" or ".plexpoint-history") continue;
            yield return entry;
        }
    }

    internal static string ChildPath(string parent, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || name != name.Trim()
            || name.EndsWith('.') || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
            throw new IOException("Enter a file name without slashes, special characters or trailing dots.");
        string stem = name.Split('.')[0];
        if (new[] { "CON", "PRN", "AUX", "NUL" }.Contains(stem, StringComparer.OrdinalIgnoreCase)
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && stem[3] is >= '0' and <= '9'))
            throw new IOException("That name is reserved by Windows.");
        return System.IO.Path.Combine(parent, name);
    }

    internal static bool Within(string path, string parent)
    {
        string root = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(parent));
        string candidate = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));
        return candidate.Equals(root, StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith(System.IO.Path.EndsInDirectorySeparator(root) ? root : root + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    internal static async Task CopyAsync(IEnumerable<string> sources, string destination,
        IProgress<CopyProgress>? progress, CancellationToken cancellation)
    {
        destination = System.IO.Path.GetFullPath(destination);
        if (!Directory.Exists(destination)) throw new DirectoryNotFoundException("Open a destination folder first.");
        string[] paths = sources.Select(System.IO.Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Validate all top-level items before copying anything. Never merge or overwrite.
        foreach (string source in paths)
        {
            cancellation.ThrowIfCancellationRequested();
            string target = ChildPath(destination, System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(source)));
            if (!targets.Add(target)) throw new IOException("Two selected files have the same name. Copy them separately.");
            if (Within(destination, source)) throw new IOException("A folder cannot be copied into itself.");
            if (File.Exists(target) || Directory.Exists(target)) throw new IOException($"{System.IO.Path.GetFileName(target)} already exists. Rename it or choose another folder.");
            RejectLink(source);
        }
        long bytes = 0;
        int completed = 0;
        var reportClock = System.Diagnostics.Stopwatch.StartNew();
        foreach (string source in paths)
            await CopyItem(source, ChildPath(destination, System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(source))));

        async Task CopyItem(string source, string target)
        {
            cancellation.ThrowIfCancellationRequested();
            RejectLink(source);
            if (Directory.Exists(source))
            {
                if (Directory.Exists(target) || File.Exists(target)) throw new IOException($"{target} already exists.");
                Directory.CreateDirectory(target);
                // Do not follow junctions or symlinks into loops or other drives.
                foreach (string child in Directory.EnumerateFileSystemEntries(source))
                    await CopyItem(child, ChildPath(target, System.IO.Path.GetFileName(child)));
                return;
            }
            // CreateNew prevents both overwrites and a final-name file containing a
            // cancelled download. Completed files survive a later failure in a batch.
            string partial = ChildPath(System.IO.Path.GetDirectoryName(target)!, ".filepoint-" + Guid.NewGuid().ToString("N") + ".partial");
            try
            {
                await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, true))
                await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1024 * 1024, true))
                {
                    byte[] buffer = new byte[1024 * 1024];
                    int count;
                    while ((count = await input.ReadAsync(buffer, cancellation)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, count), cancellation);
                        bytes += count;
                        if (bytes == count || reportClock.ElapsedMilliseconds >= 100)
                        {
                            progress?.Report(new(System.IO.Path.GetFileName(source), bytes, completed));
                            reportClock.Restart();
                        }
                    }
                    await output.FlushAsync(cancellation);
                }
                cancellation.ThrowIfCancellationRequested();
                File.Move(partial, target, false);
                completed++;
                progress?.Report(new(System.IO.Path.GetFileName(source), bytes, completed));
            }
            finally { if (File.Exists(partial)) File.Delete(partial); }
        }
    }

    private static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Copy the contents of linked folders separately. FilePoint does not follow links during transfers.");
    }
}
