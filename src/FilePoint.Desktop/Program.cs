using System;
using System.IO;
using System.Threading;
using System.Windows;

namespace FilePoint.Desktop;

internal static class DesktopPaths
{
    internal static string DataPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FilePoint Desktop");
    internal static string CachePath => Path.Combine(DataPath, "Opened files");
}

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        using var instance = new Mutex(true, @"Local\FilePoint.Desktop.E92D8E16", out bool owner);
        if (!owner)
        {
            MessageBox.Show("FilePoint Desktop is already open.", "FilePoint Desktop");
            return;
        }
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        UiTheme.Load(app);
        using var storage = new BrowserStorage();
        var browser = new BrowserWindow(storage);
        app.Run(browser);
    }
}
