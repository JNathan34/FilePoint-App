using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace FilePoint.Desktop;

internal sealed class HomeShortcut
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Title { get; set; }
    public string Address { get; set; } = "";
    public string Symbol { get; set; } = "folder";
    public string Kind { get; set; } = "folder";
    public string? Owner { get; set; }
    public bool Visible { get; set; } = true;
    public bool Custom { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Title) ? Name : Title;
    [System.Text.Json.Serialization.JsonIgnore]
    public System.Windows.Media.ImageSource? Artwork { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public System.Windows.Media.ImageSource Icon => Artwork ?? (Symbol == "folder" ? BrowserIcons.Folder(Address) : BrowserIcons.Place(Symbol));
    internal bool InAccount(string? owner) => Owner is null || Owner == owner;
    public override string ToString() => DisplayName;
}

internal sealed class HomeSection
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New section";
    public bool Visible { get; set; } = true;
    public bool Collapsed { get; set; }
    public List<HomeShortcut> Items { get; set; } = [];
    public override string ToString() => Name;
}

internal sealed class HomeLayout
{
    public int Version { get; set; } = 1;
    public List<HomeSection> Sections { get; set; } = Defaults();
    public bool LegacyPinsImported { get; set; }
    public int Columns { get; set; }
    public bool CompactCards { get; set; }
    public bool ShowDetails { get; set; } = true;
    public bool ShowCapacity { get; set; } = true;
    public bool ShowUnavailableDrives { get; set; }
    internal string StoragePath { get; set; } = Path.Combine(DesktopPaths.DataPath, "home-layout.json");
    internal string? LoadError { get; private set; }
    internal IEnumerable<HomeShortcut> AllItems => Sections.SelectMany(section => section.Items);

    private static List<HomeSection> Defaults() =>
    [
        new() { Id = "drives", Name = "Drives" }, new() { Id = "folders", Name = "Folders" },
        new() { Id = "networks", Name = "Network locations" }, new() { Id = "servers", Name = "FilePoint server" }
    ];

    internal static HomeLayout Load(string? path = null)
    {
        var result = new HomeLayout(); path ??= result.StoragePath;
        foreach (string candidate in new[] { path, path + ".bak" })
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                result = JsonSerializer.Deserialize<HomeLayout>(File.ReadAllText(candidate)) ?? throw new JsonException("Empty Home layout.");
                result.Normalize(); result.StoragePath = path;
                if (candidate != path) result.LoadError = "Home was recovered from its previous saved layout.";
                return result;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
            { result = new HomeLayout { LoadError = "The saved Home layout couldn't be read. Your saved file has been kept." }; }
        }
        result.StoragePath = path; return result;
    }

    private void Normalize()
    {
        if (Version != 1 || Sections is null || Sections.Count == 0 || Sections.Count > 64)
            throw new InvalidDataException("Unsupported Home layout.");
        var sections = new HashSet<string>(StringComparer.Ordinal);
        var items = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var section in Sections)
        {
            if (section is null || string.IsNullOrWhiteSpace(section.Id) || !sections.Add(section.Id) || string.IsNullOrWhiteSpace(section.Name))
                throw new InvalidDataException("Invalid Home section.");
            section.Items ??= [];
            section.Items.RemoveAll(item => item is null || string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.Address) || !items.Add(item.Id));
        }
        Columns = Math.Clamp(Columns, 0, 3);
    }

    internal HomeLayout Copy()
    {
        var copy = JsonSerializer.Deserialize<HomeLayout>(JsonSerializer.Serialize(this))!;
        copy.StoragePath = StoragePath; copy.LoadError = LoadError; return copy;
    }

    internal void Save()
    {
        Normalize();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(StoragePath))!);
        string pending = StoragePath + ".tmp";
        File.WriteAllText(pending, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        if (File.Exists(StoragePath))
        {
            bool valid;
            try { var prior = JsonSerializer.Deserialize<HomeLayout>(File.ReadAllText(StoragePath)); prior?.Normalize(); valid = prior is not null; }
            catch (Exception error) when (error is JsonException or InvalidDataException) { valid = false; }
            if (valid) File.Copy(StoragePath, StoragePath + ".bak", overwrite: true);
            else File.Copy(StoragePath, StoragePath + ".unreadable-" + Guid.NewGuid().ToString("N"), overwrite: false);
        }
        File.Move(pending, StoragePath, overwrite: true); LoadError = null;
    }

    internal static string LocalId(string path) => "local:" + Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)).ToUpperInvariant();
    internal HomeShortcut? Find(string id) => AllItems.FirstOrDefault(item => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
    internal HomeSection SectionOf(string id) => Sections.First(section => section.Items.Any(item => item.Id.Equals(id, StringComparison.OrdinalIgnoreCase)));
    internal HomeSection Destination(string preferred) => Sections.FirstOrDefault(section => section.Id == preferred) ?? Sections.First(section => section.Visible || Sections.All(other => !other.Visible));
    internal HomeShortcut Discover(HomeShortcut item, string section)
    {
        if (Find(item.Id) is { } previous)
        {
            previous.Name = item.Name; previous.Symbol = item.Symbol; previous.Kind = item.Kind; return previous;
        }
        Destination(section).Items.Add(item); return item;
    }
    internal void Pin(HomeShortcut item, string section)
    {
        Destination(section).Visible = true;
        var previous = Find(item.Id);
        if (previous is null) { item.Custom = true; Destination(section).Items.Add(item); }
        else { previous.Visible = true; Move(previous.Id, section); }
    }
    internal void Move(string id, string section, string? before = null)
    {
        var item = Find(id) ?? throw new InvalidDataException("Home card no longer exists.");
        if (before == id) return;
        var target = Sections.First(value => value.Id == section);
        SectionOf(id).Items.Remove(item);
        int index = before is null ? -1 : target.Items.FindIndex(value => value.Id == before);
        target.Items.Insert(index < 0 ? target.Items.Count : index, item);
    }
    internal void Shift(string id, int direction)
    {
        var section = SectionOf(id); int index = section.Items.FindIndex(item => item.Id == id);
        int target = Math.Clamp(index + direction, 0, section.Items.Count - 1);
        var item = section.Items[index]; section.Items.RemoveAt(index); section.Items.Insert(target, item);
    }
    internal void MoveSection(string id, int direction)
    {
        int index = Sections.FindIndex(section => section.Id == id);
        int target = Math.Clamp(index + direction, 0, Sections.Count - 1);
        var item = Sections[index]; Sections.RemoveAt(index); Sections.Insert(target, item);
    }
    internal void SectionBefore(string id, string before)
    {
        if (id == before) return;
        var section = Sections.Single(value => value.Id == id); Sections.Remove(section);
        Sections.Insert(Sections.FindIndex(value => value.Id == before), section);
    }
    internal void RemoveSection(string id)
    {
        if (Sections.Count == 1) return;
        var section = Sections.Single(value => value.Id == id);
        var target = Sections.First(value => value.Id != id);
        target.Items.AddRange(section.Items); Sections.Remove(section);
    }
    internal void Reset()
    {
        var items = AllItems.ToArray(); Sections = Defaults();
        foreach (var item in items)
        {
            item.Visible = true; item.Title = null;
            Destination(item.Custom ? "folders" : item.Owner is not null || item.Kind == "connect" ? "servers" : item.Kind == "network" ? "networks" : item.Kind == "drive" ? "drives" : "folders").Items.Add(item);
        }
        Columns = 0; CompactCards = false; ShowDetails = ShowCapacity = true; ShowUnavailableDrives = false;
    }
}
