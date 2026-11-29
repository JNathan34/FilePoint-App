using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FilePoint.Desktop;

internal static class Program
{
    private static int assertions;
    private static string root = "";
    [STAThread]
    private static int Main(string[] args)
    {
        root = Path.Combine(Path.GetTempPath(), "FilePointDesktopTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            if (args.Length == 2 && args[0] == "--icons-only")
            {
                var iconApp = new Application(); UiTheme.Load(iconApp);
                WebControlTests.Run(args[1]); WebAppearanceTests.Run(); IconTests.Run(null); return 0;
            }
            if (args.Contains("--home-preview"))
            {
                var previewApp = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose }; UiTheme.Load(previewApp);
                using var previewStorage = new BrowserStorage(Path.Combine(root, "preview-icons"));
                var previewWindow = new BrowserWindow(previewStorage, restoreSession: false,
                    appearance: new DesktopAppearance { StoragePath = Path.Combine(root, "preview-appearance.json") },
                    homeLayout: HomeLayout.Load(Path.Combine(root, "preview-home.json")));
                previewWindow.Loaded += (_, _) => previewWindow.Title = "Home customisation preview";
                previewApp.Run(previewWindow); return 0;
            }
            if (args.Length == 2 && args[0] == "--apply-update")
            {
                using var current = Process.GetCurrentProcess();
                string executable = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "FilePoint Desktop", "FilePoint.Desktop.exe");
                using var helper = Process.Start(UpdateInstall.CreateStartInfo(Path.GetFullPath(args[1]), executable, current));
                Console.WriteLine($"Started the real MSI update helper: {helper?.Id}");
                return 0;
            }
            if (args.Contains("--server-live")) { ServerSignInTests.Live(Path.Combine(root, "live-home.json")); return 0; }
            if (args.Contains("--session-live")) { SessionTests.Live(); return 0; }
            if (args.Contains("--updates-live")) { UpdateTests.Live().GetAwaiter().GetResult(); return 0; }
            UpdateTests.Run().GetAwaiter().GetResult();
            HomeLayoutTests.Run(root);
            Backend().GetAwaiter().GetResult();
            Ui(args);
            Console.WriteLine($"Passed {assertions} checks.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        finally
        {
            // The absolute target is a unique directory created by this test only.
            if (Path.GetFullPath(root).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase)) Directory.Delete(root, true);
        }
    }

    private static async Task Backend()
    {
        Check(BrowserFiles.Within(@"C:\child", @"C:\"), "Root containment");
        Check(!BrowserFiles.Within(@"C:\ab", @"C:\a"), "Sibling prefix is not containment");
        foreach (string name in new[] { "..", ".", "a/b", "a\\b", "CON.txt", "LPT1", "x.", " x", "x:y" })
            Throws<IOException>(() => BrowserFiles.ChildPath(root, name), "Reject invalid filename " + name);
        var serverHome = BrowserLocation.Parse("filepoint:///");
        string credentialPath = Path.Combine(root, "connection.bin");
        var saved = new SavedConnection("https://test.example/", "fixture.header.signature");
        saved.Save(credentialPath);
        Check(SavedConnection.Load(credentialPath) == saved, "Windows encrypted credential round trip");
        Check(!Encoding.UTF8.GetString(File.ReadAllBytes(credentialPath)).Contains("fixture.header.signature", StringComparison.Ordinal), "Saved token is encrypted on disk");
        Check(serverHome.IsServerHome && serverHome.Parent is null, "Server home parses without null record copy");
        var encoded = new BrowserLocation(null, "My source", "/A + B/文.txt");
        Check(BrowserLocation.Parse(encoded.Address) == encoded, "Remote paths round-trip Unicode and reserved characters");
        Check(encoded.Parent!.RemotePath == "/A + B", "Remote parent");
        Check(new BrowserLocation(null, "My source").Parent!.IsServerHome, "Source parent is server home");
        Throws<IOException>(() => BrowserLocation.Parse("filepoint:///source/A%2FB"), "Reject encoded child traversal");
        string source = Path.Combine(root, "source"), destination = Path.Combine(root, "destination");
        Directory.CreateDirectory(source); Directory.CreateDirectory(destination);
        string original = Path.Combine(source, "notes.txt");
        await File.WriteAllTextAsync(original, "Local and server round trip ✓");
        Directory.CreateDirectory(Path.Combine(source, "nested"));
        await File.WriteAllTextAsync(Path.Combine(source, "nested", "child.txt"), "child");
        await BrowserFiles.CopyAsync([original, Path.Combine(source, "nested")], destination, null, CancellationToken.None);
        Check(await File.ReadAllTextAsync(Path.Combine(destination, "notes.txt")) == await File.ReadAllTextAsync(original), "Local copy retains content");
        Check(File.Exists(Path.Combine(destination, "nested", "child.txt")), "Recursive directory copy");
        await ThrowsAsync<IOException>(() => BrowserFiles.CopyAsync([original], destination, null, CancellationToken.None), "Never overwrite existing destination");
        await ThrowsAsync<IOException>(() => BrowserFiles.CopyAsync([source], Path.Combine(source, "nested"), null, CancellationToken.None), "Reject recursive self copy");
        string large = Path.Combine(source, "large.bin");
        await File.WriteAllBytesAsync(large, new byte[4 * 1024 * 1024]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await ThrowsAsync<OperationCanceledException>(() => BrowserFiles.CopyAsync([large], destination, null, cancellation.Token), "Cancelled transfer");
        Check(!File.Exists(Path.Combine(destination, "large.bin")) && !Directory.GetFiles(destination, "*.partial").Any(), "Cancellation leaves no incomplete final file");
        using var cancelLocal = new CancellationTokenSource();
        await ThrowsAsync<OperationCanceledException>(() => BrowserFiles.CopyAsync([large], destination, new InlineProgress(_ => cancelLocal.Cancel()), cancelLocal.Token), "Cancel active local copy");
        Check(!File.Exists(Path.Combine(destination, "large.bin")) && !Directory.GetFiles(destination, "*.partial").Any(), "Active local cancellation removes partial bytes");

        using var storage = new BrowserStorage(Path.Combine(root, "storage-icon-cache"));
        var localEntries = storage.Enumerate(new(source), false, CancellationToken.None).ToArray();
        Check(localEntries.Any(item => item.Name == "notes.txt") && localEntries.Any(item => item.IsDirectory), "Offline local enumeration");
        var hidden = Path.Combine(source, "hidden.txt"); File.WriteAllText(hidden, "hidden"); File.SetAttributes(hidden, FileAttributes.Hidden);
        File.WriteAllText(Path.Combine(source, ".settings.txt"), "dot file");
        Check(!storage.Enumerate(new(source), false, CancellationToken.None).Any(item => item.Name == ".settings.txt") && storage.Enumerate(new(source), true, CancellationToken.None).Any(item => item.Name == ".settings.txt"), "Hidden items includes dot-prefixed names");
        Check(!storage.Enumerate(new(source), false, CancellationToken.None).Any(item => item.Name == "hidden.txt"), "Hide hidden files");
        Check(storage.Enumerate(new(source), true, CancellationToken.None).Any(item => item.Name == "hidden.txt"), "Show hidden files");
        storage.CreateDirectory(new(source), "Created");
        Check(Directory.Exists(Path.Combine(source, "Created")), "Create local directory");
        storage.Rename(localEntries.First(item => item.Name == "notes.txt"), "renamed.txt");
        original = Path.Combine(source, "renamed.txt");
        Check(File.Exists(original), "Rename local file");

        string moveFrom = Path.Combine(root, "move-from"), moveTo = Path.Combine(root, "move-to");
        Directory.CreateDirectory(moveFrom); Directory.CreateDirectory(moveTo);
        string moving = Path.Combine(moveFrom, "move.txt"); File.WriteAllText(moving, "Keep my contents");
        storage.Move([moving], new(moveTo), CancellationToken.None);
        Check(!File.Exists(moving) && File.ReadAllText(Path.Combine(moveTo, "move.txt")) == "Keep my contents", "Cut/Paste atomically moves the file and retains its content");
        File.WriteAllText(moving, "Retain the source on collision");
        Throws<IOException>(() => storage.Move([moving], new(moveTo), CancellationToken.None), "Move refuses an existing destination");
        Check(File.ReadAllText(moving) == "Retain the source on collision" && File.ReadAllText(Path.Combine(moveTo, "move.txt")) == "Keep my contents", "Failed move preserves both files");
        string movingFolder = Path.Combine(moveFrom, "folder"); Directory.CreateDirectory(movingFolder);
        Directory.CreateDirectory(Path.Combine(movingFolder, "child"));
        Throws<IOException>(() => storage.Move([movingFolder], new(Path.Combine(movingFolder, "child")), CancellationToken.None), "Move refuses a folder inside itself");
        storage.Move([movingFolder], new(moveTo), CancellationToken.None);
        Check(Directory.Exists(Path.Combine(moveTo, "folder", "child")), "Cut/Paste atomically moves directory trees");

        var handler = new ServerFixture();
        var api = new FilePointApi(new Uri("https://filepoint.example"), handler);
        Check(api.Login("user", "secret", "") == "test.header.signature", "Server sign-in");
        var account = api.GetAccount();
        storage.Connect(api, account, "filepoint.example");
        var server = new BrowserLocation(null, "Test source");
        Check(storage.WebLink(new(null, "Test source", "/A + B/文.txt")).AbsoluteUri == "https://filepoint.example/files/Test%20source/A%20%2B%20B/%E6%96%87.txt", "Share link escapes source and path and contains no login credentials");
        Throws<IOException>(() => storage.Move([moving], server, CancellationToken.None), "Cross-source Cut/Paste retains its source rather than copying and deleting");
        Check(storage.Enumerate(new(Local: null), false, CancellationToken.None).Single().Name == "Test source", "Scoped source listing");
        Check(storage.Enumerate(server, false, CancellationToken.None).Single().Name == "remote.txt", "Remote listing");
        var reports = new InlineProgress(_ => { });
        await storage.CopyAsync([original], server, reports, CancellationToken.None);
        Check(Encoding.UTF8.GetString(handler.Files["/renamed.txt"]) == await File.ReadAllTextAsync(original), "Direct server upload commits original content");
        string downloads = Path.Combine(root, "downloads"); Directory.CreateDirectory(downloads);
        await storage.CopyAsync([server.Child("remote.txt").Address], new(downloads), reports, CancellationToken.None);
        Check(File.ReadAllText(Path.Combine(downloads, "remote.txt")) == "Server text ✓", "Direct server download");
        await storage.CopyAsync([Path.Combine(source, "nested")], server, reports, CancellationToken.None);
        Check(handler.Files.ContainsKey("/nested/child.txt"), "Recursive server upload");
        await storage.CopyAsync([server.Child("nested").Address], new(downloads), reports, CancellationToken.None);
        Check(File.ReadAllText(Path.Combine(downloads, "nested", "child.txt")) == "child", "Recursive server download");
        storage.CreateDirectory(server, "Server copy");
        await storage.CopyAsync([server.Child("remote.txt").Address], server.Child("Server copy"), reports, CancellationToken.None);
        Check(handler.Files.ContainsKey("/Server copy/remote.txt"), "Server-to-server copy");
        var artwork = storage.FolderArtwork(server, CancellationToken.None);
        Check(artwork.ContainsKey("nested") && artwork["nested"].IsFrozen, "Server Material folder artwork renders as a reusable frozen image");
        Check(artwork["Server copy"] is BitmapSource { PixelWidth: > 0 }, "Custom server ICO artwork decodes");
        string cacheDirectory = Path.Combine(root, "persistent-icons");
        var choice = new IconChoice(null, "/__foldericons/icon?source=Test&path=Folder&v=1");
        int initialRequests = handler.IconRequests;
        byte[] cachedIcon = new FolderIcons(cacheDirectory).Load(choice, api);
        Check(handler.IconRequests == initialRequests + 1, "Custom artwork downloaded once");
        Check(new FolderIcons(cacheDirectory).Load(choice, api).SequenceEqual(cachedIcon)
            && handler.IconRequests == initialRequests + 1, "New app instance reuses disk artwork without HTTP");
        new FolderIcons(cacheDirectory).Load(choice with { Url = choice.Url + "2" }, api);
        Check(handler.IconRequests == initialRequests + 2, "Updated icon URL bypasses old cache");
        foreach (string cacheFile in Directory.GetFiles(cacheDirectory)) File.SetLastWriteTimeUtc(cacheFile, DateTime.UtcNow.AddDays(-2));
        new FolderIcons(cacheDirectory).Load(choice, api);
        Check(handler.IconRequests == initialRequests + 3, "Expired custom artwork refreshes");
        foreach (string cacheFile in Directory.GetFiles(cacheDirectory)) File.WriteAllBytes(cacheFile, [1, 2, 3]);
        new FolderIcons(cacheDirectory).Load(choice, api);
        Check(handler.IconRequests == initialRequests + 4, "Damaged artwork cache recovers");
        new FolderIcons(Path.Combine(root, "another-account")).Load(choice, api);
        Check(handler.IconRequests == initialRequests + 5, "Account caches do not share custom artwork");
        await ThrowsAsync<IOException>(() => storage.CopyAsync([original], server, reports, CancellationToken.None), "Remote conflicts never overwrite");
        var remote = storage.Enumerate(server, false, CancellationToken.None).First(item => item.Name == "remote.txt");
        Check(Encoding.UTF8.GetString(await Task.Run(() => storage.Preview(remote, 6, CancellationToken.None))) == "Server", "Remote preview uses bounded byte range");
        storage.Rename(remote, "other.txt");
        Check(handler.Files.ContainsKey("/other.txt") && !handler.Files.ContainsKey("/remote.txt"), "Server rename");
        storage.Recycle(storage.Enumerate(server, false, CancellationToken.None).First(item => item.Name == "other.txt"));
        Check(!handler.Files.ContainsKey("/other.txt") && handler.Recycled, "Server recycle response verified");
        using var cancelUpload = new CancellationTokenSource();
        await ThrowsAsync<OperationCanceledException>(() => storage.CopyAsync([large], server, new InlineProgress(_ => cancelUpload.Cancel()), cancelUpload.Token), "Cancel active server upload");
        Check(handler.Cancelled && !handler.Files.ContainsKey("/large.bin"), "Cancelled upload aborts server transaction");
        Check(handler.Uploads.Count == 0, "No abandoned server transactions");
        Console.WriteLine("Passed file safety and simulated authenticated server integration.");
    }

    private static void Ui(string[] args)
    {
        string folder = Path.Combine(root, "large-folder"); Directory.CreateDirectory(folder);
        for (int i = 0; i < 10000; i++) File.WriteAllText(Path.Combine(folder, $"file-{i:D5}.txt"), "Preview content");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        UiTheme.Load(app);
        WebAppearanceTests.Run();
        WebControlTests.Run();
        int iconSnapshot = Array.IndexOf(args, "--render");
        IconTests.Run(iconSnapshot >= 0 ? Path.ChangeExtension(args[iconSnapshot + 1], ".icons.png") : null);
        using var storage = new BrowserStorage(Path.Combine(root, "storage-icon-cache"));
        var window = new BrowserWindow(storage, restoreSession: false, appearance: new DesktopAppearance { StoragePath = Path.Combine(root, "appearance.json") }, homeLayout: HomeLayout.Load(Path.Combine(root, "home.json")));
        Exception? failure = null;
        window.Loaded += async (_, _) =>
        {
            try
            {
                await GlassBackdropTests.Run(window);
                WebControlTests.Controls(window);
                SessionTests.Run(root);
                await SessionTests.Reconnect(window, root);
                await ServerSignInTests.WorkerArtwork();
                await SidebarTests.Run(Path.Combine(root, "sidebar-home.json"));
                int editorSnapshot = Array.IndexOf(args, "--render-home-editor");
                await HomeLayoutTests.Editor(window, Path.Combine(root, "editor-home.json"), editorSnapshot >= 0 ? args[editorSnapshot + 1] : null);
                var clock = Stopwatch.StartNew();
                await window.Navigate(new(folder));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var grid = (DataGrid)window.FindName("FilesGrid");
                Check(grid.Items.Count == 10000, "UI loads 10,000 file rows");
                window.UpdateLayout();
                int realized = Enumerable.Range(0, 10000).Count(i => grid.ItemContainerGenerator.ContainerFromIndex(i) is not null);
                Check(realized < 100, "Large directory keeps fewer than 100 row visuals");
                Console.WriteLine($"10,000 files: {clock.ElapsedMilliseconds} ms; {realized} realized rows; process working set {Environment.WorkingSet / (1024 * 1024)} MB.");
                var search = (TextBox)window.FindName("SearchBox");
                search.Text = "file-00042";
                Check(grid.Items.Count == 1, "Folder search filters visible list");
                search.Clear();
                foreach (int width in new[] { 720, 1180, 1440 })
                {
                    window.Width = width;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    window.UpdateLayout();
                    Check(((Border)window.FindName("AddressSurface")).ActualWidth > 150, $"Usable breadcrumb address at {width}px");
                    Check(grid.ActualWidth > 450, $"File list remains beside the sidebar at {width}px");
                    Check(Descendants(grid).OfType<ScrollViewer>().First().ComputedHorizontalScrollBarVisibility != Visibility.Visible,
                        $"File list fits without horizontal scrolling at {width}px");
                    var headers = Descendants(grid).OfType<System.Windows.Controls.Primitives.DataGridColumnHeader>().Where(header => header.Column is { Visibility: Visibility.Visible }).ToArray();
                    var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(0);
                    var cells = Descendants(row).OfType<DataGridCell>().ToArray();
                    foreach (var header in headers)
                    {
                        var cell = cells.Single(cell => cell.Column == header.Column);
                        Check(Math.Abs(header.TranslatePoint(new Point(), grid).X - cell.TranslatePoint(new Point(), grid).X) <= 1,
                            $"Header and row column align at {width}px");
                    }
                    var firstCell = cells[0];
                    var beforeSelection = firstCell.TranslatePoint(new Point(), grid);
                    row.IsSelected = true; window.UpdateLayout();
                    Check(firstCell.TranslatePoint(new Point(), grid) == beforeSelection, "Selecting a row does not shift its columns");
                    row.IsSelected = false;
                }
                window.Width = 1180;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                grid.SelectedIndex = 42;
                var preview = (System.Windows.Controls.ColumnDefinition)window.FindName("PreviewColumn");
                preview.Width = new GridLength(270);
                grid.SelectedIndex = 43;
                await Task.Delay(350);
                Check(((TextBox)window.FindName("PreviewText")).Text == "Preview content", "Live text preview");
                await window.Navigate(new(Path.Combine(root, "destination")));
                Check(grid.Items.Count == 2, "Navigation replaces previous list");
                await window.Navigate(new(folder));
                string added = Path.Combine(folder, "watcher-added.txt"); File.WriteAllText(added, "new");
                for (int attempt = 0; attempt < 30 && grid.Items.Count != 10001; attempt++) await Task.Delay(100);
                Check(grid.Items.Count == 10001, "Local changes refresh automatically");
                int snapshot = Array.IndexOf(args, "--render");
                if (snapshot >= 0)
                {
                    preview.Width = new GridLength(0);
                    await window.Navigate(BrowserLocation.DesktopHome);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); window.UpdateLayout();
                    Check(((ScrollViewer)window.FindName("Dashboard")).Visibility == Visibility.Visible, "Home shows the dashboard rather than a file table");
                    var homeButton = (Button)window.FindName("HomeButton");
                    homeButton.Focus(); window.UpdateLayout();
                    Check(((SolidColorBrush)homeButton.Background).Color.A == 0, "Home has no permanent highlight when the dashboard is active");
                    var frame = (Border)homeButton.Template.FindName("Frame", homeButton);
                    Check(((SolidColorBrush)frame.BorderBrush).Color.A == 0 && homeButton.FocusVisualStyle is not null,
                        "Button focus leaves the mouse border neutral while preserving keyboard focus visuals");
                    Check(window.HomePanel("drives").Children.Count > 0, "Home has real drive cards");
                    Check(window.HomePanel("folders").Children.Count >= 4, "Home includes local folder cards");
                    Check(((Image)window.FindName("WallpaperImage")).Source is not null, "Web wallpaper loads from the bundled asset");
                    Check(((TreeView)window.FindName("Sidebar")).Items.Count > 0, "Expandable navigation is mounted");
                    window.Width = 1180; window.Height = 760;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); window.UpdateLayout();
                    Render(Path.ChangeExtension(args[snapshot + 1], ".home.png"));
                    string sample = Path.Combine(root, "Workspace");
                    Directory.CreateDirectory(sample);
                    foreach (string name in new[] { "Documents", "Downloads", "Photos", "Projects" }) Directory.CreateDirectory(Path.Combine(sample, name));
                    File.WriteAllText(Path.Combine(sample, "Project notes.md"), "# Project notes\n\nKeep everything in one place.\n\nLocal files and your FilePoint server,\nwith room to focus on your work.");
                    File.WriteAllText(Path.Combine(sample, "Settings.json"), "{\n  \"view\": \"details\"\n}");
                    File.WriteAllText(Path.Combine(sample, "Budget.csv"), "Item,Amount\nExample,250\n");
                    await window.Navigate(new(sample));
                    var crumbs = (StackPanel)window.FindName("Breadcrumbs");
                    var parentButton = crumbs.Children.OfType<Button>().Single(button => button.Tag is BrowserLocation location && location.Local == root);
                    parentButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await WaitFor(() => ((TextBox)window.FindName("AddressBox")).Text == root && grid.Items.Cast<BrowserEntry>().Any(entry => entry.Name == "Workspace"));
                    Check(grid.Items.Cast<BrowserEntry>().Any(entry => entry.Name == "Workspace"), "Clicking a breadcrumb navigates to the actual parent directory");
                    ((Button)window.FindName("BackButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await WaitFor(() => ((TextBox)window.FindName("AddressBox")).Text == sample && grid.Items.Count == 7);
                    Check(grid.Items.Count == 7, "Breadcrumb navigation participates in Back history");
                    var addressSurface = (Border)window.FindName("AddressSurface");
                    addressSurface.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
                    Check(((TextBox)window.FindName("AddressBox")).Visibility == Visibility.Visible, "Clicking the address background exposes the editable full path");
                    ((TextBox)window.FindName("AddressBox")).RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, Key.Escape) { RoutedEvent = Keyboard.KeyDownEvent });
                    Check(crumbs.Visibility == Visibility.Visible, "Escape returns to breadcrumbs without navigating");
                    var tree = (TreeView)window.FindName("Sidebar");
                    var computer = (TreeViewItem)tree.Items[0];
                    var drive = computer.Items.OfType<TreeViewItem>().Single(item => item.Tag is BrowserLocation { Local: "C:\\" });
                    drive.IsExpanded = true;
                    await WaitFor(() => drive.Items.OfType<TreeViewItem>().Any(item => item.Tag is BrowserLocation));
                    Check(drive.Items.OfType<TreeViewItem>().Any(item => item.Tag is BrowserLocation location && location.Name.Equals("Users", StringComparison.OrdinalIgnoreCase)), "Expanding a drive loads its actual folder children");
                    drive.IsExpanded = false;
                    grid.SelectedItem = grid.Items.Cast<BrowserEntry>().Single(item => item.Name == "Project notes.md");
                    await Task.Delay(250);
                    window.Width = 1180; window.Height = 760; window.UpdateLayout();
                    Check(Descendants(grid).OfType<ScrollViewer>().First().ComputedHorizontalScrollBarVisibility != Visibility.Visible,
                        "Normal-width file list does not show an unnecessary horizontal scrollbar");
                    Render(args[snapshot + 1]);
                    preview.Width = new GridLength(280);
                    grid.SelectedItem = grid.Items.Cast<BrowserEntry>().First(entry => entry.IsDirectory);
                    grid.SelectedItem = grid.Items.Cast<BrowserEntry>().Single(entry => entry.Name == "Project notes.md");
                    await Task.Delay(250); window.UpdateLayout();
                    Check(((TextBox)window.FindName("PreviewText")).Text.StartsWith("# Project notes", StringComparison.Ordinal), "Preview remains functional after navigating Home");
                    Render(Path.ChangeExtension(args[snapshot + 1], ".preview.png"));
                    preview.Width = new GridLength(220);
                    window.Width = 720;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); window.UpdateLayout();
                    Check(grid.Columns[1].Visibility == Visibility.Collapsed && grid.ActualWidth > 200, "Compact preview retains names and sizes without a drawer");
                    Check(grid.Columns.Where(column => column.Visibility == Visibility.Visible).Sum(column => column.ActualWidth) <= grid.ActualWidth - 4, "Compact preview keeps Size inside the viewport");
                    Check(Descendants(grid).OfType<ScrollViewer>().First().ComputedHorizontalScrollBarVisibility != Visibility.Visible,
                        "Compact preview fits without horizontal scrolling");
                    Render(Path.ChangeExtension(args[snapshot + 1], ".compact.png"));
                    preview.Width = new GridLength(0);
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); window.UpdateLayout();
                    Render(Path.ChangeExtension(args[snapshot + 1], ".compact-no-preview.png"));
                    var more = (Button)window.FindName("ConnectionButton");
                    more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    more.ContextMenu.Items.OfType<MenuItem>().Single(item => item.Header.ToString() == "Transparency effects").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    more.ContextMenu.IsOpen = false;
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    Check(((SolidColorBrush)window.FindResource("ContentBrush")).Color.A == 255, "Transparency can be turned off without changing the layout");
                    Check(window.Resources["GlassWallpaper"] is null, "Opaque appearance removes the glass backdrop");
                    Check(window.Resources["HomeGlassWallpaper"] is null && ((SolidColorBrush)window.FindResource("HomeCardBrush")).Color.A == 255,
                        "Turning transparency off also removes Home card glass");
                    Check(File.Exists(Path.Combine(root, "appearance.json")), "Appearance preferences save to the configured local file");
                    more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    more.ContextMenu.Items.OfType<MenuItem>().Single(item => item.Header.ToString() == "Transparency effects").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    more.ContextMenu.IsOpen = false;
                    Check(((SolidColorBrush)window.FindResource("ContentBrush")).Color.A < 255, "Transparency can be restored immediately");

                    void Render(string fileName)
                    {
                        var content = (FrameworkElement)window.Content;
                        var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                        bitmap.Render(window); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        using var output = File.Create(fileName); encoder.Save(output);
                    }
                    static async Task WaitFor(Func<bool> condition)
                    {
                        for (int attempt = 0; attempt < 40 && !condition(); attempt++) await Task.Delay(50);
                        if (!condition()) throw new InvalidOperationException("The expected UI navigation did not finish.");
                    }
                }
                Check(window.FontFamily.Source.Contains("#Roboto", StringComparison.Ordinal) &&
                    new Typeface(window.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var face) && face.FamilyNames.Values.Any(name => name.Contains("Roboto", StringComparison.Ordinal)),
                    "FilePoint Web Roboto font resolves from bundled resources");
                Check(((Button)window.FindName("SettingsButton")).IsVisible, "Visible Settings gear beside Search");
                var settingsPreferences = new UpdatePreferences(Path.Combine(root, "update-ui.json"));
                using (var settings = new SettingsScope(new UpdateWindow(window,
                    new GitHubUpdate(new Version(9, 0, 0), "test.msi", 1, new string('0', 64)),
                    _ => { }, settingsPreferences, settingsPreferences.Configure)))
                {
                    settings.Window.Show(); settings.Window.UpdateLayout();
                    var toggle = Descendants(settings.Window).OfType<CheckBox>().Single();
                    Check(toggle.IsChecked == true, "Update setting defaults to automatic checks");
                    toggle.IsChecked = false; toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Check(!new UpdatePreferences(Path.Combine(root, "update-ui.json")).AutomaticChecks, "Settings checkbox persists");
                    Check(Descendants(settings.Window).OfType<Button>().Any(button => button.Content?.ToString() == "Update and restart"), "One-click update action");
                    int updateSnapshot = Array.IndexOf(args, "--render-updates");
                    if (updateSnapshot >= 0)
                    {
                        var content = (FrameworkElement)settings.Window.Content;
                        var bitmap = new RenderTargetBitmap((int)settings.Window.ActualWidth, (int)settings.Window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                        bitmap.Render(settings.Window); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                        using var output = File.Create(args[updateSnapshot + 1]); encoder.Save(output);
                    }
                }
                Console.WriteLine("Passed native UI, responsive geometry, virtualized rows, previews, navigation and filesystem watcher.");
            }
            catch (Exception error) { failure = error; }
            finally { window.Close(); app.Shutdown(); }
        };
        app.Run(window);
        if (failure is not null) throw failure;
    }

    private sealed class SettingsScope(UpdateWindow window) : IDisposable
    {
        internal UpdateWindow Window => window;
        public void Dispose() => window.Close();
    }

    private static void Check(bool value, string description) { if (!value) throw new InvalidOperationException(description); Interlocked.Increment(ref assertions); }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
    private static void Throws<T>(Action action, string description) where T : Exception { try { action(); } catch (T) { assertions++; return; } throw new InvalidOperationException(description); }
    private static async Task ThrowsAsync<T>(Func<Task> action, string description) where T : Exception { try { await action(); } catch (T) { assertions++; return; } throw new InvalidOperationException(description); }
    private sealed class InlineProgress(Action<CopyProgress> action) : IProgress<CopyProgress> { public void Report(CopyProgress value) => action(value); }

    private sealed class ServerFixture : HttpMessageHandler
    {
        internal Dictionary<string, byte[]> Files { get; } = new() { ["/remote.txt"] = Encoding.UTF8.GetBytes("Server text ✓") };
        internal Dictionary<string, (string Path, MemoryStream Data)> Uploads { get; } = [];
        private readonly HashSet<string> directories = ["/"];
        internal bool Cancelled, Recycled;
        internal int IconRequests;
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => Handle(request);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(Handle(request));
        private HttpResponseMessage Handle(HttpRequestMessage request)
        {
            var uri = request.RequestUri!;
            var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(part => part.Split('=', 2)).ToDictionary(pair => pair[0], pair => Uri.UnescapeDataString(pair[1]));
            string Value(string key) => query.GetValueOrDefault(key, "");
            string endpoint = uri.AbsolutePath;
            if (endpoint == "/api/auth/login") return new(HttpStatusCode.OK) { Content = new StringContent("test.header.signature") };
            Check(request.Headers.Authorization?.Parameter == "test.header.signature", "Authenticated server request");
            if (endpoint == "/api/users") return Json(new { username = "user", scopes = new[] { new { name = "Test source", scope = "/" } }, admin = true });
            if (endpoint == "/__foldericons/icons") return Json(new { icons = new Dictionary<string, object>
            {
                ["nested"] = new { material = "folder" },
                ["Server copy"] = new { url = "/__foldericons/icon?source=Test%20source&path=Server%20copy" }
            } });
            if (endpoint == "/__foldericons/icon") { IconRequests++; return new(HttpStatusCode.OK) { Content = new ByteArrayContent(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "FilePoint.ico"))) }; }
            if (endpoint == "/api/resources" && request.Method == HttpMethod.Get)
            {
                string parent = Value("path").TrimEnd('/') + "/";
                return Json(new
                {
                    folders = directories.Where(path => path.StartsWith(parent, StringComparison.Ordinal) && path != parent && !path[parent.Length..].Contains('/'))
                        .Select(path => new { name = path[parent.Length..], size = 0, modified = DateTimeOffset.UtcNow, hidden = false }).ToArray(),
                    files = Files.Where(pair => pair.Key.StartsWith(parent, StringComparison.Ordinal) && !pair.Key[parent.Length..].Contains('/'))
                        .Select(pair => new { name = pair.Key[parent.Length..], size = pair.Value.Length, modified = DateTimeOffset.UtcNow, hidden = false }).ToArray()
                });
            }
            if (endpoint == "/api/resources" && request.Method == HttpMethod.Delete)
            {
                string path = Value("path"); Files.Remove(path); Recycled = true;
                return Json(new { recycled = new[] { new { id = "recycled-id", source = Value("source"), path, name = path.Trim('/'), isDir = false, deletedAt = DateTimeOffset.UtcNow } } });
            }
            if (endpoint == "/api/resources/download")
            {
                byte[] bytes = Files[Value("file")];
                if (request.Method == HttpMethod.Head) return new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
                var range = request.Headers.Range?.Ranges.Single();
                if (range is null) return new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
                var response = new HttpResponseMessage(HttpStatusCode.PartialContent) { Content = new ByteArrayContent(bytes.Skip((int)range.From!).Take((int)(range.To! - range.From! + 1)).ToArray()) };
                response.Content.Headers.ContentRange = new ContentRangeHeaderValue(range.From!.Value, range.To!.Value, bytes.Length);
                return response;
            }
            if (endpoint == "/__foldericons/native-files")
            {
                if (request.Method == HttpMethod.Post && Value("mode") == "directory")
                { if (!directories.Add(Value("path"))) return new(HttpStatusCode.Conflict); return Json(new { }); }
                if (request.Method == HttpMethod.Post && Value("mode") == "create")
                {
                    if (Files.ContainsKey(Value("path"))) return new(HttpStatusCode.Conflict);
                    string id = Guid.NewGuid().ToString("N"); Uploads.Add(id, (Value("path"), new MemoryStream()));
                    return Json(new { upload = id, length = 0, revision = "new" });
                }
                if (request.Method == HttpMethod.Put)
                { byte[] data = request.Content!.ReadAsByteArrayAsync().GetAwaiter().GetResult(); Uploads[Value("upload")].Data.Write(data); return Json(new { }); }
                if (request.Method == HttpMethod.Patch)
                {
                    var upload = Uploads[Value("upload")]; byte[] data = upload.Data.ToArray(); Files.Add(upload.Path, data); Uploads.Remove(Value("upload"));
                    return Json(new { length = data.Length, revision = "saved" });
                }
                if (request.Method == HttpMethod.Delete) { Uploads.Remove(Value("upload")); Cancelled = true; return Json(new { }); }
                if (request.Method == HttpMethod.Post && Value("mode") == "rename")
                { byte[] data = Files[Value("path")]; Files.Remove(Value("path")); Files.Add(Value("destination"), data); return Json(new { length = data.Length, revision = "renamed" }); }
            }
            throw new InvalidOperationException("Unexpected fixture request: " + request.Method + " " + uri);
        }
        private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };
    }
}
