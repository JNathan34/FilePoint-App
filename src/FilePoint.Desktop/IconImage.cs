using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FilePoint.Desktop;

// A real vector image, rather than text in a platform-specific icon font.
internal sealed class IconImage : Image
{
    public IconImage() => Source = BrowserIcons.Symbol("help_outline", "#AAB5BB");
    public static readonly DependencyProperty SymbolProperty = DependencyProperty.Register(nameof(Symbol), typeof(string), typeof(IconImage), new PropertyMetadata("help_outline", Changed));
    public static readonly DependencyProperty TintProperty = DependencyProperty.Register(nameof(Tint), typeof(Brush), typeof(IconImage), new PropertyMetadata(new SolidColorBrush(Color.FromRgb(170, 181, 187)), Changed));
    public static readonly DependencyProperty OutlinedProperty = DependencyProperty.Register(nameof(Outlined), typeof(bool), typeof(IconImage), new PropertyMetadata(false, Changed));
    public string Symbol { get => (string)GetValue(SymbolProperty); set => SetValue(SymbolProperty, value); }
    public Brush Tint { get => (Brush)GetValue(TintProperty); set => SetValue(TintProperty, value); }
    public bool Outlined { get => (bool)GetValue(OutlinedProperty); set => SetValue(OutlinedProperty, value); }
    private static void Changed(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var icon = (IconImage)sender;
        icon.Source = BrowserIcons.Symbol(icon.Symbol, icon.Tint is SolidColorBrush brush ? brush.Color.ToString() : "#AAB5BB", icon.Outlined);
    }
}
