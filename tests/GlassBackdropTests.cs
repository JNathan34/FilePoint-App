using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using FilePoint.Desktop;

internal static class GlassBackdropTests
{
    internal static async Task Run(Window owner)
    {
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(Brushes.Blue, null, new RectangleGeometry(new Rect(0, 0, 100, 100))));
        drawing.Children.Add(new GeometryDrawing(Brushes.Red, null, new RectangleGeometry(new Rect(100, 0, 100, 100))));
        var backdrop = new DrawingImage(drawing); backdrop.Freeze();
        var scene = new Canvas { Width = 200, Height = 100 };
        var window = new Window { Owner = owner, Content = scene, SizeToContent = SizeToContent.WidthAndHeight,
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false };
        var card = NewCard(20); scene.Children.Add(card);
        try
        {
            window.Show(); await Settle(); RequireColour(scene, card, red: false);
            Canvas.SetLeft(card, 140); await Settle(); RequireColour(scene, card, red: true);
            // Home rebuilds cards while reusing the same wallpaper surface.
            scene.Children.Clear(); card = NewCard(140); scene.Children.Add(card);
            await Settle(); RequireColour(scene, card, red: true);
            scene.Children.Remove(card); Canvas.SetLeft(card, 20); scene.Children.Add(card);
            await Settle(); RequireColour(scene, card, red: false);
        }
        finally { window.Close(); }
        Console.WriteLine("Passed glass backdrop alignment after moving, rebuilding and reloading cards without scrolling.");

        GlassBorder NewCard(double left)
        {
            var border = new GlassBorder { Width = 40, Height = 40, Backdrop = backdrop, Background = Brushes.Transparent };
            Canvas.SetLeft(border, left); Canvas.SetTop(border, 20); return border;
        }
        async Task Settle()
        {
            window.UpdateLayout(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout(); await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
    }

    private static void RequireColour(Canvas scene, GlassBorder card, bool red)
    {
        var image = new RenderTargetBitmap(200, 100, 96, 96, PixelFormats.Pbgra32); image.Render(scene);
        byte[] pixel = new byte[4]; image.CopyPixels(new Int32Rect((int)Canvas.GetLeft(card) + 20, 40, 1, 1), pixel, 4, 0);
        if (pixel[red ? 2 : 0] < 240 || pixel[red ? 0 : 2] > 15)
            throw new InvalidOperationException($"Glass retained the wallpaper from its previous layout position. Expected red={red}, BGRA={string.Join(',', pixel)}.");
    }
}
