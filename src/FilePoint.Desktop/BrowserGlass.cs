using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FilePoint.Desktop;

internal partial class BrowserWindow
{
    private readonly DispatcherTimer glassTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };

    private void RefreshGlassWallpaper()
    {
        if (closed) return;
        if (!appearance.Transparency || !appearance.Wallpaper || SystemParameters.HighContrast ||
            WallpaperImage.Visibility != Visibility.Visible || WallpaperImage.Source is null)
        {
            Resources["GlassWallpaper"] = null;
            return;
        }
        var scene = (FrameworkElement)Content;
        int width = (int)Math.Ceiling(scene.ActualWidth), height = (int)Math.Ceiling(scene.ActualHeight);
        if (width < 1 || height < 1) return;
        // One cached surface per viewport, shared by every card and shell panel.
        var image = new Image
        {
            Source = WallpaperImage.Source, Width = width, Height = height,
            Stretch = Stretch.UniformToFill,
            Effect = new BlurEffect { Radius = 26 * appearance.BlurStrength, RenderingBias = RenderingBias.Quality }
        };
        image.Measure(new Size(width, height)); image.Arrange(new Rect(0, 0, width, height));
        var backdrop = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var stage = new Grid { Width = width, Height = height };
        stage.Children.Add(image);
        stage.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(56, 3, 8, 12), Color.FromArgb(107, 3, 8, 12), 90) });
        stage.Measure(new Size(width, height)); stage.Arrange(new Rect(0, 0, width, height));
        backdrop.Render(stage); backdrop.Freeze(); Resources["GlassWallpaper"] = backdrop;
    }
}
