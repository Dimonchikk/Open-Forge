// Open Forge — перемикач-тумблер замість прапорця, як у macOS: кружечок їде пружиною, доріжка плавно синіє.
// <c:ToggleSwitch IsChecked="{Binding Enabled}" Content="Сповіщення"/>  (підпис — ліворуч, тумблер — праворуч)
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using OpenForge.App.Theme;

namespace OpenForge.App.Controls;

public sealed class ToggleSwitch : ToggleButton
{
    static ToggleSwitch() => DefaultStyleKeyProperty.OverrideMetadata(typeof(ToggleSwitch), new FrameworkPropertyMetadata(typeof(ToggleSwitch)));

    /// <summary>Пояснення під підписом (другорядний текст).</summary>
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description), typeof(string), typeof(ToggleSwitch), new PropertyMetadata(""));

    public string Description { get => (string)GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }

    const double Travel = 16;   // доріжка 40 px, кружечок 20 px, відступ 2 px
    FrameworkElement? knob, onTrack;
    readonly TranslateTransform knobShift = new();

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        knob = GetTemplateChild("PART_Knob") as FrameworkElement;
        onTrack = GetTemplateChild("PART_OnTrack") as FrameworkElement;
        if (knob != null) knob.RenderTransform = knobShift;
        Update(animate: false);
    }

    protected override void OnChecked(RoutedEventArgs e)
    {
        base.OnChecked(e);
        Update(animate: true);
    }

    protected override void OnUnchecked(RoutedEventArgs e)
    {
        base.OnUnchecked(e);
        Update(animate: true);
    }

    void Update(bool animate)
    {
        bool on = IsChecked == true;
        if (knob == null || onTrack == null) return;
        if (!animate || Motion.Reduced)
        {
            knobShift.BeginAnimation(TranslateTransform.XProperty, null);
            onTrack.BeginAnimation(OpacityProperty, null);
            knobShift.X = on ? Travel : 0;
            onTrack.Opacity = on ? 1 : 0;
            return;
        }
        Motion.To(knobShift, TranslateTransform.XProperty, on ? Travel : 0);
        Motion.To(onTrack, OpacityProperty, on ? 1 : 0, Motion.Fast, Motion.Smooth);
    }
}
