// Open Forge — кольорова крапка статусу. IsPulsing — навколо неї м'яко розходиться кільце («працює»).
// <c:StatusDot Tone="Success" IsPulsing="True"/>
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using OpenForge.App.Theme;

namespace OpenForge.App.Controls;

public sealed class StatusDot : FrameworkElement
{
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(Tone), typeof(StatusDot), new FrameworkPropertyMetadata(Tone.Success, (d, _) => ((StatusDot)d).ApplyTone()));

    public static readonly DependencyProperty IsPulsingProperty = DependencyProperty.Register(
        nameof(IsPulsing), typeof(bool), typeof(StatusDot), new FrameworkPropertyMetadata(false, (d, _) => ((StatusDot)d).UpdatePulse()));

    public static readonly DependencyProperty DiameterProperty = DependencyProperty.Register(
        nameof(Diameter), typeof(double), typeof(StatusDot),
        new FrameworkPropertyMetadata(8.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        "Fill", typeof(Brush), typeof(StatusDot), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    static readonly DependencyProperty PulseProperty = DependencyProperty.Register(
        "Pulse", typeof(double), typeof(StatusDot), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public Tone Tone { get => (Tone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
    public bool IsPulsing { get => (bool)GetValue(IsPulsingProperty); set => SetValue(IsPulsingProperty, value); }
    public double Diameter { get => (double)GetValue(DiameterProperty); set => SetValue(DiameterProperty, value); }

    public StatusDot()
    {
        ApplyTone();
        Loaded += (_, _) => UpdatePulse();
        Unloaded += (_, _) => BeginAnimation(PulseProperty, null);
    }

    void ApplyTone() => SetResourceReference(FillProperty, "Brush." + Tone);

    void UpdatePulse()
    {
        if (!IsPulsing || !IsLoaded || Motion.Reduced)
        {
            BeginAnimation(PulseProperty, null);
            return;
        }
        var anim = new DoubleAnimation(0, 1, new Duration(TimeSpan.FromMilliseconds(1600))) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = Motion.Smooth };
        BeginAnimation(PulseProperty, anim);
    }

    // Місце під кільце пульсації — у 2,5 рази більше за крапку, щоб сусіди не стрибали.
    protected override Size MeasureOverride(Size availableSize) => new(Diameter * 2.5, Diameter * 2.5);

    protected override void OnRender(DrawingContext dc)
    {
        var fill = (Brush)GetValue(FillProperty);
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double r = Diameter / 2;
        double p = (double)GetValue(PulseProperty);
        if (IsPulsing && p > 0)
        {
            dc.PushOpacity(0.45 * (1 - p));
            dc.DrawEllipse(fill, null, c, r + r * 1.4 * p, r + r * 1.4 * p);
            dc.Pop();
        }
        dc.DrawEllipse(fill, null, c, r, r);
    }
}
