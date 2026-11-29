using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FilePoint.Desktop;

internal partial class BrowserWindow : Window
{
    private const string ClipboardFormat = "FilePoint.Desktop.Items";
    private readonly BrowserStorage storage;
    private readonly EntryCollection entries = [];
    private readonly ListCollectionView view;
    private CancellationTokenSource? loading, preview, operation;
    private FileSystemWatcher? watcher;
    private readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private bool closed, connecting, loadingFolder;
    private Point dragOrigin;
    private bool canDrag;
    private bool updatingSidebar;
    public static readonly DependencyProperty IsCompactProperty = DependencyProperty.Register(nameof(IsCompact), typeof(bool), typeof(BrowserWindow));
    public bool IsCompact { get => (bool)GetValue(IsCompactProperty); private set => SetValue(IsCompactProperty, value); }
    public static readonly DependencyProperty ContentIconEmSizeProperty = DependencyProperty.Register(nameof(ContentIconEmSize), typeof(double), typeof(BrowserWindow), new PropertyMetadata(47.2));
    public double ContentIconEmSize { get => (double)GetValue(ContentIconEmSizeProperty); private set => SetValue(ContentIconEmSizeProperty, value); }
    private string sortMember = "Name";
    private ListSortDirection sortDirection;
    private TabState Current => (TabState)((TabItem)Tabs.SelectedItem).Tag;
    private BrowserLocation Location => Current.Location;
    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    internal BrowserWindow(BrowserStorage storage, bool restoreSession = true, DesktopAppearance? appearance = null, HomeLayout? homeLayout = null,
        string? sessionPath = null, Func<Uri, FilePointApi>? sessionApiFactory = null)
    {
        this.storage = storage;
        this.appearance = appearance ?? DesktopAppearance.Load();
        this.homeLayout = homeLayout ?? HomeLayout.Load();
        this.sessionPath = sessionPath;
        this.sessionApiFactory = sessionApiFactory ?? (uri => new FilePointApi(uri));
        InitializeComponent();
        Icon = BitmapFrame.Create(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "FilePoint.ico")));
        UiTheme.StyleCaption(this);
        view = (ListCollectionView)CollectionViewSource.GetDefaultView(entries);
        view.Filter = item => ((BrowserEntry)item).Name.Contains(SearchBox.Text, StringComparison.OrdinalIgnoreCase);
        FilesGrid.ItemsSource = view;
        BuildSidebar();
        SizeChanged += (_, _) => { UpdateExplorerLayout(); glassTimer.Stop(); glassTimer.Start(); };
        glassTimer.Tick += (_, _) => { glassTimer.Stop(); RefreshGlassWallpaper(); };
        FilesGrid.SizeChanged += (_, _) => UpdateFileColumns();
        Loaded += async (_, _) => { if (restoreSession) StartUpdates(); ApplyAppearance(); AddTab(BrowserLocation.DesktopHome); if (restoreSession) await RestoreConnection(); };
        refreshTimer.Tick += async (_, _) => { refreshTimer.Stop(); if (operation is null && !closed) await LoadFolder(); };
        Closing += (_, args) =>
        {
            if (operation is not null)
            {
                args.Cancel = true;
                StatusText.Text = "Cancel or finish the transfer before closing FilePoint Desktop.";
                return;
            }
            closed = true; updateTimer.Stop(); glassTimer.Stop(); StopSessionTimers();
            navigationCancellation.Cancel(); artworkLoading?.Cancel();
            loading?.Cancel(); preview?.Cancel();
            watcher?.Dispose(); refreshTimer.Stop();
        };
    }

    private sealed class TabState(BrowserLocation location)
    {
        internal List<BrowserLocation> History { get; } = [location];
        internal int Index { get; set; }
        internal BrowserLocation Location => History[Index];
    }

    private void BuildSidebar() => BuildNavigationTree();
    private void UpdateSidebarSelection(BrowserLocation location) => SyncNavigation(location);

    private void AddTab(BrowserLocation location)
    {
        var tab = new TabItem { Tag = new TabState(location) };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new TextBlock { Text = location.Name, MaxWidth = 145, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        var close = new Button { Content = new IconImage { Symbol = "close", Width = 12, Height = 12 }, Width = 20, Height = 20, Margin = new Thickness(15, 0, 0, 0), Style = (Style)FindResource("IconButton"), ToolTip = "Close tab", FontSize = 9 };
        close.Click += (_, args) => { args.Handled = true; if (Tabs.Items.Count > 1) Tabs.Items.Remove(tab); };
        header.Children.Add(close);
        tab.Header = header;
        System.Windows.Automation.AutomationProperties.SetName(tab, location.Name);
        tab.AllowDrop = true;
        tab.DragEnter += async (_, args) =>
        {
            if (!args.Data.GetDataPresent(ClipboardFormat) && !args.Data.GetDataPresent(DataFormats.FileDrop)) return;
            await Task.Delay(300);
            if (!closed && tab.IsMouseOver && Tabs.Items.Contains(tab)) Tabs.SelectedItem = tab;
        };
        tab.DragOver += FilesDragOver;
        tab.Drop += (_, args) => { Tabs.SelectedItem = tab; FilesDropped(tab, args); };
        Tabs.Items.Add(tab);
        Tabs.SelectedItem = tab;
        UpdateTabsVisibility();
    }

    private async void TabChanged(object sender, SelectionChangedEventArgs args)
    {
        if (args.Source != Tabs || Tabs.SelectedItem is null || view is null) return;
        UpdateTabsVisibility();
        SearchBox.Clear();
        await LoadFolder();
    }

    internal async Task Navigate(BrowserLocation destination)
    {
        if (destination == Location) { await LoadFolder(); return; }
        var tab = Current;
        tab.History.RemoveRange(tab.Index + 1, tab.History.Count - tab.Index - 1);
        tab.History.Add(destination);
        tab.Index++;
        SearchBox.Clear();
        await LoadFolder();
    }

    internal async Task LoadFolder()
    {
        if (closed || Tabs.SelectedItem is null) return;
        loading?.Cancel();
        preview?.Cancel();
        artworkLoading?.Cancel();
        watcher?.Dispose(); watcher = null;
        refreshTimer.Stop();
        using var cancellation = new CancellationTokenSource();
        loading = cancellation;
        var location = Location;
        var tab = (TabItem)Tabs.SelectedItem;
        ((TextBlock)((StackPanel)tab.Header).Children[0]).Text = location.Name;
        System.Windows.Automation.AutomationProperties.SetName(tab, location.Name);
        AddressBox.Text = location.Address;
        SearchPlaceholder.Text = "Search " + location.Name;
        RenderBreadcrumbs();
        Dashboard.Visibility = location.IsDashboard ? Visibility.Visible : Visibility.Collapsed;
        FilesGrid.Visibility = location.IsDashboard ? Visibility.Collapsed : Visibility.Visible;
        BackButton.IsEnabled = Current.Index > 0;
        ForwardButton.IsEnabled = Current.Index < Current.History.Count - 1;
        Title = location.Name + " — FilePoint Desktop";
        UpdateSidebarSelection(location);
        view.CustomSort = null;
        entries.Clear();
        UpdateCommands();
        EmptyText.Visibility = Visibility.Collapsed;
        loadingFolder = true;
        SetStatus("Loading folder…");
        bool hidden = HiddenFiles;
        try
        {
            if (location.IsDashboard)
            {
                await RefreshDashboard(cancellation.Token);
                if (loading == cancellation && !closed) SetStatus("Home · This PC" + (storage.Connected ? " · " + storage.Server : ""));
                return;
            }
            await Task.Run(async () =>
            {
                var batch = new List<BrowserEntry>(4096);
                bool firstBatch = true;
                var publishClock = Stopwatch.StartNew();
                foreach (var entry in storage.Enumerate(location, hidden, cancellation.Token))
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    batch.Add(entry);
                    if ((firstBatch && batch.Count == 128) || batch.Count == 4096 || publishClock.ElapsedMilliseconds >= 150) await Append();
                }
                if (batch.Count > 0) await Append();
                async Task Append()
                {
                    var next = batch.ToArray(); batch.Clear();
                    firstBatch = false;
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (loading != cancellation || closed) return;
                        entries.Append(next);
                        SetStatus($"Loading… {entries.Count:N0} items");
                    }, DispatcherPriority.Background);
                    publishClock.Restart();
                }
            }, cancellation.Token);
            if (loading != cancellation || closed) return;
            view.CustomSort = new EntryComparer(sortMember, sortDirection);
            SetStatus($"{entries.Count:N0} items" + (location.IsLocal ? " · On this PC" : " · FilePoint server"));
            UpdateEmpty();
            Watch(location);
            RefreshCurrentTreeChildren(location, entries.Where(entry => entry.IsDirectory));
            if (!location.IsLocal) _ = LoadArtwork(location, entries.ToArray());
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { if (loading == cancellation && !closed) { SetStatus(error.Message, true); EmptyText.Text = "This location couldn’t be opened"; EmptyText.Visibility = Visibility.Visible; } }
        finally { if (loading == cancellation) { loading = null; loadingFolder = false; } }
    }

    private void Watch(BrowserLocation location)
    {
        if (!location.IsLocal) return;
        try
        {
            watcher = new FileSystemWatcher(location.Local!) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite };
            watcher.Changed += Changed; watcher.Created += Changed; watcher.Deleted += Changed; watcher.Renamed += Changed;
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException) { /* Manual refresh remains available. */ }
        void Changed(object sender, FileSystemEventArgs args) => Dispatcher.BeginInvoke(() =>
        {
            if (closed || operation is not null || loadingFolder) return;
            refreshTimer.Stop(); refreshTimer.Start();
        });
    }

    private void SetStatus(string text, bool error = false)
    {
        if (operation is not null) return;
        StatusText.Text = text;
        StatusText.Foreground = (Brush)FindResource(error ? "ErrorBrush" : "MutedBrush");
    }

    private void UpdateEmpty()
    {
        if (Tabs.SelectedItem is null || Location.IsDashboard) return;
        if (!loadingFolder) SetStatus(SearchBox.Text.Length == 0 ? $"{entries.Count:N0} items" : $"{view.Count:N0} results");
        EmptyText.Text = SearchBox.Text.Length == 0 ? "This folder is empty" : "No matching files in this folder";
        EmptyText.Visibility = view.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SearchChanged(object sender, TextChangedEventArgs args)
    {
        if (view is null) return;
        view.Refresh(); UpdateEmpty();
    }

    private async void AddressKeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key == Key.Escape) { EndAddressEdit(); RenderBreadcrumbs(); FilesGrid.Focus(); args.Handled = true; return; }
        if (args.Key != Key.Enter) return;
        args.Handled = true;
        try { EndAddressEdit(); await Navigate(BrowserLocation.Parse(AddressBox.Text.Trim())); }
        catch (Exception error) { SetStatus(error.Message, true); }
    }
    private async void GoBack(object sender, RoutedEventArgs args) { if (Current.Index > 0) { Current.Index--; await LoadFolder(); } }
    private async void GoForward(object sender, RoutedEventArgs args) { if (Current.Index < Current.History.Count - 1) { Current.Index++; await LoadFolder(); } }
    private async void GoUp(object sender, RoutedEventArgs args) { if (Location.Parent is { } parent) await Navigate(parent); }
    private async void Refresh(object sender, RoutedEventArgs args) => await LoadFolder();
    private void NewTab(object sender, RoutedEventArgs args) => AddTab(Tabs.SelectedItem is null ? new(Home) : Location);
    private void TogglePreview(object sender, RoutedEventArgs args)
    {
        bool opening = PreviewColumn.Width.Value == 0;
        PreviewColumn.Width = new GridLength(opening ? IsCompact ? 240 : 280 : 0);
        if (opening) SelectionChanged(sender, new SelectionChangedEventArgs(System.Windows.Controls.Primitives.Selector.SelectionChangedEvent, Array.Empty<object>(), Array.Empty<object>()));
        else preview?.Cancel();
    }

    private async void OpenSelected(object sender, RoutedEventArgs args)
    {
        if (FilesGrid.SelectedItem is not BrowserEntry entry) return;
        if (entry.IsDirectory) { await Navigate(BrowserLocation.Parse(entry.Path)); return; }
        await RunOperation(async token =>
        {
            string path = await storage.GetLocalCopy(entry, token);
            await Dispatcher.InvokeAsync(() => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }));
        }, entry.Path.StartsWith("filepoint:", StringComparison.OrdinalIgnoreCase)
            ? "Opened a downloaded copy. Use Paste to upload changes back to the server." : "Opened file.");
    }
    private void OpenDoubleClick(object sender, MouseButtonEventArgs args)
    {
        if (args.OriginalSource is DependencyObject element && FindParent<DataGridRow>(element) is not null) OpenSelected(sender, args);
    }

    private static T? FindParent<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element is not null) { if (element is T found) return found; element = VisualTreeHelper.GetParent(element); }
        return null;
    }

    private async void SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        UpdateCommands();
        preview?.Cancel();
        PreviewText.Visibility = Visibility.Collapsed; PreviewImage.Source = null;
        if (FilesGrid.SelectedItem is not BrowserEntry entry)
        { PreviewName.Text = "Select a file"; PreviewInfo.Text = ""; PreviewHint.Text = "Select an image or text file to preview it here."; return; }
        PreviewName.Text = entry.Name;
        PreviewInfo.Text = entry.Kind + (entry.IsDirectory ? "" : " · " + entry.Size) + "\n" + entry.Date;
        PreviewHint.Text = entry.IsDirectory ? "Double-click to open this folder." : "Open to view this file in its Windows app.";
        if (entry.IsDirectory || PreviewColumn.Width.Value == 0) return;
        string ext = Path.GetExtension(entry.Name).ToLowerInvariant();
        bool image = new[] { ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".ico" }.Contains(ext);
        bool text = new[] { ".txt", ".md", ".log", ".json", ".xml", ".csv", ".yaml", ".yml", ".css", ".js", ".ts", ".html", ".cs", ".py", ".ini" }.Contains(ext);
        if (!image && !text) return;
        if (image && entry.Length > 12 * 1024 * 1024) { PreviewHint.Text = "Open this image to view it at full size."; return; }
        using var cancellation = new CancellationTokenSource();
        preview = cancellation;
        try
        {
            var data = await Task.Run(() => storage.Preview(entry, image ? 12 * 1024 * 1024 : 64 * 1024, cancellation.Token), cancellation.Token);
            if (closed || preview != cancellation || cancellation.IsCancellationRequested) return;
            if (image)
            {
                var bitmap = await Task.Run(() =>
                {
                    using var stream = new MemoryStream(data);
                    var result = new BitmapImage(); result.BeginInit(); result.CacheOption = BitmapCacheOption.OnLoad;
                    result.DecodePixelWidth = 600; result.StreamSource = stream; result.EndInit(); result.Freeze(); return result;
                });
                if (closed || preview != cancellation || cancellation.IsCancellationRequested) return;
                PreviewImage.Source = bitmap; PreviewHint.Text = "";
            }
            else
            {
                using var reader = new StreamReader(new MemoryStream(data), Encoding.UTF8, true);
                PreviewText.Text = reader.ReadToEnd(); PreviewText.Visibility = Visibility.Visible;
                PreviewHint.Text = "Read-only preview · first 64 KB";
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { if (!closed && preview == cancellation) PreviewHint.Text = "Preview unavailable. Open the file to view it in its Windows app."; }
        finally { if (preview == cancellation) preview = null; }
    }

    private void CopySelected(object sender, RoutedEventArgs args) => SetClipboard(false);
    private void CutSelected(object sender, RoutedEventArgs args) => SetClipboard(true);
    private const string ClipboardMoveFormat = "FilePoint.Desktop.Move";
    private void SetClipboard(bool move)
    {
        var paths = FilesGrid.SelectedItems.Cast<BrowserEntry>().Select(item => item.Path).ToArray();
        if (paths.Length == 0) return;
        try
        {
            var data = new DataObject(); data.SetData(ClipboardFormat, paths);
            if (move) { data.SetData(ClipboardMoveFormat, Guid.NewGuid().ToString("N")); data.SetData("Preferred DropEffect", new MemoryStream([2, 0, 0, 0])); }
            if (paths.All(path => !path.StartsWith("filepoint:", StringComparison.OrdinalIgnoreCase))) data.SetData(DataFormats.FileDrop, paths);
            Clipboard.SetDataObject(data, true);
            SetStatus($"{paths.Length} items {(move ? "cut" : "copied")}. Open a destination and select Paste.");
        }
        catch (Exception error) { SetStatus(error.Message, true); }
    }

    private async void Paste(object sender, RoutedEventArgs args)
    {
        if (operation is not null) return;
        try
        {
            var data = Clipboard.GetDataObject();
            string[]? paths = data?.GetData(ClipboardFormat) as string[] ?? data?.GetData(DataFormats.FileDrop) as string[];
            if (paths is { Length: > 0 })
            {
                string? move = data?.GetData(ClipboardMoveFormat) as string;
                if (move is null) await Transfer(paths);
                else
                {
                    var destination = Location; bool moved = false;
                    await RunOperation(token => { storage.Move(paths, destination, token); moved = true; return Task.CompletedTask; }, "Items moved.");
                    if (moved && Clipboard.GetData(ClipboardMoveFormat) as string == move) Clipboard.Clear();
                }
            }
            else SetStatus("Copy files in FilePoint Desktop or Windows Explorer first.");
        }
        catch (Exception error) { SetStatus(error.Message, true); }
    }

    private async Task Transfer(string[] paths)
    {
        var destination = Location;
        var progress = new Progress<CopyProgress>(value =>
        {
            if (operation is not null) StatusText.Text = $"Copying {value.Name} · {BrowserEntry.FormatSize(value.Bytes)} · {value.Completed} files completed";
        });
        await RunOperation(token => storage.CopyAsync(paths, destination, progress, token), "Transfer completed.");
    }

    private async Task RunOperation(Func<CancellationToken, Task> action, string success)
    {
        if (operation is not null || connecting) return;
        using var cancellation = new CancellationTokenSource();
        operation = cancellation;
        UpdateCommands();
        refreshTimer.Stop();
        Activity.Visibility = CancelButton.Visibility = Visibility.Visible;
        ConnectionButton.IsEnabled = false;
        StatusText.Foreground = (Brush)FindResource("MutedBrush"); StatusText.Text = "Working…";
        string message = success;
        bool failed = false;
        try { await Task.Run(() => action(cancellation.Token), cancellation.Token); }
        catch (OperationCanceledException) { message = "Cancelled. Completed files were kept; unfinished files were discarded."; }
        catch (Exception error) { failed = true; message = error.Message + " Completed files, if any, were kept."; }
        finally
        {
            operation = null;
            UpdateCommands();
            Activity.Visibility = CancelButton.Visibility = Visibility.Collapsed;
            ConnectionButton.IsEnabled = true;
            if (!closed) { await LoadFolder(); SetStatus(message, failed); }
        }
    }

    private async void CreateFolder(object sender, RoutedEventArgs args)
    {
        if (operation is not null || connecting) return;
        string? name = NameDialog.Ask(this, "New folder", "Folder name", "New folder");
        if (name is null) return;
        var destination = Location;
        await RunOperation(_ => { storage.CreateDirectory(destination, name); return Task.CompletedTask; }, "Folder created.");
    }
    private async void RenameSelected(object sender, RoutedEventArgs args)
    {
        if (operation is not null || connecting || FilesGrid.SelectedItems.Count != 1 || FilesGrid.SelectedItem is not BrowserEntry entry) return;
        string? name = NameDialog.Ask(this, "Rename", "New name", entry.Name);
        if (name is null) return;
        await RunOperation(_ => { storage.Rename(entry, name); return Task.CompletedTask; }, "Item renamed.");
    }
    private async void DeleteSelected(object sender, RoutedEventArgs args)
    {
        if (operation is not null || connecting) return;
        var selected = FilesGrid.SelectedItems.Cast<BrowserEntry>().ToArray();
        if (selected.Length == 0 || MessageBox.Show(this, $"Move {selected.Length} selected item(s) to the Recycle Bin?", "FilePoint Desktop", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        await RunOperation(token => { foreach (var entry in selected) { token.ThrowIfCancellationRequested(); storage.Recycle(entry); } return Task.CompletedTask; }, "Moved to Recycle Bin.");
    }
    private void CancelOperation(object sender, RoutedEventArgs args) { operation?.Cancel(); StatusText.Text = "Cancelling…"; }

    private void FilesDragOver(object sender, DragEventArgs args)
    { args.Effects = operation is null && (args.Data.GetDataPresent(ClipboardFormat) || args.Data.GetDataPresent(DataFormats.FileDrop)) ? DragDropEffects.Copy : DragDropEffects.None; args.Handled = true; }
    private async void FilesDropped(object sender, DragEventArgs args)
    {
        args.Handled = true;
        try
        {
            var paths = args.Data.GetData(ClipboardFormat) as string[] ?? args.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths is { Length: > 0 }) await Transfer(paths);
        }
        catch (Exception error) { SetStatus(error.Message, true); }
    }
    private void DragStarted(object sender, MouseButtonEventArgs args)
    { dragOrigin = args.GetPosition(FilesGrid); canDrag = args.OriginalSource is DependencyObject element && FindParent<DataGridRow>(element) is not null; }
    private void DragMoved(object sender, MouseEventArgs args)
    {
        if (!canDrag || args.LeftButton != MouseButtonState.Pressed) return;
        var position = args.GetPosition(FilesGrid);
        if (Math.Abs(position.X - dragOrigin.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(position.Y - dragOrigin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        canDrag = false;
        var paths = FilesGrid.SelectedItems.Cast<BrowserEntry>().Select(item => item.Path).ToArray();
        if (paths.Length == 0) return;
        var data = new DataObject(); data.SetData(ClipboardFormat, paths);
        if (paths.All(path => !path.StartsWith("filepoint:", StringComparison.OrdinalIgnoreCase))) data.SetData(DataFormats.FileDrop, paths);
        DragDrop.DoDragDrop(FilesGrid, data, DragDropEffects.Copy);
    }

    private void SortFiles(object sender, DataGridSortingEventArgs args)
    {
        args.Handled = true;
        sortMember = args.Column.SortMemberPath;
        sortDirection = args.Column.SortDirection == ListSortDirection.Ascending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        foreach (var column in FilesGrid.Columns) column.SortDirection = null;
        args.Column.SortDirection = sortDirection;
        view.CustomSort = new EntryComparer(sortMember, sortDirection);
    }
    private sealed class EntryComparer(string member, ListSortDirection direction) : IComparer
    {
        public int Compare(object? x, object? y)
        {
            var a = (BrowserEntry)x!; var b = (BrowserEntry)y!;
            if (a.IsDirectory != b.IsDirectory) return a.IsDirectory ? -1 : 1;
            int result = member switch { "Length" => a.Length.CompareTo(b.Length), "Modified" => a.Modified.CompareTo(b.Modified), "Kind" => StringComparer.CurrentCultureIgnoreCase.Compare(a.Kind, b.Kind), _ => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name) };
            return direction == ListSortDirection.Descending ? -result : result;
        }
    }

    private sealed class EntryCollection : ObservableCollection<BrowserEntry>
    {
        internal void Append(IEnumerable<BrowserEntry> batch)
        {
            foreach (var entry in batch) Items.Add(entry);
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }

    private void WindowKeyDown(object sender, KeyEventArgs args)
    {
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        bool alt = Keyboard.Modifiers == ModifierKeys.Alt;
        Key key = args.Key == Key.System ? args.SystemKey : args.Key;
        if (ctrl && key == Key.L) BeginAddressEdit();
        else if (ctrl && key == Key.F) { SearchBox.Focus(); SearchBox.SelectAll(); }
        else if (ctrl && key == Key.T) NewTab(sender, args);
        else if (ctrl && key == Key.W && Tabs.Items.Count > 1) Tabs.Items.Remove(Tabs.SelectedItem);
        else if (alt && key == Key.Left) GoBack(sender, args);
        else if (alt && key == Key.Right) GoForward(sender, args);
        else if (alt && key == Key.Up) GoUp(sender, args);
        else if (key == Key.F5) Refresh(sender, args);
        else return;
        args.Handled = true;
    }
    private void FilesKeyDown(object sender, KeyEventArgs args)
    {
        if (args.OriginalSource is TextBox) return;
        if (args.Key == Key.Enter) OpenSelected(sender, args);
        else if (args.Key == Key.F2) RenameSelected(sender, args);
        else if (args.Key == Key.Delete) DeleteSelected(sender, args);
        else if (Keyboard.Modifiers == ModifierKeys.Control && args.Key == Key.C) CopySelected(sender, args);
        else if (Keyboard.Modifiers == ModifierKeys.Control && args.Key == Key.X) CutSelected(sender, args);
        else if (Keyboard.Modifiers == ModifierKeys.Control && args.Key == Key.V) Paste(sender, args);
        else return;
        args.Handled = true;
    }

    private void ConnectServer(object sender, RoutedEventArgs args)
    {
        if (connecting || operation is not null) return;
        if (!storage.Connected) { ShowConnectionDialog(); return; }
        var menu = new ContextMenu();
        var change = new MenuItem { Header = "Connect another server", Icon = new IconImage { Symbol = "cloud" } };
        change.Click += (_, _) => ShowConnectionDialog();
        menu.Items.Add(change);
        var disconnect = new MenuItem { Header = "Disconnect and forget sign-in", Icon = new IconImage { Symbol = "logout" } };
        disconnect.Click += async (_, _) =>
        {
            if (operation is not null) return;
            try
            {
                SavedConnection.Forget(sessionPath);
                StopSessionTimers();
                loading?.Cancel(); preview?.Cancel();
                storage.Disconnect(); ConnectionButton.ToolTip = "Connect server"; BuildSidebar();
                await Navigate(BrowserLocation.DesktopHome);
            }
            catch (Exception error) { SetStatus(error.Message, true); }
        };
        menu.Items.Add(disconnect);
        menu.PlacementTarget = ConnectionButton; menu.IsOpen = true;
    }

    private async void ShowConnectionDialog()
    {
        if (connecting || operation is not null) return;
        // Stop previews/listings before changing the authenticated connection.
        loading?.Cancel(); preview?.Cancel(); artworkLoading?.Cancel();
        StopSessionTimers();
        var dialog = new ConnectionWindow { Owner = this };
        if (dialog.ShowDialog() == true && dialog.Api is { } api && dialog.Account is { } account)
        {
            storage.Connect(api, account, dialog.Server!);
            StartRememberedSession();
            ConnectionButton.ToolTip = account.Username + " · Server"; BuildSidebar();
            await Navigate(new(null));
        }
        else if (storage.Connected) StartRememberedSession();
    }
}

internal static class NameDialog
{
    internal static string? Ask(Window owner, string title, string label, string initial)
    {
        var window = new Window { Owner = owner, Title = title, Width = 400, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = (Brush)owner.FindResource("WindowBrush"), Foreground = (Brush)owner.FindResource("TextBrush") };
        UiTheme.StyleCaption(window);
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 10) });
        var input = new TextBox { Text = initial };
        panel.Children.Add(input);
        var error = new TextBlock { Foreground = (Brush)owner.FindResource("ErrorBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) };
        panel.Children.Add(error);
        var save = new Button { Content = "Save", IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 15, 0, 0) };
        save.Click += (_, _) => { try { BrowserFiles.ChildPath("C:\\", input.Text); window.DialogResult = true; } catch (Exception ex) { error.Text = ex.Message; } };
        panel.Children.Add(save); window.Content = panel;
        window.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        return window.ShowDialog() == true ? input.Text : null;
    }
}
