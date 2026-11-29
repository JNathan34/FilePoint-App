using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace FilePoint.Desktop;

// Matches client.js: blur(percent * .4 px) saturate(145%). CSS blur uses
// Gaussian sigma; WPF's Gaussian kernel uses sigma = Radius / 3.
internal static class WebGlass
{
    internal static double BlurPixels(int percent) => Math.Clamp(percent, 0, 100) * .4;

    internal static BitmapSource Filter(BitmapSource source, int percent)
    {
        int padding = (int)Math.Ceiling(BlurPixels(percent) * 3);
        // CSS backdrop blur mirrors at the viewport edge; transparent padding
        // would leave dark seams around the native window and its glass panels.
        var image = new Border { Background = new ImageBrush(source) { TileMode = TileMode.FlipXY,
            ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(padding, padding, source.PixelWidth, source.PixelHeight), Stretch = Stretch.Fill },
            Effect = new BlurEffect { Radius = BlurPixels(percent) * 3, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Quality } };
        var padded = Render(image, source.PixelWidth + padding * 2, source.PixelHeight + padding * 2);
        var blurred = new CroppedBitmap(padded, new Int32Rect(padding, padding, source.PixelWidth, source.PixelHeight));
        blurred.Freeze();
        int stride = blurred.PixelWidth * 4;
        byte[] pixels = new byte[stride * blurred.PixelHeight];
        blurred.CopyPixels(pixels, stride, 0);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            // Filter Effects' sRGB saturate matrix, after blur. Wallpaper is opaque.
            double blue = pixels[i], green = pixels[i + 1], red = pixels[i + 2];
            double grey = .213 * red + .715 * green + .072 * blue;
            pixels[i] = Channel(grey + 1.45 * (blue - grey), pixels[i + 3]);
            pixels[i + 1] = Channel(grey + 1.45 * (green - grey), pixels[i + 3]);
            pixels[i + 2] = Channel(grey + 1.45 * (red - grey), pixels[i + 3]);
        }
        var result = BitmapSource.Create(blurred.PixelWidth, blurred.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
        result.Freeze(); return result;
    }

    private static byte Channel(double value, byte alpha) => (byte)Math.Clamp(Math.Round(value), 0, alpha);

    internal static BitmapSource Tint(BitmapSource source, Color tint)
    {
        var stage = new Grid();
        stage.Children.Add(new Image { Source = source, Stretch = Stretch.Fill });
        stage.Children.Add(new Border { Background = new SolidColorBrush(tint) });
        return Render(stage, source.PixelWidth, source.PixelHeight);
    }

    internal static BitmapSource Render(FrameworkElement element, int width, int height)
    {
        element.Width = width; element.Height = height;
        element.Measure(new Size(width, height)); element.Arrange(new Rect(0, 0, width, height));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element); bitmap.Freeze(); return bitmap;
    }
}
