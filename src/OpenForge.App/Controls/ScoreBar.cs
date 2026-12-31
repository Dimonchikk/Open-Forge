// Open Forge — шкала від 1 до 10: десять заокруглених поділок, заповнених кольором тону.
// <c:ScoreBar Value="7" Tone="Success"/>
using System.Windows;
using System.Windows.Media;
using OpenForge.App.Theme;

namespace OpenForge.App.Controls;

public sealed class ScoreBar : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(int), typeof(ScoreBar), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(Tone), typeof(ScoreBar), new FrameworkPropertyMetadata(Tone.Accent, FrameworkPropertyMetadataOptions.AffectsRender));

    public int Value { get => (int)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Tone Tone { get => (Tone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

    const int Segments = 10;
    const double Gap = 3;

    public ScoreBar()
    {
        Height = 6;
        SnapsToDevicePixels = true;
        // Кольори беруться з теми під час малювання — після зміни теми перемальовуємось.
        Loaded += (_, _) => ThemeService.Changed += InvalidateVisual;
        Unloaded += (_, _) => ThemeService.Changed -= InvalidateVisual;
    }

    protected override Size MeasureOverride(Size available) =>
        new(double.IsInfinity(available.Width) ? 120 : available.Width, Height);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        double seg = (w - Gap * (Segments - 1)) / Segments;
        var on = ThemeService.Brush(Tone.ToString());
        var off = ThemeService.Brush("TrackBg");
        double r = Math.Min(h / 2, 2.5);
        for (int i = 0; i < Segments; i++)
            dc.DrawRoundedRectangle(i < Value ? on : off, null, new Rect(i * (seg + Gap), 0, seg, h), r, r);
    }
}
