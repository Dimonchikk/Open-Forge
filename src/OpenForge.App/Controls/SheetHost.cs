// Open Forge — «аркуші» (sheets) як у macOS: діалог виїжджає згори вікна пружиною, а вміст позаду затемнюється.
// Замість окремих вікон-діалогів. Обгортає вміст вікна; показ:  var result = await SheetHost.For(this).Show(view);
// Закрити зсередини аркуша: SheetHost.For(this).Close(result). Esc — закрити без результату.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OpenForge.App.Theme;

namespace OpenForge.App.Controls;

public sealed class SheetHost : ContentControl
{
    static SheetHost() => DefaultStyleKeyProperty.OverrideMetadata(typeof(SheetHost), new FrameworkPropertyMetadata(typeof(SheetHost)));

    /// <summary>Чи зараз відкритий аркуш (для стилів: розмити/вимкнути вміст позаду).</summary>
    public static readonly DependencyProperty IsSheetOpenProperty = DependencyProperty.Register(
        nameof(IsSheetOpen), typeof(bool), typeof(SheetHost), new PropertyMetadata(false));

    public bool IsSheetOpen { get => (bool)GetValue(IsSheetOpenProperty); private set => SetValue(IsSheetOpenProperty, value); }

    /// <summary>Прикріплена властивість для вмісту аркуша: false — Esc не закриває (наприклад, поки йде перенесення файлів).</summary>
    public static readonly DependencyProperty CanDismissProperty = DependencyProperty.RegisterAttached(
        "CanDismiss", typeof(bool), typeof(SheetHost), new PropertyMetadata(true));

    public static bool GetCanDismiss(DependencyObject o) => (bool)o.GetValue(CanDismissProperty);
    public static void SetCanDismiss(DependencyObject o, bool v) => o.SetValue(CanDismissProperty, v);

    FrameworkElement? dim, sheet, main;
    ContentPresenter? slot;
    readonly TranslateTransform slide = new();
    TaskCompletionSource<object?>? pending;
    IInputElement? focusBefore;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        dim = GetTemplateChild("PART_Dim") as FrameworkElement;
        sheet = GetTemplateChild("PART_Sheet") as FrameworkElement;
        main = GetTemplateChild("PART_Main") as FrameworkElement;
        slot = GetTemplateChild("PART_SheetContent") as ContentPresenter;
        if (sheet != null) sheet.RenderTransform = slide;
    }

    /// <summary>Знайти хост аркушів для елемента (найближчий предок).</summary>
    public static SheetHost? For(DependencyObject element)
    {
        for (var d = element; d != null; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
            if (d is SheetHost host) return host;
        return null;
    }

    /// <summary>Показати аркуш. Результат — те, що передали в Close (або null, якщо закрили Esc).</summary>
    public Task<object?> Show(FrameworkElement content, double width = 520)
    {
        pending?.TrySetResult(null);
        pending = new TaskCompletionSource<object?>();
        if (dim == null || sheet == null || slot == null || main == null) ApplyTemplate();
        if (dim == null || sheet == null || slot == null || main == null)
        {
            pending.TrySetResult(null);
            return pending.Task;
        }

        focusBefore = Keyboard.FocusedElement;
        slot.Content = content;
        sheet.Width = width;
        IsSheetOpen = true;
        main.IsHitTestVisible = false;
        dim.Visibility = Visibility.Visible;
        sheet.Visibility = Visibility.Visible;

        // Звідки виїжджати: на висоту аркуша вгору.
        sheet.UpdateLayout();
        slide.Y = -(sheet.ActualHeight + 24);
        sheet.Opacity = 0;
        dim.Opacity = 0;
        var d = Motion.Or(Motion.Spring);
        Motion.To(slide, TranslateTransform.YProperty, 0, d);
        Motion.To(sheet, OpacityProperty, 1, Motion.Or(Motion.Fast), Motion.Smooth);
        Motion.To(dim, OpacityProperty, 1, Motion.Or(Motion.Normal), Motion.Smooth);

        Dispatcher.BeginInvoke(() =>
        {
            // Фокус — на перше поле аркуша, щоб одразу можна було писати.
            content.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }, System.Windows.Threading.DispatcherPriority.Input);
        return pending.Task;
    }

    /// <summary>Закрити аркуш і повернути результат тому, хто його відкрив.</summary>
    public void Close(object? result = null)
    {
        if (!IsSheetOpen || dim == null || sheet == null || main == null) return;
        IsSheetOpen = false;
        var done = pending;
        pending = null;
        main.IsHitTestVisible = true;
        double up = -(sheet.ActualHeight + 24);
        Motion.To(slide, TranslateTransform.YProperty, up, Motion.Or(Motion.Normal), Motion.Smooth);
        Motion.To(sheet, OpacityProperty, 0, Motion.Or(Motion.Normal), Motion.Smooth);
        Motion.To(dim, OpacityProperty, 0, Motion.Or(Motion.Normal), Motion.Smooth, () =>
        {
            if (IsSheetOpen) return;   // за цей час відкрили новий аркуш
            dim.Visibility = Visibility.Collapsed;
            sheet.Visibility = Visibility.Collapsed;
            if (slot != null) slot.Content = null;
        });
        // Повернути фокус туди, де він був; якщо там нічого не було — на вміст вікна,
        // інакше фокус зникне разом з аркушем і гарячі клавіші вікна перестануть працювати.
        if (focusBefore is not UIElement { IsVisible: true } before || !before.Focus())
        {
            main.Focusable = true;
            main.FocusVisualStyle = null;
            Keyboard.Focus(main);
        }
        done?.TrySetResult(result);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (IsSheetOpen && e.Key == Key.Escape)
        {
            if (slot?.Content is DependencyObject content && !GetCanDismiss(content))
            {
                e.Handled = true;
                return;
            }
            Close();
            e.Handled = true;
            return;
        }
        base.OnPreviewKeyDown(e);
    }
}
