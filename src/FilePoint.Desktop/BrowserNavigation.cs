using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Automation;
using Microsoft.Win32;

namespace FilePoint.Desktop;

internal partial class BrowserWindow
{
    private readonly CancellationTokenSource navigationCancellation = new();
    private CancellationTokenSource? artworkLoading;
    private readonly List<NavigationNode> navigationRoots = [];
    private readonly DesktopAppearance appearance;
    private int navigationGeneration;
    private bool compactRows;
    private bool addressEditing;

    private sealed class NavigationNode(string label, BrowserLocation? location, string symbol) : TreeViewItem
    {
        internal BrowserLocation? Location { get; } = location;
        internal bool ChildrenLoaded { get; set; }
        internal bool Loading { get; set; }
        internal Image Icon { get; } = new() { Width = 24, Height = 24, Margin = new Thickness(0, 0, 5, 0), Source = BrowserIcons.Place(symbol) };
        internal void SetHeader()
        {
            var panel = new DockPanel();
            Icon.Margin = new Thickness(0);
            panel.Children.Add(new Border { Child = Icon, Background = Brushes.Transparent, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 5, 0) });
            panel.Children.Add(new TextBlock { Text = label, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            Header = panel; Tag = Location; ToolTip = Location?.Address;
            AutomationProperties.SetName(this, label);
        }
    }

    private NavigationNode MakeNode(string name, BrowserLocation location, string symbol = "folder")
    {
        var node = new NavigationNode(name, location, symbol);
        node.SetHeader(); node.Style = (Style)FindResource(typeof(TreeViewItem));
        node.Items.Add(new TreeViewItem { Header = "Loading…", IsEnabled = false });
        node.Expanded += async (_, args) =>
        {
            if (args.OriginalSource != node) return;
            await ExpandNode(node);
        };
        return node;
    }

    private void BuildNavigationTree()
    {
        int generation = ++navigationGeneration;
        updatingSidebar = true;
        try
        {
            navigationRoots.Clear(); Sidebar.Items.Clear();
            if (storage.Connected)
                foreach (var scope in storage.Account!.Scopes.Where(scope => !scope.Name.Equals("Home", StringComparison.OrdinalIgnoreCase)))
                {
                    var node = MakeNode(scope.Name, new(null, scope.Name), "folder");
                    navigationRoots.Add(node); Sidebar.Items.Add(node);
                }
            var computer = new NavigationNode("This PC", BrowserLocation.DesktopHome, "computer") { ChildrenLoaded = true, IsExpanded = true };
            computer.SetHeader(); computer.Style = (Style)FindResource(typeof(TreeViewItem)); Sidebar.Items.Add(computer);
            AddLocal("Your files", Home, "person");
            AddLocal("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "article");
            AddLocal("Downloads", Path.Combine(Home, "Downloads"), "download");
            AddLocal("Gallery", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "image");
            foreach (var drive in DriveInfo.GetDrives()) AddLocal("Drive " + drive.Name.TrimEnd('\\'), drive.Name, BrowserIcons.DriveSymbol(drive.DriveType));
            foreach (string path in appearance.PinnedFolders.Take(32))
            {
                try { AddLocal(new BrowserLocation(path).Name, Path.GetFullPath(path), "folder"); }
                catch (Exception error) when (error is ArgumentException or IOException) { }
            }
            if (!storage.Connected)
            {
                var connect = new NavigationNode("Connect FilePoint server", null, "cloud") { ChildrenLoaded = true };
                connect.SetHeader(); connect.Style = (Style)FindResource(typeof(TreeViewItem)); Sidebar.Items.Add(connect);
                connect.Selected += (_, _) => { if (!updatingSidebar) ConnectServer(connect, new RoutedEventArgs()); };
            }
            void AddLocal(string name, string path, string symbol)
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                var node = MakeNode(name, new(path), symbol);
                navigationRoots.Add(node); computer.Items.Add(node);
            }
        }
        finally { updatingSidebar = false; }
        if (storage.Connected && storage.Account!.Scopes.FirstOrDefault(scope => scope.Name.Equals("Home", StringComparison.OrdinalIgnoreCase)) is { } home)
            _ = LoadHomeNavigation(new(null, home.Name), generation);
    }

    private async Task LoadHomeNavigation(BrowserLocation home, int generation)
    {
        try
        {
            var folders = await Task.Run(() => storage.Enumerate(home, HiddenFiles, navigationCancellation.Token)
                .Where(entry => entry.IsDirectory).ToArray(), navigationCancellation.Token);
            if (closed || generation != navigationGeneration || !storage.Connected) return;
            bool previous = updatingSidebar; updatingSidebar = true;
            try
            {
                int index = 0;
                foreach (var folder in folders)
                {
                    if (Sidebar.Items.OfType<TreeViewItem>().Any(item => AutomationProperties.GetName(item).Equals(folder.Name, StringComparison.OrdinalIgnoreCase))) continue;
                    var node = MakeNode(folder.Name, BrowserLocation.Parse(folder.Path));
                    navigationRoots.Add(node); Sidebar.Items.Insert(index++, node);
                }
            }
            finally { updatingSidebar = previous; }
            var icons = await Task.Run(() => storage.FolderArtwork(home, navigationCancellation.Token), navigationCancellation.Token);
            if (closed || generation != navigationGeneration) return;
            foreach (var node in navigationRoots)
                if (node.Location?.Parent == home && icons.TryGetValue(node.Location.Name, out var icon)) node.Icon.Source = icon;
            if (Tabs.SelectedItem is not null) SyncNavigation(Location);
        }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (!closed && generation == navigationGeneration) SetStatus("Couldn't load server folders. Reconnect to try again.", true);
        }
    }

    private async Task ExpandNode(NavigationNode node)
    {
        if (node.ChildrenLoaded || node.Loading || node.Location is not { } location || location.IsDashboard || closed) return;
        node.Loading = true;
        try
        {
            bool hidden = HiddenFiles;
            var folders = await Task.Run(() => storage.Enumerate(location, hidden, navigationCancellation.Token)
                .Where(entry => entry.IsDirectory).OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase).ToArray(), navigationCancellation.Token);
            if (closed || !Attached(node)) return;
            ReplaceChildren(node, folders);
            if (Tabs.SelectedItem is not null && Contains(location, Location)) SyncNavigation(Location);
        }
        catch (OperationCanceledException) { }
        catch (Exception error)
        {
            if (!closed && Attached(node))
            {
                node.Items.Clear();
                node.Items.Add(new TreeViewItem { Header = "Couldn’t load · expand to retry", ToolTip = error.Message, IsEnabled = false });
            }
        }
        finally { node.Loading = false; }
    }

    private bool Attached(NavigationNode node)
    {
        var current = node;
        while (ItemsControl.ItemsControlFromItemContainer(current) is NavigationNode parent) current = parent;
        return ItemsControl.ItemsControlFromItemContainer(current) == Sidebar;
    }

    private void ReplaceChildren(NavigationNode node, IEnumerable<BrowserEntry> folders)
    {
        bool previous = updatingSidebar; updatingSidebar = true;
        try
        {
            var list = folders.OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
            var addresses = list.Select(entry => entry.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var child in node.Items.Cast<TreeViewItem>().ToArray())
                if (child is not NavigationNode nav || nav.Location is null || !addresses.Contains(nav.Location.Address)) node.Items.Remove(child);
            var existing = node.Items.OfType<NavigationNode>().ToDictionary(child => child.Location!.Address, StringComparer.OrdinalIgnoreCase);
            for (int index = 0; index < list.Length; index++)
            {
                var entry = list[index];
                if (!existing.TryGetValue(entry.Path, out var child)) child = MakeNode(entry.Name, BrowserLocation.Parse(entry.Path));
                if (index < node.Items.Count && ReferenceEquals(node.Items[index], child)) continue;
                bool selected = child.IsSelected;
                node.Items.Remove(child); node.Items.Insert(index, child);
                if (selected) child.IsSelected = true;
            }
            node.ChildrenLoaded = true;
        }
        finally { updatingSidebar = previous; }
    }

    private static bool Contains(BrowserLocation parent, BrowserLocation child)
    {
        if (parent.IsDashboard || child.IsDashboard || parent.IsLocal != child.IsLocal) return false;
        if (parent.IsLocal) return BrowserFiles.Within(child.Local!, parent.Local!);
        return parent.Source == child.Source && (child.RemotePath.TrimEnd('/') + "/").StartsWith(parent.RemotePath.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase);
    }

    private async void SyncNavigation(BrowserLocation location)
    {
        if (location.IsDashboard)
        {
            if (Sidebar.SelectedItem is TreeViewItem selected) { updatingSidebar = true; selected.IsSelected = false; updatingSidebar = false; }
            return;
        }
        var node = navigationRoots.Where(root => root.Location is { } rootLocation && Contains(rootLocation, location))
            .OrderByDescending(root => root.Location!.Address.Length).FirstOrDefault();
        if (node is null) return;
        try
        {
            int depth = 0;
            while (node.Location != location && depth++ < 64)
            {
                await ExpandNode(node);
                if (closed || Tabs.SelectedItem is null || Location != location || !Attached(node)) return;
                var next = node.Items.OfType<NavigationNode>().FirstOrDefault(child => child.Location is { } candidate && Contains(candidate, location));
                if (next is null) break;
                node.IsExpanded = true;
                node = next;
            }
            if (closed || Tabs.SelectedItem is null || Location != location) return;
            updatingSidebar = true;
            try { node.IsSelected = true; }
            finally { updatingSidebar = false; }
        }
        catch (OperationCanceledException) { }
    }

    private void RefreshCurrentTreeChildren(BrowserLocation location, IEnumerable<BrowserEntry> folders)
    {
        foreach (var node in AllNodes())
            if (node.Location == location && node.ChildrenLoaded) { ReplaceChildren(node, folders); break; }
    }

    private IEnumerable<NavigationNode> AllNodes()
    {
        foreach (var root in Sidebar.Items.OfType<NavigationNode>())
            foreach (var node in Descend(root)) yield return node;
        static IEnumerable<NavigationNode> Descend(NavigationNode node)
        {
            yield return node;
            foreach (var child in node.Items.OfType<NavigationNode>()) foreach (var descendant in Descend(child)) yield return descendant;
        }
    }

    private async void TreeSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> args)
    {
        if (updatingSidebar || args.NewValue is not NavigationNode { Location: { } location }) return;
        await Navigate(location);
    }

    private bool HiddenFiles { get; set; }

    private async Task LoadArtwork(BrowserLocation location, BrowserEntry[] items)
    {
        using var cancellation = new CancellationTokenSource(); artworkLoading = cancellation;
        try
        {
            var icons = await Task.Run(() => storage.FolderArtwork(location, cancellation.Token), cancellation.Token);
            if (closed || cancellation.IsCancellationRequested || artworkLoading != cancellation || Location != location) return;
            foreach (var entry in items)
                if (entry.IsDirectory && icons.TryGetValue(entry.Name, out var image)) entry.SetArtwork(image);
            foreach (var node in AllNodes())
                if (node.Location?.Parent == location && icons.TryGetValue(node.Location.Name, out var image)) node.Icon.Source = image;
        }
        catch (OperationCanceledException) { }
        catch (Exception) { /* Folder listings keep their default icons when artwork is unavailable. */ }
        finally { if (artworkLoading == cancellation) artworkLoading = null; }
    }

    private void UpdateExplorerLayout()
    {
        IsCompact = ActualWidth < 940;
        SidebarColumn.Width = new GridLength(IsCompact ? 224 : 320);
        SearchColumn.Width = new GridLength(IsCompact ? 190 : Math.Clamp(ActualWidth * .22, 224, 368));
        if (PreviewColumn.Width.Value > 0) PreviewColumn.Width = new GridLength(IsCompact ? 220 : 280);
        FilesGrid.RowHeight = compactRows || IsCompact ? 48 : 66;
        ResizeHomeCards();
    }

    private void UpdateFileColumns()
    {
        FilesGrid.Columns[1].Visibility = FilesGrid.ActualWidth < 610 ? Visibility.Collapsed : Visibility.Visible;
        FilesGrid.Columns[2].Visibility = FilesGrid.ActualWidth < 460 ? Visibility.Collapsed : Visibility.Visible;
        double metadata = FilesGrid.Columns.Skip(1).Where(column => column.Visibility == Visibility.Visible).Sum(column => column.Width.Value);
        FilesGrid.Columns[0].Width = new DataGridLength(Math.Max(120, FilesGrid.ActualWidth - metadata - 32));
    }

    private void UpdateTabsVisibility()
    {
        bool multiple = Tabs.Items.Count > 1;
        TabsRow.Height = new GridLength(multiple ? 36 : 0);
        TabsHost.Visibility = multiple ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateCommands()
    {
        if (Tabs.SelectedItem is null) return;
        bool folder = !Location.IsDashboard && !Location.IsServerHome && operation is null;
        NewButton.IsEnabled = PasteButton.IsEnabled = UploadButton.IsEnabled = folder;
        CopyButton.IsEnabled = FilesGrid.SelectedItems.Count > 0;
        RenameButton.IsEnabled = operation is null && FilesGrid.SelectedItems.Count == 1;
        DeleteButton.IsEnabled = operation is null && FilesGrid.SelectedItems.Count > 0;
    }

    private void BeginAddressEdit()
    {
        addressEditing = true; Breadcrumbs.Visibility = Visibility.Collapsed; AddressBox.Visibility = Visibility.Visible;
        AddressBox.Text = Location.Address; AddressBox.Focus(); AddressBox.SelectAll();
    }
    private void EndAddressEdit()
    { addressEditing = false; AddressBox.Visibility = Visibility.Collapsed; Breadcrumbs.Visibility = Visibility.Visible; }
    private void AddressLostFocus(object sender, KeyboardFocusChangedEventArgs args) { EndAddressEdit(); RenderBreadcrumbs(); }
    private void AddressSurfaceMouseDown(object sender, MouseButtonEventArgs args)
    { if (args.OriginalSource is DependencyObject element && FindParent<Button>(element) is null) BeginAddressEdit(); }
    private void AddressSurfaceSizeChanged(object sender, SizeChangedEventArgs args) => RenderBreadcrumbs();

    private void RenderBreadcrumbs()
    {
        if (Tabs.SelectedItem is null || addressEditing) return;
        Breadcrumbs.Children.Clear();
        var ancestors = new List<BrowserLocation>();
        for (BrowserLocation? current = Location; current is not null && ancestors.Count < 128; current = current.Parent) ancestors.Add(current);
        ancestors.Reverse();
        int capacity = Math.Max(1, (int)(AddressSurface.ActualWidth / 155));
        var displayed = ancestors.Count <= capacity ? ancestors : ancestors.TakeLast(capacity).ToList();
        if (displayed.Count < ancestors.Count)
        {
            var overflow = CrumbButton("…", null);
            overflow.ToolTip = "Parent folders";
            AutomationProperties.SetName(overflow, "Parent folders");
            overflow.Click += (_, _) =>
            {
                var menu = Menu(overflow);
                foreach (var ancestor in ancestors.Take(ancestors.Count - displayed.Count))
                { var target = ancestor; AddMenu(menu, Label(target), async () => await Navigate(target)); }
                menu.IsOpen = true;
            };
            Breadcrumbs.Children.Add(overflow); Chevron();
        }
        foreach (var part in displayed)
        {
            var target = part;
            var button = CrumbButton(Label(part), part == ancestors[0] ? "computer" : null);
            button.Tag = part;
            button.ToolTip = part.Address;
            button.Click += async (_, _) => await Navigate(target);
            Breadcrumbs.Children.Add(button);
            if (part != displayed[^1]) Chevron();
        }
        void Chevron() => Breadcrumbs.Children.Add(new TextBlock { Text = "›", Margin = new Thickness(3, 0, 3, 0), Foreground = (Brush)FindResource("MutedBrush"), VerticalAlignment = VerticalAlignment.Center });
        static string Label(BrowserLocation location) => location.IsLocal && location.Parent is null ? "Drive " + location.Local!.TrimEnd('\\') : location.Name;
        Button CrumbButton(string name, string? symbol)
        {
            var content = new DockPanel();
            if (symbol is not null) content.Children.Add(new Image { Source = BrowserIcons.Symbol(symbol, "#AAB5BB"), Width = 17, Height = 17, Margin = new Thickness(0, 0, 5, 0) });
            content.Children.Add(new TextBlock { Text = name, MaxWidth = Math.Max(80, Math.Min(195, AddressSurface.ActualWidth - 80)), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var button = new Button { Content = content, Style = (Style)FindResource("ToolbarButton"), Padding = new Thickness(6, 3, 6, 3), MinHeight = 30, MaxHeight = 34, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(button, name); return button;
        }
    }

    private async void GoHome(object sender, RoutedEventArgs args) => await Navigate(BrowserLocation.DesktopHome);
    private void ClearSearch(object sender, RoutedEventArgs args) => SearchBox.Clear();

    private sealed record HomeTile(string Name, BrowserLocation Location, string Symbol, string? Detail = null, double? Used = null, bool Network = false);

    private async Task RefreshDashboard(CancellationToken cancellation)
    {
        HomeDrives.Children.Clear(); HomeFolders.Children.Clear(); HomeServers.Children.Clear(); HomeNetworks.Children.Clear();
        // Paint usable cards before reading capacities. An unavailable drive
        // must not leave Home empty or block opening a local folder.
        var seedDrives = DriveInfo.GetDrives();
        var slots = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        foreach (var drive in seedDrives)
        {
            bool network = drive.DriveType == DriveType.Network;
            var card = HomeCard(new("Drive " + drive.Name.TrimEnd('\\'), new(drive.Name), BrowserIcons.DriveSymbol(drive.DriveType), network ? "Network drive" : "Loading capacity…"));
            slots.Add(drive.Name, card);
            (network ? HomeNetworks : HomeDrives).Children.Add(card);
        }
        foreach (var tile in new[]
        {
            new HomeTile("Documents", new(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)), "article"),
            new HomeTile("Gallery", new(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)), "image"),
            new HomeTile("Downloads", new(Path.Combine(Home, "Downloads")), "download"),
            new HomeTile("Your files", new(Home), "person")
        }) HomeFolders.Children.Add(HomeCard(tile));
        foreach (string path in appearance.PinnedFolders.Take(32)) HomeFolders.Children.Add(HomeCard(new(new BrowserLocation(path).Name, new(path), "folder")));
        if (storage.Connected)
            foreach (var scope in storage.Account!.Scopes) HomeServers.Children.Add(HomeCard(new(scope.Name, new(null, scope.Name), "cloud", storage.Server)));
        else
        {
            var button = HomeCard(new("Connect FilePoint server", new(Local: null), "cloud", "Sign in to browse your server files"));
            HomeServers.Children.Add(button);
        }
        ResizeHomeCards();
        var drives = await Task.Run(() =>
        {
            var list = new List<HomeTile>();
            foreach (var drive in seedDrives)
            {
                cancellation.ThrowIfCancellationRequested();
                string name = "Drive " + drive.Name.TrimEnd('\\');
                string detail = "Open drive"; double? used = null; bool network = false;
                try
                {
                    network = drive.DriveType == DriveType.Network;
                    if (drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady)
                    {
                        long total = drive.TotalSize, free = drive.AvailableFreeSpace;
                        if (!string.IsNullOrWhiteSpace(drive.VolumeLabel)) name = drive.VolumeLabel + " (" + drive.Name[..2] + ")";
                        detail = BrowserEntry.FormatSize(free) + " free of " + BrowserEntry.FormatSize(total);
                        used = total > 0 ? 100.0 * (total - free) / total : 0;
                    }
                    else detail = drive.DriveType == DriveType.Network ? "Network drive" : "Removable storage";
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { detail = "Unavailable · open to retry"; }
                list.Add(new(name, new(drive.Name), BrowserIcons.DriveSymbol(drive.DriveType), detail, used, network));
            }
            return list;
        }, cancellation);
        cancellation.ThrowIfCancellationRequested(); if (closed || !Location.IsDashboard) return;
        foreach (var tile in drives)
        {
            var card = slots[tile.Location.Local!];
            card.Content = HomeCard(tile).Content;
            AutomationProperties.SetName(card, tile.Name);
        }
        ResizeHomeCards();
    }

    private Button HomeCard(HomeTile tile)
    {
        var panel = new DockPanel();
        panel.Children.Add(new Image { Source = BrowserIcons.Place(tile.Symbol), Width = 40, Height = 40, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = tile.Name, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis });
        if (tile.Used is { } used)
            text.Children.Add(new ProgressBar { Value = used, Height = 6, Maximum = 100, Margin = new Thickness(0, 7, 0, 5), Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), Foreground = new SolidColorBrush(Color.FromRgb(33, 150, 243)), BorderThickness = new Thickness(0), MaxWidth = 220, HorizontalAlignment = HorizontalAlignment.Left, Width = 192 });
        if (tile.Detail is not null) text.Children.Add(new TextBlock { Text = tile.Detail, FontSize = 13, Foreground = (Brush)FindResource("MutedBrush"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, tile.Used.HasValue ? 0 : 5, 0, 0) });
        panel.Children.Add(text);
        var button = new Button { Content = panel, Style = (Style)FindResource("HomeCard"), ToolTip = tile.Location.Address };
        AutomationProperties.SetName(button, tile.Name);
        button.Click += async (_, _) => { if (tile.Location.IsServerHome && !storage.Connected) ConnectServer(button, new RoutedEventArgs()); else await Navigate(tile.Location); };
        return button;
    }

    private void DashboardScrolled(object sender, ScrollChangedEventArgs args)
    {
        if (args.VerticalChange == 0) return;
        foreach (var panel in new[] { HomeDrives, HomeFolders, HomeServers, HomeNetworks })
            foreach (var card in panel.Children.OfType<Button>())
                if (card.Template.FindName("Card", card) is GlassBorder backdrop) backdrop.InvalidateVisual();
    }

    private void DashboardSizeChanged(object sender, SizeChangedEventArgs args) => ResizeHomeCards();
    private void ResizeHomeCards()
    {
        if (Dashboard is null) return;
        double width = Math.Max(200, Dashboard.ActualWidth - 48);
        int columns = width >= 1000 ? 3 : width >= 550 ? 2 : 1;
        foreach (var panel in new[] { HomeDrives, HomeFolders, HomeServers, HomeNetworks })
            foreach (var card in panel.Children.OfType<Button>()) card.Width = Math.Max(180, width / columns - 18);
    }

    private static ContextMenu Menu(FrameworkElement target) => new() { PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
    private static string MenuSymbol(string label) => label switch
    {
        "New tab" => "tab", "New folder" => "create_new_folder", "Upload files…" => "upload",
        "Name" => "sort_by_alpha", "Last modified" => "schedule", "Type" => "category", "Size" => "straighten",
        "Ascending" => "arrow_upward", "Descending" => "arrow_downward", "Compact rows" => "density_small",
        "Preview pane" => "side_navigation", "Hidden items" => "visibility", "Add folder to Navigation…" => "push_pin",
        "Transparency effects" => "blur_on", "Mountain background" => "landscape", "Choose background…" => "wallpaper",
        "Connect server…" => "cloud", "Icon credits" => "info", _ => "settings"
    };
    private static MenuItem AddMenu(ItemsControl menu, string label, Action action)
    {
        var item = new MenuItem { Header = label, Icon = new IconImage { Symbol = MenuSymbol(label) } }; item.Click += (_, _) => action(); menu.Items.Add(item); return item;
    }
    private void NewMenu(object sender, RoutedEventArgs args)
    {
        var menu = Menu((FrameworkElement)sender);
        AddMenu(menu, "New folder", () => CreateFolder(sender, args));
        AddMenu(menu, "Upload files…", () => UploadFiles(sender, args)); menu.IsOpen = true;
    }
    private void SortMenu(object sender, RoutedEventArgs args)
    {
        var menu = Menu((FrameworkElement)sender);
        foreach (var choice in new[] { ("Name", "Name"), ("Last modified", "Modified"), ("Type", "Kind"), ("Size", "Length") })
        {
            var item = AddMenu(menu, choice.Item1, () => { sortMember = choice.Item2; view.CustomSort = new EntryComparer(sortMember, sortDirection); });
            item.IsChecked = sortMember == choice.Item2;
        }
        menu.Items.Add(new Separator());
        AddMenu(menu, "Ascending", () => { sortDirection = System.ComponentModel.ListSortDirection.Ascending; view.CustomSort = new EntryComparer(sortMember, sortDirection); }).IsChecked = sortDirection == System.ComponentModel.ListSortDirection.Ascending;
        AddMenu(menu, "Descending", () => { sortDirection = System.ComponentModel.ListSortDirection.Descending; view.CustomSort = new EntryComparer(sortMember, sortDirection); }).IsChecked = sortDirection == System.ComponentModel.ListSortDirection.Descending;
        menu.IsOpen = true;
    }
    private void ViewMenu(object sender, RoutedEventArgs args)
    {
        var menu = Menu((FrameworkElement)sender);
        AddMenu(menu, "Compact rows", () => { compactRows = !compactRows; UpdateExplorerLayout(); }).IsChecked = compactRows;
        AddMenu(menu, "Preview pane", () => TogglePreview(sender, args)).IsChecked = PreviewColumn.Width.Value > 0;
        AddMenu(menu, "Hidden items", async () => { HiddenFiles = !HiddenFiles; BuildNavigationTree(); await LoadFolder(); }).IsChecked = HiddenFiles;
        menu.IsOpen = true;
    }
    private void MoreMenu(object sender, RoutedEventArgs args)
    {
        var menu = Menu((FrameworkElement)sender);
        AddMenu(menu, "Settings and updates…", () => Dispatcher.BeginInvoke(new Action(ShowSettings)));
        AddMenu(menu, "New tab", () => NewTab(sender, args));
        AddMenu(menu, storage.Connected ? "Manage server · " + storage.Account!.Username : "Connect server…", () => ConnectServer(sender, args));
        AddMenu(menu, "Add folder to Navigation…", () => PinNavigationFolder(sender, args));
        menu.Items.Add(new Separator());
        AddMenu(menu, "Transparency effects", () => { appearance.Transparency = !appearance.Transparency; SaveAppearance(); ApplyAppearance(); }).IsChecked = appearance.Transparency;
        AddMenu(menu, "Mountain background", () => { appearance.Wallpaper = !appearance.Wallpaper; appearance.CustomWallpaper = null; SaveAppearance(); ApplyAppearance(); }).IsChecked = appearance.Wallpaper && appearance.CustomWallpaper is null;
        AddMenu(menu, "Choose background…", ChooseWallpaper);
        menu.Items.Add(new Separator());
        AddMenu(menu, "Icon credits", () => MessageBox.Show(this, "Office badges: Icons8 (icons8.com)\nLanguage logos: Devicon (devicon.dev, MIT)\nDevice artwork: FilePoint Web\nSymbols: Google Material Symbols (Apache-2.0)\n\nArtwork is bundled locally and never fetched while browsing.", "Icon credits", MessageBoxButton.OK, MessageBoxImage.Information));
        ConnectionButton.ContextMenu = menu; menu.IsOpen = true;
    }

    private async void PinNavigationFolder(object sender, RoutedEventArgs args)
    {
        var dialog = new OpenFolderDialog { Title = "Add a folder to Navigation", InitialDirectory = Home };
        if (dialog.ShowDialog(this) != true) return;
        if (!appearance.PinnedFolders.Contains(dialog.FolderName, StringComparer.OrdinalIgnoreCase)) appearance.PinnedFolders.Add(dialog.FolderName);
        SaveAppearance(); BuildNavigationTree(); await Navigate(new(dialog.FolderName));
    }
    private async void UploadFiles(object sender, RoutedEventArgs args)
    {
        if (operation is not null || Location.IsDashboard || Location.IsServerHome) { SetStatus("Open a destination folder first."); return; }
        var dialog = new OpenFileDialog { Title = "Choose files to upload or copy", Multiselect = true };
        if (dialog.ShowDialog(this) == true) await Transfer(dialog.FileNames);
    }
    private async void DownloadSelected(object sender, RoutedEventArgs args)
    {
        if (operation is not null) return;
        string[] paths = FilesGrid.SelectedItems.Cast<BrowserEntry>().Select(entry => entry.Path).ToArray();
        if (paths.Length == 0) return;
        var dialog = new OpenFolderDialog { Title = "Save selected files to a folder", InitialDirectory = Path.Combine(Home, "Downloads") };
        if (dialog.ShowDialog(this) != true) return;
        var progress = new Progress<CopyProgress>(value => { if (operation is not null) StatusText.Text = $"Copying {value.Name} · {BrowserEntry.FormatSize(value.Bytes)}"; });
        await RunOperation(token => storage.CopyAsync(paths, new(dialog.FolderName), progress, token), "Files saved.");
    }
    private void CopyPath(object sender, RoutedEventArgs args)
    {
        try { if (FilesGrid.SelectedItem is BrowserEntry entry) { Clipboard.SetText(entry.Path); SetStatus("Path copied."); } }
        catch (Exception error) { SetStatus(error.Message, true); }
    }
    private void ShowProperties(object sender, RoutedEventArgs args)
    {
        if (FilesGrid.SelectedItem is BrowserEntry entry)
            MessageBox.Show(this, entry.Name + "\n\n" + entry.Kind + (entry.IsDirectory ? "" : " · " + entry.Size) + "\nModified: " + entry.FullDate + "\n\n" + entry.Path,
                "Properties", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void ChooseWallpaper()
    {
        var dialog = new OpenFileDialog { Title = "Choose a FilePoint background", Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.webp" };
        if (dialog.ShowDialog(this) != true) return;
        appearance.CustomWallpaper = dialog.FileName; appearance.Wallpaper = true;
        SaveAppearance(); ApplyAppearance();
    }
    private void SaveAppearance()
    {
        try { appearance.Save(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { SetStatus("Windows couldn’t save the appearance settings.", true); }
    }
    private void ApplyAppearance()
    {
        bool glass = appearance.Transparency && !SystemParameters.HighContrast;
        WallpaperBlur.Radius = 18 * appearance.BlurStrength;
        foreach (var pair in new[]
        {
            ("SurfaceBrush", glass ? "#70080F15" : "#1B242B"), ("ContentBrush", glass ? "#29070D12" : "#1B242B"),
            ("SidebarBrush", glass ? "#70080F15" : "#111D25"), ("FieldBrush", glass ? "#26FFFFFF" : "#343F46"), ("StatusBrush", glass ? "#70080F15" : "#1B242B")
        }) Resources[pair.Item1] = (Brush)new BrushConverter().ConvertFromString(pair.Item2)!;
        WallpaperImage.Visibility = WallpaperShade.Visibility = appearance.Wallpaper && !SystemParameters.HighContrast ? Visibility.Visible : Visibility.Collapsed;
        if (!appearance.Wallpaper || SystemParameters.HighContrast) { RefreshGlassWallpaper(); return; }
        try
        {
            string path = appearance.CustomWallpaper ?? Path.Combine(AppContext.BaseDirectory, "Assets", "Wallpaper.jpg");
            using var stream = File.OpenRead(path);
            var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.DecodePixelWidth = 1600; image.StreamSource = stream; image.EndInit(); image.Freeze();
            WallpaperImage.Source = image;
            RefreshGlassWallpaper();
        }
        catch (Exception error) when (error is IOException or NotSupportedException or UnauthorizedAccessException)
        { WallpaperImage.Visibility = WallpaperShade.Visibility = Visibility.Collapsed; SetStatus("The background image couldn’t be opened."); }
    }
}

internal sealed class DesktopAppearance
{
    internal string? StoragePath { get; init; }
    public bool Wallpaper { get; set; } = true;
    public bool Transparency { get; set; } = true;
    public int BlurPercent { get; set; } = 5;
    internal double BlurStrength => Math.Clamp(BlurPercent, 0, 100) / 100.0;
    public string? CustomWallpaper { get; set; }
    public List<string> PinnedFolders { get; set; } = [];
    private static string SettingsPath => Path.Combine(DesktopPaths.DataPath, "appearance.json");
    internal static DesktopAppearance Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var result = JsonSerializer.Deserialize<DesktopAppearance>(File.ReadAllText(SettingsPath));
                if (result is not null) { result.PinnedFolders ??= []; return result; }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return new();
    }
    internal void Save()
    {
        string path = StoragePath ?? SettingsPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this));
        File.Move(path + ".tmp", path, true);
    }
}
