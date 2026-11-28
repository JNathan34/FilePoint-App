using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FilePoint.Desktop;

// Sample the shared, blurred wallpaper at this panel's position. Only the
// backdrop is blurred; text, artwork and controls remain sharp.
internal sealed class GlassBorder : Border
{
    public static readonly DependencyProperty BackdropProperty = DependencyProperty.Register(
        nameof(Backdrop), typeof(ImageSource), typeof(GlassBorder),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public ImageSource? Backdrop { get => (ImageSource?)GetValue(BackdropProperty); set => SetValue(BackdropProperty, value); }

    protected override void OnRender(DrawingContext drawing)
    {
        if (Backdrop is { } image && Window.GetWindow(this)?.Content is FrameworkElement scene &&
            scene.ActualWidth > 0 && scene.ActualHeight > 0)
        {
            var origin = TranslatePoint(new Point(), scene);
            var brush = new ImageBrush(image)
            {
                ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                Viewbox = new Rect(origin.X / scene.ActualWidth, origin.Y / scene.ActualHeight,
                    ActualWidth / scene.ActualWidth, ActualHeight / scene.ActualHeight),
                Stretch = Stretch.Fill
            };
            drawing.DrawRoundedRectangle(brush, null, new Rect(RenderSize), CornerRadius.TopLeft, CornerRadius.TopLeft);
        }
        base.OnRender(drawing);
    }
}
