using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using FilePoint.Desktop;

internal static class ServerSignInTests
{
    internal static void Live(string homePath)
    {
        var saved = SavedConnection.Load() ?? throw new IOException("No saved Desktop connection is available.");
        using var api = new FilePointApi(new Uri(saved.Address));
        var account = Task.Run(() => api.RestoreAccount(saved)).GetAwaiter().GetResult();
        using var storage = new BrowserStorage();
        storage.Connect(api, account, new Uri(saved.Address).Host);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        UiTheme.Load(app);
        var window = new BrowserWindow(storage, restoreSession: false, homeLayout: HomeLayout.Load(homePath));
        Exception? failure = null;
        window.Loaded += async (_, _) =>
        {
            var heartbeat = Stopwatch.StartNew(); double longest = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
            timer.Tick += (_, _) => { longest = Math.Max(longest, heartbeat.Elapsed.TotalMilliseconds); heartbeat.Restart(); };
            timer.Start();
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                await window.Navigate(new BrowserLocation(null));
                var grid = (DataGrid)window.FindName("FilesGrid");
                Require(grid.Items.Count > 0, "Signed-in server root has visible sources");
                var icons = await Task.Run(() => storage.FolderArtwork(new BrowserLocation(null), CancellationToken.None));
                var entries = grid.Items.Cast<BrowserEntry>().ToArray();
                foreach (var entry in entries)
                    if (icons.TryGetValue(entry.Name, out var image)) entry.SetArtwork(image);
                var peer = (DataGridAutomationPeer)UIElementAutomationPeer.CreatePeerForElement(grid);
                foreach (var entry in entries.Take(8))
                {
                    _ = entry.ToString();
                    var row = new DataGridItemAutomationPeer(entry, peer);
                    foreach (var cell in row.GetChildren() ?? []) _ = cell.GetName();
                }
                await Task.Delay(1500);
                Require(window.IsVisible, "Desktop remains open after loading authenticated server artwork");
                Require(icons.Count > 0, "Live server returned custom folder artwork");
                Console.WriteLine($"Live saved sign-in, {entries.Length} sources, {icons.Count} custom icons and cell automation passed; longest UI heartbeat gap {longest:0} ms.");
            }
            catch (Exception error) { failure = error; }
            finally { timer.Stop(); window.Close(); app.Shutdown(); }
        };
        app.Run(window);
        if (failure is not null) throw failure;
    }

    internal static async Task WorkerArtwork()
    {
        // Server icons are decoded on a worker, then bound to rows on the UI
        // thread. A frozen BitmapFrame still has a thread-affine decoder.
        var artwork = await Task.Run(() => BrowserIcons.Decode(File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Assets", "Place-drive.ico"))));
        var entry = new BrowserEntry("Server drive", "filepoint:///Example", true, 0, DateTime.Now);
        int identity = entry.GetHashCode();
        entry.PropertyChanged += (_, _) => { };
        entry.SetArtwork(artwork);
        Require(entry.GetHashCode() == identity, "Loading artwork and binding notifications preserve the row identity");
        Require(entry.ToString() == entry.DisplayName, "Accessible row names must not stringify worker-created images");

        var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = new[] { entry } };
        grid.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = new Binding(nameof(BrowserEntry.DisplayName)) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Type", Binding = new Binding(nameof(BrowserEntry.Kind)) });
        var window = new Window { Content = grid, Width = 400, Height = 180, ShowInTaskbar = false };
        try
        {
            window.Show(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var peer = (DataGridAutomationPeer)UIElementAutomationPeer.CreatePeerForElement(grid);
            var row = new DataGridItemAutomationPeer(entry, peer);
            var cells = row.GetChildren();
            Require(cells is { Count: > 0 }, "Realized server row exposes accessibility cells");
            foreach (var cell in cells!) _ = cell.GetName();
            window.UpdateLayout();
        }
        finally { window.Close(); }
        Console.WriteLine("Passed worker-decoded server artwork, accessible row names and DataGrid cell automation.");
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
