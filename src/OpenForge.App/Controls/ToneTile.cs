// Open Forge — заокруглений квадрат з іконкою. Як у Claude — стримано: ледь помітне тепле тло й іконка кольору тону.
// <c:ToneTile Tone="Accent" Icon="MessageSquare" Size="28"/>
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace OpenForge.App.Controls;

public sealed class ToneTile : Border
{
    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(Tone), typeof(ToneTile), new PropertyMetadata(Tone.Accent, (d, _) => ((ToneTile)d).ApplyTone()));

    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(string), typeof(ToneTile), new PropertyMetadata("", (d, e) => ((ToneTile)d).glyph.Kind = (string)e.NewValue));

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(ToneTile), new PropertyMetadata(28.0, (d, _) => ((ToneTile)d).ApplySize()));

    readonly Icon glyph = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, StrokeWidth = 1.7 };

    public Tone Tone { get => (Tone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
    public string Icon { get => (string)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    public ToneTile()
    {
        Child = glyph;
        SetResourceReference(BackgroundProperty, "Brush.TrackBg");
        ApplyTone();
        ApplySize();
    }

    void ApplyTone() => glyph.SetResourceReference(Controls.Icon.ForegroundProperty, Tone == Tone.Neutral ? "Brush.TextSecondary" : "Brush." + Tone);

    void ApplySize()
    {
        Width = Height = Size;
        CornerRadius = new CornerRadius(Size * 0.26);   // як «суперелліпс» іконок macOS
        glyph.Size = Size * 0.56;
    }
}
