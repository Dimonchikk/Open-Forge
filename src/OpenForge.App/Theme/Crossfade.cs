// Open Forge — плавна зміна теми: знімок вікна лягає поверх вмісту й розчиняється, а під ним уже нові кольори.
// Так перефарбовується все одразу (тексти, іконки, тіні), без «миготіння» окремих елементів.
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace OpenForge.App.Theme;

public static class Crossfade
{
    /// <summary>Зробити знімок вмісту вікна й розчинити його за вказаний час.</summary>
    public static void Capture(Window window, TimeSpan duration)
    {
        if (window.Content is not UIElement root || root.RenderSize.Width < 1 || root.RenderSize.Height < 1) return;
        var layer = AdornerLayer.GetAdornerLayer(root);
        if (layer == null) return;

        var dpi = VisualTreeHelper.GetDpi(root);
        var bitmap = new RenderTargetBitmap(
            (int)Math.Ceiling(root.RenderSize.Width * dpi.DpiScaleX), (int)Math.Ceiling(root.RenderSize.Height * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(root);
        bitmap.Freeze();

        var snapshot = new SnapshotAdorner(root, bitmap);
        layer.Add(snapshot);
        var fade = new DoubleAnimation(1, 0, new Duration(duration)) { EasingFunction = Motion.Smooth };
        fade.Completed += (_, _) => layer.Remove(snapshot);
        snapshot.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    sealed class SnapshotAdorner : Adorner
    {
        readonly ImageSource image;

        public SnapshotAdorner(UIElement adorned, ImageSource image) : base(adorned)
        {
            this.image = image;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc) =>
            dc.DrawImage(image, new Rect(AdornedElement.RenderSize));
    }
}
