using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace FilePoint.Desktop;

internal static partial class UiTheme
{
    internal static void Load(Application application)
    {
        application.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/FilePoint.Desktop;component/UiTheme.xaml")
        });
    }

    internal static void StyleCaption(Window window)
    {
        window.SourceInitialized += (_, _) =>
        {
            if (SystemParameters.HighContrast) return;
            var handle = new WindowInteropHelper(window).Handle;
            DwmSetWindowAttribute(handle, 20, 1, sizeof(int));
            // DWM draws the backdrop; there is no live blur effect or extra WPF layer.
            // Older Windows versions retain a solid fallback.
            if (DwmSetWindowAttribute(handle, 38, 2, sizeof(int)) == 0)
            {
                if (HwndSource.FromHwnd(handle)?.CompositionTarget is { } target)
                    target.BackgroundColor = Colors.Transparent;
            }
            else window.Background = new SolidColorBrush(Color.FromRgb(21, 25, 33));
        };
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr window, int attribute, in int value, int size);
}
