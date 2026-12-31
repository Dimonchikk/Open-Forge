// Open Forge — картка: біле (у темній темі — сіре) тло, заокруглення 14 px,
// м'яка тінь у світлій темі й тонка світла обводка в темній.
using System.Windows;
using System.Windows.Controls;

namespace OpenForge.App.Controls;

public sealed class Card : ContentControl
{
    static Card() => DefaultStyleKeyProperty.OverrideMetadata(typeof(Card), new FrameworkPropertyMetadata(typeof(Card)));

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(CornerRadius), typeof(Card), new PropertyMetadata(new CornerRadius(14)));

    /// <summary>Картка реагує на наведення (для карток-кнопок, як у каталозі моделей).</summary>
    public static readonly DependencyProperty IsInteractiveProperty = DependencyProperty.Register(
        nameof(IsInteractive), typeof(bool), typeof(Card), new PropertyMetadata(false));

    public CornerRadius CornerRadius { get => (CornerRadius)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public bool IsInteractive { get => (bool)GetValue(IsInteractiveProperty); set => SetValue(IsInteractiveProperty, value); }
}
