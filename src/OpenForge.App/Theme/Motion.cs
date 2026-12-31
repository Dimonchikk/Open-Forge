// Open Forge — анімації: пружина (spring), як у macOS/iOS, і готові тривалості 250–350 мс.
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace OpenForge.App.Theme;

/// <summary>
/// Пружинна крива: швидкий старт, легкий перельот (~5 %) і м'яке заспокоєння.
/// За замовчуванням EasingMode = EaseIn, щоб крива бралася як є (без дзеркалення), — у XAML достатньо &lt;theme:SpringEase/&gt;.
/// </summary>
public sealed class SpringEase : EasingFunctionBase
{
    public SpringEase() => EasingMode = EasingMode.EaseIn;

    /// <summary>Згасання: більше — менше перельоту. 7 — як «snappy» у SwiftUI.</summary>
    public double Damping { get; set; } = 7;

    /// <summary>Частота коливань.</summary>
    public double Frequency { get; set; } = 8;

    protected override double EaseInCore(double t)
    {
        if (t >= 1) return 1;
        double d = Damping, w = Frequency;
        return 1 - Math.Exp(-d * t) * (Math.Cos(w * t) + d / w * Math.Sin(w * t));
    }

    protected override Freezable CreateInstanceCore() => new SpringEase { Damping = Damping, Frequency = Frequency };
}

public static class Motion
{
    public static readonly Duration Fast = new(TimeSpan.FromMilliseconds(150));
    public static readonly Duration Normal = new(TimeSpan.FromMilliseconds(250));
    public static readonly Duration Spring = new(TimeSpan.FromMilliseconds(350));

    public static readonly IEasingFunction SpringCurve = Freeze(new SpringEase());
    public static readonly IEasingFunction Smooth = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });

    static IEasingFunction Freeze(EasingFunctionBase e)
    {
        e.Freeze();
        return e;
    }

    /// <summary>Анімувати число (наприклад зсув чи прозорість) до значення.</summary>
    public static void To(IAnimatable target, DependencyProperty property, double to, Duration? duration = null,
        IEasingFunction? ease = null, Action? done = null)
    {
        var anim = new DoubleAnimation(to, duration ?? Spring) { EasingFunction = ease ?? SpringCurve };
        if (done != null) anim.Completed += (_, _) => done();
        target.BeginAnimation(property, anim, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>Чи користувач вимкнув анімації у Windows («Ефекти анімації») — тоді все змінюється миттєво.</summary>
    public static bool Reduced => !SystemParameters.ClientAreaAnimation;

    /// <summary>Тривалість з урахуванням налаштування Windows.</summary>
    public static Duration Or(Duration d) => Reduced ? new Duration(TimeSpan.Zero) : d;
}
