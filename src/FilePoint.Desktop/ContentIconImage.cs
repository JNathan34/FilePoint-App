using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FilePoint.Desktop;

// Web custom images fill their slot; Material symbols use a separate font size.
// Keep these measurements separate so artwork and glyphs have the same visible
// size as the web app, including its clipped Home/list preview boxes.
internal sealed class ContentIconImage : Image
{
    public static readonly DependencyProperty EmSizeProperty = DependencyProperty.Register(
        nameof(EmSize), typeof(double), typeof(ContentIconImage), new PropertyMetadata(0d, Changed));
    public double EmSize { get => (double)GetValue(EmSizeProperty); set => SetValue(EmSizeProperty, value); }
    static ContentIconImage()
    {
        SourceProperty.OverrideMetadata(typeof(ContentIconImage), new FrameworkPropertyMetadata(null, null, Fit));
        WidthProperty.OverrideMetadata(typeof(ContentIconImage), new FrameworkPropertyMetadata(double.NaN, Changed));
    }
    private static void Changed(DependencyObject sender, DependencyPropertyChangedEventArgs args) => sender.CoerceValue(SourceProperty);
    private static object? Fit(DependencyObject sender, object? value)
    {
        var image = (ContentIconImage)sender;
        return value is ImageSource source && image.EmSize > 0 && image.Width > 0
            ? BrowserIcons.FitSymbol(source, image.Width, image.EmSize) : value;
    }
}
