// Open Forge — «пілюля»-позначка: тло кольору тону на 15 % непрозорості, текст того ж кольору.
// <c:Pill Tone="Purple" Text="Без цензури" Icon="Sparkles"/>
using System.Windows;
using System.Windows.Controls;

namespace OpenForge.App.Controls;

public sealed class Pill : Control
{
    static Pill() => DefaultStyleKeyProperty.OverrideMetadata(typeof(Pill), new FrameworkPropertyMetadata(typeof(Pill)));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(Tone), typeof(Pill), new FrameworkPropertyMetadata(Tone.Accent, (d, _) => ((Pill)d).ApplyTone()));

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(Pill), new PropertyMetadata(""));

    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(string), typeof(Pill), new PropertyMetadata(""));

    public Tone Tone { get => (Tone)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public string Icon { get => (string)GetValue(IconProperty); set => SetValue(IconProperty, value); }

    public Pill() => ApplyTone();

    void ApplyTone() => SetResourceReference(ForegroundProperty, "Brush." + Tone);
}
