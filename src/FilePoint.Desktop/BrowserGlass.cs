using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace FilePoint.Desktop;

internal partial class BrowserWindow
{
    private readonly DispatcherTimer glassTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private ImageSource? wallpaperSource;

    private void RefreshGlassWallpaper()
    {
        if (closed) return;
        if (!appearance.Wallpaper || SystemParameters.HighContrast ||
            WallpaperImage.Visibility != Visibility.Visible || wallpaperSource is null)
        {
            Resources["GlassWallpaper"] = null;
            Resources["HomeGlassWallpaper"] = null;
            return;
        }
        var scene = (FrameworkElement)Content;
        int width = (int)Math.Ceiling(scene.ActualWidth), height = (int)Math.Ceiling(scene.ActualHeight);
        if (width < 1 || height < 1) return;
        // The web wallpaper stage is slightly overscanned, shaded, then filtered
        // by one fixed glass layer. Never blur a scrolling list or its text.
        var image = new Image
        {
            Source = wallpaperSource, Width = width, Height = height,
            Stretch = Stretch.UniformToFill,
            RenderTransform = new ScaleTransform(1.018, 1.018, width / 2.0, height / 2.0)
        };
        image.Measure(new Size(width, height)); image.Arrange(new Rect(0, 0, width, height));
        var stage = new Grid { Width = width, Height = height };
        stage.Children.Add(image);
        stage.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(56, 3, 8, 12), Color.FromArgb(107, 3, 8, 12), 90) });
        var wallpaper = WebGlass.Render(stage, width, height);
        if (!appearance.Transparency)
        {
            WallpaperImage.Source = wallpaper;
            Resources["GlassWallpaper"] = Resources["HomeGlassWallpaper"] = null;
            return;
        }
        var canvas = WebGlass.Tint(WebGlass.Filter(wallpaper, appearance.BlurPercent), Color.FromArgb(33, 7, 13, 18));
        WallpaperImage.Source = canvas;
        // Separate stationary backdrops reproduce the shell and Home-card glass
        // without stacking an opaque wallpaper over the canvas tint.
        Resources["GlassWallpaper"] = WebGlass.Filter(canvas, appearance.BlurPercent);
        Resources["HomeGlassWallpaper"] = WebGlass.Filter(WebGlass.Tint(canvas, Color.FromArgb(41, 7, 13, 18)), appearance.BlurPercent);
    }
}
