using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace FilePoint.Desktop;

internal partial class BrowserWindow
{
    private HomeLayout homeLayout;
    private readonly Dictionary<string, HomeTile> homeTiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, WrapPanel> homePanels = new();
    private readonly Dictionary<string, Button> homeCards = new(StringComparer.OrdinalIgnoreCase);
    private string? homeMessage;
    private bool homeCatalogLoading;
    private const string HomeCardDrag = "FilePoint.Desktop.HomeCard";
    private const string HomeSectionDrag = "FilePoint.Desktop.HomeSection";
    private sealed record HomeTile(string Name, BrowserLocation Location, string Symbol, string? Detail = null,
        double? Used = null, bool Network = false, ImageSource? Artwork = null, bool Available = true)
    { public override string ToString() => Name; }

    internal WrapPanel HomePanel(string id) => homePanels[id];
    private string HomeId(BrowserLocation location) => location.IsLocal
        ? HomeLayout.LocalId(location.Local!)
        : "server:" + storage.AccountIdentity + ":" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(location.Address)));
    private HomeShortcut Shortcut(HomeTile tile, string kind) => new()
    {
        Id = kind == "connect" ? "connect" : HomeId(tile.Location), Name = tile.Name,
        Address = tile.Location.Address, Symbol = tile.Symbol, Kind = kind,
        Owner = tile.Location.IsLocal || kind == "connect" ? null : storage.AccountIdentity
    };

    private async Task RefreshDashboard(CancellationToken cancellation)
    {
        homeTiles.Clear(); homeMessage = homeLayout.LoadError; homeCatalogLoading = storage.Connected;
        var seedDrives = DriveInfo.GetDrives();
        foreach (var drive in seedDrives)
        {
            bool network = drive.DriveType == DriveType.Network;
            AddHomeTile(new("Drive " + drive.Name.TrimEnd('\\'), new(drive.Name), BrowserIcons.DriveSymbol(drive.DriveType),
                network ? "Network drive" : "Loading capacity…", Network: network), network ? "network" : "drive", network ? "networks" : "drives");
        }
        foreach (var tile in new[]
        {
            new HomeTile("Documents", new(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)), "article"),
            new HomeTile("Gallery", new(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)), "image"),
            new HomeTile("Downloads", new(Path.Combine(Home, "Downloads")), "download"), new HomeTile("Your files", new(Home), "person")
        }) AddHomeTile(tile, "folder", "folders");
        if (!homeLayout.LegacyPinsImported)
        {
            foreach (string path in appearance.PinnedFolders)
            {
                try { var location = new BrowserLocation(Path.GetFullPath(path)); homeLayout.Pin(Shortcut(new(location.Name, location, "folder"), "folder"), "folders"); }
                catch (Exception error) when (error is IOException or ArgumentException or NotSupportedException) { }
            }
            homeLayout.LegacyPinsImported = true;
        }
        if (!storage.Connected) AddHomeTile(new("Connect FilePoint server", new(null), "cloud", "Sign in to browse your server files"), "connect", "servers");
        RenderHome();
        var owner = storage.AccountIdentity;
        var capacity = Task.Run(() =>
        {
            var list = new List<HomeTile>();
            foreach (var drive in seedDrives)
            {
                cancellation.ThrowIfCancellationRequested();
                string name = "Drive " + drive.Name.TrimEnd('\\'), detail = "Open drive"; double? used = null;
                bool network = drive.DriveType == DriveType.Network, available = true;
                try
                {
                    if (drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady)
                    {
                        long total = drive.TotalSize, free = drive.AvailableFreeSpace;
                        if (!string.IsNullOrWhiteSpace(drive.VolumeLabel)) name = drive.VolumeLabel + " (" + drive.Name[..2] + ")";
                        detail = BrowserEntry.FormatSize(free) + " free of " + BrowserEntry.FormatSize(total);
                        used = total > 0 ? 100.0 * (total - free) / total : 0;
                    }
                    else { detail = network ? "Network drive" : "Removable storage"; available = network; }
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { detail = "Unavailable · open to retry"; available = false; }
                list.Add(new(name, new(drive.Name), BrowserIcons.DriveSymbol(drive.DriveType), detail, used, network, Available: available));
            }
            return list;
        }, cancellation);
        var server = storage.Connected ? DiscoverServerHome(owner!, cancellation) : Task.FromResult(new List<HomeTile>());
        foreach (var tile in await capacity)
        {
            cancellation.ThrowIfCancellationRequested(); if (closed || !Location.IsDashboard) return;
            AddHomeTile(tile, tile.Network ? "network" : "drive", tile.Network ? "networks" : "drives");
        }
        RenderHome();
        foreach (var tile in await server)
        {
            cancellation.ThrowIfCancellationRequested(); if (closed || !Location.IsDashboard || owner != storage.AccountIdentity) return;
            AddHomeTile(tile, tile.Used.HasValue ? "drive" : "folder", "servers");
        }
        cancellation.ThrowIfCancellationRequested();
        if (closed || !Location.IsDashboard || owner != storage.AccountIdentity) return;
        homeCatalogLoading = false;
        if (homeLayout.LoadError is null)
        {
            try { homeLayout.Save(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { homeMessage = "Home changes couldn't be saved. Check folder permissions and try again."; }
        }
        RenderHome();
    }

    private async Task<List<HomeTile>> DiscoverServerHome(string owner, CancellationToken cancellation)
    {
        var scopes = storage.Account!.Scopes.ToArray();
        var pins = homeLayout.AllItems.Where(item => item.Custom && item.Owner == owner).Select(item => (item.Name, Location: BrowserLocation.Parse(item.Address))).ToArray();
        try
        {
            return await Task.Run(() =>
            {
                var result = new List<HomeTile>();
                var volumes = storage.HomeVolumes();
                var icons = storage.FolderArtwork(new(null), cancellation);
                foreach (var scope in scopes)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (owner != storage.AccountIdentity) return [];
                    var root = new BrowserLocation(null, scope.Name);
                    var entries = scope.Name.Equals("Home", StringComparison.OrdinalIgnoreCase)
                        ? storage.Enumerate(root, false, cancellation).Where(entry => entry.IsDirectory).Select(entry => (entry.Name, Location: BrowserLocation.Parse(entry.Path)))
                        : new[] { (scope.Name, Location: root) };
                    foreach (var (name, location) in entries)
                    {
                        double? used = null; string detail = "FilePoint server";
                        if (volumes.TryGetValue(name, out var volume) && volume.Category == "drive" && volume.Total > 0)
                        {
                            used = 100.0 * (volume.Total - volume.Free) / volume.Total;
                            detail = BrowserEntry.FormatSize(volume.Free) + " free of " + BrowserEntry.FormatSize(volume.Total);
                        }
                        result.Add(new(name, location, used.HasValue ? "hard_drive" : "folder", detail, used, Artwork: icons.GetValueOrDefault(name)));
                    }
                }
                foreach (var group in pins.Where(pin => pin.Location.Parent is not null).GroupBy(pin => pin.Location.Parent!))
                {
                    cancellation.ThrowIfCancellationRequested();
                    var artwork = group.Key.IsServerHome ? icons : storage.FolderArtwork(group.Key, cancellation);
                    foreach (var pin in group)
                        result.Add(new(pin.Name, pin.Location, "folder", "Pinned server folder", Artwork: artwork.GetValueOrDefault(pin.Location.Name)));
                }
                return result;
            }, cancellation);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { cancellation.ThrowIfCancellationRequested(); if (owner == storage.AccountIdentity) homeMessage = "Server folders couldn't refresh. Saved pins are still available."; return []; }
    }

    private void AddHomeTile(HomeTile tile, string kind, string section)
    {
        var item = homeLayout.Discover(Shortcut(tile, kind), section); homeTiles[item.Id] = tile;
    }

    private void RenderHome()
    {
        if (closed || HomeSections is null) return;
        HomeSections.Children.Clear(); homePanels.Clear(); homeCards.Clear();
        HomeSections.Children.Add(new TextBlock { Text = "Home", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 16, 16) });
        if (homeCatalogLoading) HomeSections.Children.Add(new TextBlock { Text = "Refreshing server folders…", Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 0, 0, 10) });
        if (homeMessage is { Length: > 0 }) HomeSections.Children.Add(new TextBlock { Text = homeMessage, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 0, 16, 12) });
        foreach (var section in homeLayout.Sections.Where(section => section.Visible))
        {
            var block = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            var heading = new Button
            {
                Content = (section.Collapsed ? "›  " : "⌄  ") + section.Name,
                Style = (Style)FindResource("QuietButton"), Foreground = (Brush)FindResource("TextBrush"),
                FontSize = 16, FontWeight = FontWeights.SemiBold, Padding = new Thickness(0, 6, 8, 10), HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = "Click to collapse or expand. Drag to reorder sections."
            };
            AutomationProperties.SetName(heading, section.Name + " section");
            heading.Click += (_, _) => SaveHomeChange(() => section.Collapsed = !section.Collapsed);
            EnableHomeDrag(heading, HomeSectionDrag, section.Id);
            heading.ContextMenu = SectionMenu(section);
            block.Children.Add(heading);
            var panel = new WrapPanel { MinHeight = 28, Visibility = section.Collapsed ? Visibility.Collapsed : Visibility.Visible };
            homePanels[section.Id] = panel;
            foreach (var item in section.Items.Where(item => item.Visible && item.InAccount(storage.AccountIdentity)))
            {
                if (item.Kind == "connect" && storage.Connected) continue;
                if (item.Kind is "drive" or "network" && (!homeTiles.TryGetValue(item.Id, out var availableTile) || !availableTile.Available) && !homeLayout.ShowUnavailableDrives && !item.Custom) continue;
                var button = HomeCard(item); panel.Children.Add(button); homeCards[item.Id] = button;
            }
            if (panel.Children.Count == 0 && !section.Collapsed)
                panel.Children.Add(new TextBlock { Text = "Drop cards here, or pin a folder.", Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 0, 0, 14) });
            block.Children.Add(panel); EnableHomeDrop(block, section.Id); HomeSections.Children.Add(block);
        }
        if (!homeLayout.Sections.Any(section => section.Visible)) HomeSections.Children.Add(new TextBlock { Text = "All sections are hidden. Open Settings > Customise Home to show them again.", TextWrapping = TextWrapping.Wrap });
        ResizeHomeCards();
    }

    private Button HomeCard(HomeShortcut item)
    {
        var button = new Button { Content = HomeCardContent(item), Style = (Style)FindResource("HomeCard") };
        if (homeLayout.CompactCards) { button.MinHeight = 66; button.Padding = new Thickness(10, 8, 10, 8); }
        AutomationProperties.SetName(button, item.DisplayName);
        button.Click += async (_, _) =>
        {
            if (item.Kind == "connect") { ConnectServer(button, new RoutedEventArgs()); return; }
            await Navigate(BrowserLocation.Parse(item.Address));
        };
        button.ContextMenu = CardMenu(item); EnableHomeDrag(button, HomeCardDrag, item.Id);
        EnableHomeDrop(button, homeLayout.SectionOf(item.Id).Id, item.Id);
        return button;
    }

    private object HomeCardContent(HomeShortcut item)
    {
        var tile = homeTiles.GetValueOrDefault(item.Id);
        var panel = new DockPanel(); double size = homeLayout.CompactCards ? 30 : 40;
        panel.Children.Add(new ContentIconImage { Source = tile?.Artwork ?? item.Icon, Width = size, Height = size, EmSize = homeLayout.CompactCards ? 32 : Math.Clamp(ActualWidth * .04, 32, 52.8), Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = item.DisplayName, FontSize = homeLayout.CompactCards ? 14 : 16, TextTrimming = TextTrimming.CharacterEllipsis });
        if (homeLayout.ShowCapacity && tile?.Used is { } used)
        {
            var bar = new ProgressBar { Value = used, Height = 6, Maximum = 100, Margin = new Thickness(0, 7, 0, 5), Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), Foreground = (Brush)FindResource("FocusBrush"), BorderThickness = new Thickness(0), MaxWidth = 192, HorizontalAlignment = HorizontalAlignment.Left };
            bar.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(FrameworkElement.ActualWidth)) { Source = text });
            text.Children.Add(bar);
        }
        string detail = tile is not null ? tile.Detail ?? "" : (item.Kind is "drive" or "network" ? "Not connected · open to retry" : item.Owner is not null ? "Pinned server folder" : "Pinned folder");
        if (homeLayout.ShowDetails && !string.IsNullOrEmpty(detail)) text.Children.Add(new TextBlock { Text = detail, FontSize = 12, Foreground = (Brush)FindResource("MutedBrush"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 0) });
        panel.Children.Add(text); return panel;
    }

    private void SaveHomeChange(Action change)
    {
        var previous = homeLayout.Copy();
        try { change(); homeLayout.Save(); RenderHome(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        { homeLayout = previous; RenderHome(); SetStatus("Home changes couldn't be saved. " + error.Message, true); }
    }

    private ContextMenu CardMenu(HomeShortcut item)
    {
        var menu = new ContextMenu();
        var move = new MenuItem { Header = "Move to section" };
        foreach (var section in homeLayout.Sections) { var target = section; AddMenu(move, section.Name, () => SaveHomeChange(() => homeLayout.Move(item.Id, target.Id))); }
        menu.Items.Add(move);
        AddMenu(menu, "Move earlier", () => SaveHomeChange(() => homeLayout.Shift(item.Id, -1)));
        AddMenu(menu, "Move later", () => SaveHomeChange(() => homeLayout.Shift(item.Id, 1)));
        AddMenu(menu, "Rename card…", () => { string? name = HomeEditorWindow.Ask(this, "Rename card", item.DisplayName); if (name is not null) SaveHomeChange(() => item.Title = name); });
        AddMenu(menu, "Hide from Home", () => SaveHomeChange(() => item.Visible = false));
        if (item.Custom) AddMenu(menu, "Unpin from Home", () => SaveHomeChange(() => homeLayout.SectionOf(item.Id).Items.Remove(item)));
        menu.Items.Add(new Separator()); AddMenu(menu, "Customise Home…", CustomiseHome); return menu;
    }
    private ContextMenu SectionMenu(HomeSection section)
    {
        var menu = new ContextMenu();
        AddMenu(menu, "Pin folder here…", () => PinLocalHomeFolder(section.Id));
        AddMenu(menu, "Rename section…", () => { string? name = HomeEditorWindow.Ask(this, "Rename section", section.Name); if (name is not null) SaveHomeChange(() => section.Name = name); });
        AddMenu(menu, "Move section up", () => SaveHomeChange(() => homeLayout.MoveSection(section.Id, -1)));
        AddMenu(menu, "Move section down", () => SaveHomeChange(() => homeLayout.MoveSection(section.Id, 1)));
        AddMenu(menu, "Hide section", () => SaveHomeChange(() => section.Visible = false)); return menu;
    }

    private void CustomiseHome()
    {
        var working = homeLayout.Copy();
        foreach (var item in working.AllItems) item.Artwork = homeTiles.GetValueOrDefault(item.Id)?.Artwork;
        var dialog = new HomeEditorWindow(this, working, storage.AccountIdentity, edited =>
        {
            foreach (var item in homeLayout.AllItems.Where(item => !item.Custom))
                if (edited.Find(item.Id) is null) edited.Discover(item, homeLayout.SectionOf(item.Id).Id);
            edited.Save(); homeLayout = edited;
        });
        if (dialog.ShowDialog() == true) RenderHome();
    }
    private void PinLocalHomeFolder(string section)
    {
        var dialog = new OpenFolderDialog { Title = "Pin folders to Home", Multiselect = true };
        if (dialog.ShowDialog(this) != true) return;
        SaveHomeChange(() => { foreach (string path in dialog.FolderNames) { var location = new BrowserLocation(path); homeLayout.Pin(Shortcut(new(location.Name, location, "folder"), "folder"), section); } });
    }
    private void PinSelectedToHome(object sender, RoutedEventArgs args)
    {
        var folders = FilesGrid.SelectedItems.Cast<BrowserEntry>().Where(entry => entry.IsDirectory).ToArray();
        if (folders.Length == 0) { SetStatus("Select a folder to pin to Home."); return; }
        PinLocationsToHome(folders.Select(entry => BrowserLocation.Parse(entry.Path)));
    }
    private void PinCurrentToHome() => PinLocationsToHome([Location]);
    private void PinLocationsToHome(IEnumerable<BrowserLocation> locations)
    {
        string? section = HomeEditorWindow.PickSection(this, homeLayout);
        if (section is null) return;
        SaveHomeChange(() => { foreach (var location in locations) homeLayout.Pin(Shortcut(new(location.Name, location, "folder"), "folder"), section); });
        SetStatus("Pinned to Home.");
    }

    private void EnableHomeDrag(FrameworkElement control, string format, string id)
    {
        Point origin = new(); bool armed = false;
        control.PreviewMouseLeftButtonDown += (_, args) => { origin = args.GetPosition(control); armed = true; };
        control.PreviewMouseLeftButtonUp += (_, _) => armed = false;
        control.LostMouseCapture += (_, _) => armed = false;
        control.PreviewMouseMove += (_, args) =>
        {
            var point = args.GetPosition(control);
            if (!armed || args.LeftButton != MouseButtonState.Pressed || Math.Abs(point.X - origin.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(point.Y - origin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            armed = false; control.ReleaseMouseCapture(); args.Handled = true;
            DragDrop.DoDragDrop(control, new DataObject(format, id), DragDropEffects.Move);
        };
    }
    private void EnableHomeDrop(FrameworkElement control, string section, string? before = null)
    {
        control.AllowDrop = true;
        control.DragOver += (_, args) =>
        {
            if (!args.Data.GetDataPresent(HomeCardDrag) && !args.Data.GetDataPresent(HomeSectionDrag)) return;
            args.Effects = DragDropEffects.Move; args.Handled = true;
        };
        control.Drop += (_, args) =>
        {
            if (args.Data.GetData(HomeCardDrag) is string id && homeLayout.Find(id) is not null)
            { args.Handled = true; SaveHomeChange(() => { homeLayout.Move(id, section, before); homeLayout.Sections.Single(value => value.Id == section).Collapsed = false; }); }
            else if (args.Data.GetData(HomeSectionDrag) is string sectionId && homeLayout.Sections.Any(value => value.Id == sectionId))
            { args.Handled = true; SaveHomeChange(() => homeLayout.SectionBefore(sectionId, section)); }
        };
    }

    private void DashboardScrolled(object sender, ScrollChangedEventArgs args)
    {
        if (args.VerticalChange == 0) return;
        foreach (var card in homeCards.Values) if (card.Template.FindName("Card", card) is GlassBorder backdrop) backdrop.InvalidateVisual();
    }
    private void DashboardSizeChanged(object sender, SizeChangedEventArgs args) => ResizeHomeCards();
    private void ResizeHomeCards()
    {
        if (Dashboard is null) return;
        double width = Math.Max(200, Dashboard.ActualWidth - 48);
        int columns = homeLayout.Columns == 0 ? width >= 1000 ? 3 : width >= 550 ? 2 : 1 : Math.Min(homeLayout.Columns, Math.Max(1, (int)(width / 220)));
        foreach (var card in homeCards.Values)
        {
            card.Width = Math.Max(180, width / columns - 18);
            if (card.Content is DockPanel panel && panel.Children[0] is ContentIconImage icon)
                icon.EmSize = homeLayout.CompactCards ? 32 : Math.Clamp(ActualWidth * .04, 32, 52.8);
        }
    }
}
