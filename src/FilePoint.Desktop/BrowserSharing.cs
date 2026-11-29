using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace FilePoint.Desktop;

internal partial class BrowserWindow
{
    private void ShareSelected(object sender, RoutedEventArgs args)
    {
        if (FilesGrid.SelectedItems.Count != 1 || FilesGrid.SelectedItem is not BrowserEntry entry) return;
        var location = BrowserLocation.Parse(entry.Path);
        var menu = Menu((FrameworkElement)sender);
        if (location.IsLocal) AddMenu(menu, "Copy path", () => CopyPath(sender, args));
        else
        {
            Uri link = storage.WebLink(location);
            AddMenu(menu, "Copy FilePoint link (sign-in required)", () =>
            {
                try { Clipboard.SetText(link.AbsoluteUri); SetStatus("FilePoint link copied. The recipient needs access to this server folder."); }
                catch (Exception error) { SetStatus(error.Message, true); }
            });
            AddMenu(menu, "Open in FilePoint Web…", () =>
            {
                try { Process.Start(new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute = true }); }
                catch (Exception error) { SetStatus(error.Message, true); }
            });
        }
        menu.IsOpen = true;
    }
}
