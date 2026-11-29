using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FilePoint.Desktop;

// Local and server paths use different schemes; server paths never pass to the
// Windows shell or filesystem APIs. The server enforces account scope and writes.
internal sealed record BrowserLocation(string? Local, string? Source = null, string RemotePath = "/")
{
    internal static BrowserLocation DesktopHome => new("desktop://home");
    internal bool IsDashboard => Local == "desktop://home";
    internal bool IsLocal => Local is not null && !IsDashboard;
    internal bool IsServerHome => Local is null && Source is null;
    internal string Address => Local ?? "filepoint:///" + (Source is null ? "" : Uri.EscapeDataString(Source) + "/" + string.Join('/', RemotePath.Trim('/').Split('/').Select(Uri.EscapeDataString)));
    internal string Name => IsDashboard ? "Home" : Local is not null ? Path.GetFileName(Path.TrimEndingDirectorySeparator(Local)) is { Length: > 0 } name ? name : Local
        : Source is null ? "FilePoint server" : RemotePath.Trim('/') is { Length: > 0 } value ? value.Split('/')[^1] : Source;
    internal BrowserLocation? Parent => IsDashboard ? null : Local is not null ? Directory.GetParent(Local) is { } parent ? new(parent.FullName) : null
        : Source is null ? null : RemotePath.Trim('/') is { Length: > 0 } value ? new(null, Source, "/" + string.Join('/', value.Split('/').SkipLast(1))) : new(Local: null);
    internal BrowserLocation Child(string name)
    {
        if (IsDashboard) throw new IOException("Open a folder or drive first.");
        // Apply the same filename rules on both sides. Never allow child traversal.
        BrowserFiles.ChildPath("C:\\", name);
        return IsLocal ? new(BrowserFiles.ChildPath(Local!, name)) : IsServerHome ? new(null, name) : new(null, Source, RemotePath.TrimEnd('/') + "/" + name);
    }
    internal static BrowserLocation Parse(string address)
    {
        if (address.Equals("desktop://home", StringComparison.OrdinalIgnoreCase)) return DesktopHome;
        if (!address.StartsWith("filepoint:", StringComparison.OrdinalIgnoreCase))
            return new(Path.GetFullPath(Environment.ExpandEnvironmentVariables(address)));
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != "filepoint" || uri.Host.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new IOException("Use a local path or a filepoint:///source/folder address.");
        string[] segments = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.UnescapeDataString).ToArray();
        foreach (string segment in segments) BrowserFiles.ChildPath("C:\\", segment);
        return segments.Length == 0 ? new(Local: null) : new(null, segments[0], "/" + string.Join('/', segments.Skip(1)));
    }
}

internal sealed class BrowserStorage : IDisposable
{
    private readonly string iconCacheRoot;
    internal BrowserStorage(string? iconCacheRoot = null) => this.iconCacheRoot = iconCacheRoot
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FilePoint Desktop", "Icon cache");
    private FilePointApi? api;
    private FolderIcons? folderIcons;
    internal Account? Account { get; private set; }
    internal string? Server { get; private set; }
    internal string? AccountIdentity { get; private set; }
    internal bool Connected => api is not null;
    internal Uri WebLink(BrowserLocation location) => !location.IsLocal && !location.IsDashboard
        ? new Uri(Api.ServerAddress, "files/" + Uri.EscapeDataString(location.Source ?? "Home") + "/" + string.Join('/', location.RemotePath.Trim('/').Split('/').Select(Uri.EscapeDataString)))
        : throw new IOException("Choose a server item to copy a FilePoint link.");
    internal SavedConnection RenewSavedConnection(SavedConnection connection) => Api.RenewSavedConnection(connection);

    internal void Disconnect()
    {
        api?.Dispose(); api = null; folderIcons = null; Account = null; Server = null; AccountIdentity = null;
    }

    internal void Connect(FilePointApi connectedApi, Account account, string server)
    {
        api?.Dispose();
        api = connectedApi;
        string identity = connectedApi.ServerAddress.AbsoluteUri + "\n" + account.Username + "\n"
            + System.Text.Json.JsonSerializer.Serialize(account.Scopes);
        string cacheKey = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(identity)));
        AccountIdentity = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(connectedApi.ServerAddress.AbsoluteUri + "\n" + account.Username)));
        folderIcons = new FolderIcons(Path.Combine(iconCacheRoot, cacheKey));
        Account = account;
        Server = server;
    }

    internal Dictionary<string, StorageVolume> HomeVolumes()
    {
        try { return Api.GetIcons("Home", "").Storage ?? []; }
        // Capacity is optional: scoped accounts may not have access to Home.
        catch (Exception error) when (error is System.Net.Http.HttpRequestException or IOException or System.Text.Json.JsonException)
        { return []; }
    }

    private FilePointApi Api => api ?? throw new IOException("Connect to your FilePoint server first. Local files are available offline.");

    internal IEnumerable<BrowserEntry> Enumerate(BrowserLocation location, bool hidden, CancellationToken cancellation)
    {
        if (location.IsDashboard) throw new IOException("Open a folder or drive first.");
        if (location.IsLocal)
        {
            foreach (var entry in BrowserFiles.Enumerate(location.Local!, hidden, cancellation)) yield return entry;
            yield break;
        }
        _ = Api;
        if (location.IsServerHome)
        {
            foreach (var scope in Account!.Scopes)
                yield return new(scope.Name, location.Child(scope.Name).Address, true, 0, DateTime.MinValue);
            yield break;
        }
        var listing = Api.List(location.Source!, location.RemotePath);
        foreach (var pair in (listing.Folders ?? []).Select(item => (item, true)).Concat((listing.Files ?? []).Select(item => (item, false))))
        {
            cancellation.ThrowIfCancellationRequested();
            var (item, directory) = pair;
            if (item.Name is ".plexpoint-recycle-bin" or ".plexpoint-history" || (!hidden && item.Hidden)) continue;
            yield return new(item.Name, location.Child(item.Name).Address, directory, item.Size, item.Modified.LocalDateTime);
        }
    }

    internal System.Collections.Generic.Dictionary<string, System.Windows.Media.ImageSource> FolderArtwork(BrowserLocation location, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var result = new System.Collections.Generic.Dictionary<string, System.Windows.Media.ImageSource>(StringComparer.OrdinalIgnoreCase);
        if (location.IsLocal || location.IsDashboard || !Connected) return result;
        var loader = folderIcons ?? new FolderIcons();
        var currentApi = Api;
        var currentAccount = Account;
        bool deviceGroup = false;
        try
        {
            var manifest = currentApi.GetIcons(location.Source ?? "Home", location.RemotePath);
            deviceGroup = location.IsServerHome && manifest.Storage?.ContainsKey("Connected devices") == true;
            foreach (var pair in manifest.Icons ?? [])
            {
                cancellation.ThrowIfCancellationRequested();
                try { result[pair.Key] = Decode(pair.Value); }
                catch (Exception error) when (error is IOException or System.Net.Http.HttpRequestException or NotSupportedException or ArgumentException) { }
            }
        }
        catch (Exception error) when (error is IOException or System.Net.Http.HttpRequestException or System.Text.Json.JsonException or ObjectDisposedException) { }
        if (location.IsServerHome && (deviceGroup || currentAccount?.Scopes.Any(scope => scope.Name == "Connected devices") == true))
            result.TryAdd("Connected devices", BrowserIcons.Place("device"));
        if (location.IsServerHome)
            foreach (var scope in (currentAccount?.Scopes ?? []).Where(scope => !scope.Name.Equals("Home", StringComparison.OrdinalIgnoreCase)))
            {
                // A direct/scoped source is not a child of the virtual Home
                // location. Resolve its own icon when Home cannot provide it.
                string path = scope.Scope?.Trim('/') ?? "";
                if (path.Length == 0 && result.ContainsKey(scope.Name)) continue;
                try
                {
                    if (currentApi.GetSourceRootIcon(scope.Name, path) is { } choice) result[scope.Name] = Decode(choice);
                }
                catch (Exception error) when (error is IOException or System.Net.Http.HttpRequestException or NotSupportedException or ArgumentException or System.Text.Json.JsonException) { }
            }
        return result;

        System.Windows.Media.ImageSource Decode(IconChoice choice) => choice.Material is { } material
            ? BrowserIcons.ContentSymbol(material) : BrowserIcons.Decode(loader.Load(choice, currentApi));
    }

    internal void CreateDirectory(BrowserLocation parent, string name)
    {
        var child = parent.Child(name);
        if (parent.IsServerHome) throw new IOException("Open a server storage source first.");
        if (Enumerate(parent, true, CancellationToken.None).Any(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("An item with that name already exists.");
        if (child.IsLocal) Directory.CreateDirectory(child.Local!);
        else Api.CreateDirectory(child.Source!, child.RemotePath);
    }

    internal void Rename(BrowserEntry entry, string name)
    {
        var source = BrowserLocation.Parse(entry.Path);
        var parent = source.Parent ?? throw new IOException("Drive roots cannot be renamed here.");
        var target = parent.Child(name);
        if (parent.IsServerHome) throw new IOException("Storage sources cannot be renamed here.");
        if (source.Address.Equals(target.Address, StringComparison.Ordinal)) return;
        if (source.IsLocal)
        {
            if (entry.IsDirectory) Directory.Move(source.Local!, target.Local!);
            else File.Move(source.Local!, target.Local!, false);
        }
        else Api.Rename(source.Source!, source.RemotePath, target.RemotePath, false);
    }

    internal void Recycle(BrowserEntry entry)
    {
        var location = BrowserLocation.Parse(entry.Path);
        if (location.IsLocal)
        {
            if (new DriveInfo(Path.GetPathRoot(location.Local!)!).DriveType != DriveType.Fixed)
                throw new IOException("This drive cannot be sent to Windows Recycle Bin here. Use Windows Explorer to delete files on network or removable drives.");
            if (entry.IsDirectory) Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(location.Local!, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin, Microsoft.VisualBasic.FileIO.UICancelOption.ThrowException);
            else Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(location.Local!, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin, Microsoft.VisualBasic.FileIO.UICancelOption.ThrowException);
        }
        else
        {
            if (location.Parent?.IsServerHome != false) throw new IOException("Storage sources cannot be deleted here.");
            Api.Recycle(location.Source!, location.RemotePath);
        }
    }

    internal void Move(string[] paths, BrowserLocation destination, CancellationToken cancellation)
    {
        if (destination.IsDashboard || destination.IsServerHome) throw new IOException("Open a destination folder first.");
        var sources = paths.Distinct(StringComparer.OrdinalIgnoreCase).Select(BrowserLocation.Parse).ToArray();
        var planned = new List<(BrowserLocation Source, BrowserLocation Target, bool Directory)>();
        var names = Enumerate(destination, true, cancellation).Select(item => item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var source in sources)
        {
            cancellation.ThrowIfCancellationRequested();
            if (source.IsDashboard || source.IsServerHome || source.Parent is null || source.Parent.IsServerHome)
                throw new IOException("Storage roots cannot be moved.");
            if (source.IsLocal != destination.IsLocal || (!source.IsLocal && source.Source != destination.Source))
                throw new IOException("Use Copy and Paste between different storage sources. Cut and Paste moves within one source.");
            var target = destination.Child(source.Name);
            if (source.Address.Equals(target.Address, StringComparison.OrdinalIgnoreCase)) continue;
            if (!names.Add(source.Name)) throw new IOException($"{source.Name} already exists. Nothing will be overwritten.");
            bool directory;
            if (source.IsLocal)
            {
                if (!Path.GetPathRoot(source.Local!)!.Equals(Path.GetPathRoot(target.Local!), StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Use Copy and Paste between different drives.");
                directory = Directory.Exists(source.Local!);
                if (!directory && !File.Exists(source.Local!)) throw new FileNotFoundException("The source item no longer exists.");
                if (directory && BrowserFiles.Within(destination.Local!, source.Local!)) throw new IOException("A folder cannot be moved into itself.");
            }
            else
            {
                if ((destination.RemotePath.TrimEnd('/') + "/").StartsWith(source.RemotePath.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("A folder cannot be moved into itself.");
                directory = false;
            }
            planned.Add((source, target, directory));
        }
        // Use native renames, never copy-then-delete. A failed move retains its source.
        foreach (var (source, target, directory) in planned)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!source.IsLocal) Api.Rename(source.Source!, source.RemotePath, target.RemotePath, false);
            else if (directory) Directory.Move(source.Local!, target.Local!);
            else File.Move(source.Local!, target.Local!, false);
        }
    }

    internal async Task<string> GetLocalCopy(BrowserEntry entry, CancellationToken cancellation)
    {
        var location = BrowserLocation.Parse(entry.Path);
        if (location.IsLocal) return location.Local!;
        string folder = Path.Combine(DesktopPaths.CachePath, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = BrowserFiles.ChildPath(folder, entry.Name);
        try
        {
            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1024 * 1024, true);
            await Api.DownloadToAsync(location.Source!, location.RemotePath, output, null, cancellation);
            return path;
        }
        catch { File.Delete(path); throw; }
    }

    internal async Task<byte[]> Preview(BrowserEntry entry, int limit, CancellationToken cancellation)
    {
        var location = BrowserLocation.Parse(entry.Path);
        if (location.IsLocal)
        {
            await using var file = new FileStream(location.Local!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 8192, true);
            var bytes = new byte[(int)Math.Min(file.Length, limit)];
            await file.ReadExactlyAsync(bytes, cancellation);
            return bytes;
        }
        long length = Api.GetFileLength(location.Source!, location.RemotePath);
        int count = (int)Math.Min(length, limit);
        cancellation.ThrowIfCancellationRequested();
        return count == 0 ? [] : Api.Read(location.Source!, location.RemotePath, length, 0, count);
    }

    internal async Task CopyAsync(string[] sources, BrowserLocation destination, IProgress<CopyProgress> progress, CancellationToken cancellation)
    {
        if (destination.IsDashboard) throw new IOException("Open a destination folder or drive first.");
        if (destination.IsServerHome) throw new IOException("Open a server storage source to upload files.");
        if (destination.IsLocal && sources.All(path => !path.StartsWith("filepoint:", StringComparison.OrdinalIgnoreCase)))
        {
            await BrowserFiles.CopyAsync(sources, destination.Local!, progress, cancellation);
            return;
        }
        var locations = sources.Distinct(StringComparer.OrdinalIgnoreCase).Select(BrowserLocation.Parse).ToArray();
        foreach (var location in locations)
        {
            if (location.IsDashboard || location.IsServerHome || location.Parent?.IsServerHome == true) throw new IOException("Copy folders inside a storage source rather than the whole source.");
            if (location.IsLocal && destination.IsLocal && BrowserFiles.Within(destination.Local!, location.Local!))
                throw new IOException("A folder cannot be copied into itself.");
            if (!location.IsLocal && !destination.IsLocal && location.Source == destination.Source
                && (destination.RemotePath.TrimEnd('/') + "/").StartsWith(location.RemotePath.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase))
                throw new IOException("A folder cannot be copied into itself.");
        }
        var names = Enumerate(destination, true, cancellation).Select(item => item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var location in locations)
            if (!names.Add(location.Name)) throw new IOException($"{location.Name} already exists. Choose another destination or rename it first.");
        long bytes = 0;
        int completed = 0;
        foreach (var location in locations) await CopyItem(location, destination);

        async Task CopyItem(BrowserLocation source, BrowserLocation parent)
        {
            cancellation.ThrowIfCancellationRequested();
            BrowserEntry item;
            if (source.IsLocal)
            {
                var info = new FileInfo(source.Local!);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked folders must be copied separately.");
                item = new(source.Name, source.Address, (info.Attributes & FileAttributes.Directory) != 0, 0, DateTime.MinValue);
            }
            else item = Enumerate(source.Parent!, true, cancellation).FirstOrDefault(entry => entry.Path == source.Address)
                ?? throw new FileNotFoundException("The source item no longer exists.");
            var target = parent.Child(item.Name);
            if (item.IsDirectory)
            {
                CreateDirectory(parent, item.Name);
                foreach (var child in Enumerate(source, true, cancellation)) await CopyItem(BrowserLocation.Parse(child.Path), target);
                return;
            }
            if (!source.IsLocal && target.IsLocal)
            {
                string partial = BrowserFiles.ChildPath(parent.Local!, ".filepoint-" + Guid.NewGuid().ToString("N") + ".partial");
                long downloaded = 0;
                try
                {
                    await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1024 * 1024, true))
                    {
                        await Api.DownloadToAsync(source.Source!, source.RemotePath, output,
                            new ByteProgress(value => { downloaded = value; progress.Report(new(item.Name, bytes + value, completed)); }), cancellation);
                        await output.FlushAsync(cancellation);
                    }
                    cancellation.ThrowIfCancellationRequested();
                    File.Move(partial, target.Local!, false);
                    bytes += downloaded;
                    progress.Report(new(item.Name, bytes, ++completed));
                }
                finally { if (File.Exists(partial)) File.Delete(partial); }
                return;
            }
            string local = source.IsLocal ? source.Local! : await GetLocalCopy(item, cancellation);
            try
            {
                if (target.IsLocal)
                    await BrowserFiles.CopyAsync([local], parent.Local!, new ProgressForwarder(value => progress.Report(value with { Bytes = bytes + value.Bytes, Completed = completed + value.Completed })), cancellation);
                else
                {
                    var upload = Api.BeginWrite(target.Source!, target.RemotePath, false);
                    bool committed = false;
                    try
                    {
                        await using var file = new FileStream(local, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, true);
                        byte[] buffer = new byte[1024 * 1024];
                        long offset = 0;
                        int count;
                        while ((count = await file.ReadAsync(buffer, cancellation)) > 0)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            Api.WriteChunk(upload.Upload, offset, buffer, count);
                            offset += count;
                            progress.Report(new(item.Name, bytes + offset, completed));
                        }
                        cancellation.ThrowIfCancellationRequested();
                        var result = Api.CommitWrite(upload.Upload, offset);
                        if (result.Length != offset) throw new IOException("The server did not confirm the complete upload.");
                        committed = true;
                    }
                    finally { if (!committed) { try { Api.CancelWrite(upload.Upload); } catch { /* Original failure remains visible. */ } } }
                }
                bytes += new FileInfo(local).Length;
                progress.Report(new(item.Name, bytes, ++completed));
            }
            finally { if (!source.IsLocal) File.Delete(local); }
        }
    }

    private sealed class ProgressForwarder(Action<CopyProgress> report) : IProgress<CopyProgress>
    { public void Report(CopyProgress value) => report(value); }
    private sealed class ByteProgress(Action<long> report) : IProgress<long>
    { public void Report(long value) => report(value); }

    public void Dispose() => api?.Dispose();
}
