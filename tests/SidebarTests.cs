using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FilePoint.Desktop;

internal static class SidebarTests
{
    internal static async Task Run(string homePath)
    {
        using var storage = new BrowserStorage();
        var api = new FilePointApi(new Uri("https://filepoint.example"), new HomeFixture());
        api.UseToken("test.header.signature");
        storage.Connect(api, new Account("test", [new("Home", "/"), new("Server drive", "/")], true, null), "filepoint.example");
        var window = new BrowserWindow(storage, restoreSession: false, homeLayout: HomeLayout.Load(homePath));
        try
        {
            window.Show();
            var sidebar = (TreeView)window.FindName("Sidebar");
            Require(sidebar.Items.Count == 2, "Only This PC and FilePoint server are top-level sections");
            var computer = (TreeViewItem)sidebar.Items[0];
            var server = (TreeViewItem)sidebar.Items[1];
            Require(AutomationProperties.GetName(computer) == "This PC" && AutomationProperties.GetName(server) == "FilePoint server", "Local and server sections have clear names");
            Require(computer.Items.Count > 0 && server.Items.Count > 0, "Both sections contain expandable children");
            await Until(() => server.Items.OfType<TreeViewItem>().Any(item => AutomationProperties.GetName(item) == "Documents"));
            Require(server.Items.OfType<TreeViewItem>().Count(item => AutomationProperties.GetName(item) == "Server drive") == 1, "Home shortcuts and explicit scopes do not duplicate a server drive");
            Require(sidebar.Items.OfType<TreeViewItem>().All(item => AutomationProperties.GetName(item) != "Home"), "No redundant Home folder in Navigation");
            Require(((Button)window.FindName("HomeButton")).IsVisible, "Top-left Home button remains available");
            var drive = server.Items.OfType<TreeViewItem>().Single(item => AutomationProperties.GetName(item) == "Server drive");
            computer.IsExpanded = false; server.IsExpanded = false; window.UpdateLayout();
            Require(!computer.IsExpanded && !server.IsExpanded, "Both main sections collapse independently");
            server.IsExpanded = true;
            await Until(() => Descendants(drive).OfType<Image>().Any(image => ReferenceEquals(image.ReadLocalValue(Image.SourceProperty), BrowserIcons.ContentSymbol("hard_drive"))));
            drive.IsExpanded = true;
            await Until(() => drive.Items.OfType<TreeViewItem>().Any(item => AutomationProperties.GetName(item) == "Nested"));
            var child = drive.Items.OfType<TreeViewItem>().Single(item => AutomationProperties.GetName(item) == "Nested");
            await Until(() => Descendants(child).OfType<Image>().Any(image => ReferenceEquals(image.ReadLocalValue(Image.SourceProperty), BrowserIcons.ContentSymbol("person"))));
            var scoped = await Task.Run(() => storage.FolderArtwork(new BrowserLocation(null), CancellationToken.None));
            Require(ReferenceEquals(scoped["Server drive"], BrowserIcons.ContentSymbol("hard_drive")), "Direct source and sidebar use the same server icon");
            Require(ReferenceEquals(scoped["Connected devices"], BrowserIcons.Place("device")), "Connected devices uses the web device artwork rather than a folder");
            foreach (int width in new[] { 720, 1180 })
            {
                window.Width = width; await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); window.UpdateLayout();
                var parentRow = (Border)drive.Template.FindName("Row", drive);
                var childRow = (Border)child.Template.FindName("Row", child);
                var parentBounds = parentRow.TransformToAncestor(sidebar).TransformBounds(new Rect(parentRow.RenderSize));
                var childBounds = childRow.TransformToAncestor(sidebar).TransformBounds(new Rect(childRow.RenderSize));
                Require(childBounds.X > parentBounds.X && childBounds.Y >= parentBounds.Bottom,
                    "Nested rows retain indentation and do not overlap their parent's hover surface");
                var before = childRow.RenderSize;
                child.IsSelected = true; window.UpdateLayout();
                Require(childRow.RenderSize == before && parentRow.ActualHeight == 26,
                    "Selection keeps row geometry fixed at both sidebar widths");
                child.IsSelected = false;
            }
        }
        finally { window.Close(); }
        Console.WriteLine("Passed grouped local/server navigation, independent expansion, retained Home button and stable nested-row geometry at 720/1180px.");
    }

    private static async Task Until(Func<bool> condition)
    {
        for (int attempt = 0; attempt < 60 && !condition(); attempt++) await Task.Delay(50);
        Require(condition(), "Server sidebar finished loading");
    }
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private static System.Collections.Generic.IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child = VisualTreeHelper.GetChild(parent, index); yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }

    private sealed class HomeFixture : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) => Reply(request);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(Reply(request));
        private static HttpResponseMessage Reply(HttpRequestMessage request)
        {
            Require(request.Headers.Authorization?.Parameter == "test.header.signature", "Server navigation stays authenticated");
            object response;
            if (request.RequestUri!.AbsolutePath == "/__foldericons/icons")
                response = new { icons = new System.Collections.Generic.Dictionary<string, object> { ["Server drive"] = new { material = "hard_drive" }, ["Nested"] = new { material = "person" } }, storage = new System.Collections.Generic.Dictionary<string, object> { ["Connected devices"] = new { category = "folder", total = 1000000, free = 1000000 } } };
            else if (request.RequestUri.AbsolutePath == "/api/resources")
            {
                string query = Uri.UnescapeDataString(request.RequestUri.Query);
                string[] names = query.Contains("source=Server drive", StringComparison.Ordinal) ? query.Contains("path=/Nested", StringComparison.Ordinal) ? [] : ["Nested"]
                    : query.Contains("path=/Server drive/Nested", StringComparison.Ordinal) ? [] : query.Contains("path=/Server drive", StringComparison.Ordinal) ? ["Nested"] : ["Server drive", "Documents"];
                response = new { folders = names.Select(name => new { name, size = 0, modified = DateTimeOffset.UtcNow, hidden = false }), files = Array.Empty<object>() };
            }
            else throw new InvalidOperationException("Unexpected sidebar fixture request");
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(response)) };
        }
    }
}
