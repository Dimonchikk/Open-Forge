// Open Forge — сегментований перемикач, як у macOS: сіра доріжка, біла «таблетка» плавно (пружиною)
// переїжджає під обраний сегмент. Працює як ListBox: ItemsSource / Items, SelectedIndex, SelectedItem, стрілки на клавіатурі.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using OpenForge.App.Theme;

namespace OpenForge.App.Controls;

public sealed class SegmentedControl : ListBox
{
    static SegmentedControl() =>
        DefaultStyleKeyProperty.OverrideMetadata(typeof(SegmentedControl), new FrameworkPropertyMetadata(typeof(SegmentedControl)));

    FrameworkElement? thumb;
    readonly TranslateTransform shift = new();
    bool placed;

    public SegmentedControl()
    {
        SelectionMode = SelectionMode.Single;
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => MoveThumb(animate: false), System.Windows.Threading.DispatcherPriority.Loaded);
        SizeChanged += (_, _) => MoveThumb(animate: false);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        thumb = GetTemplateChild("PART_Thumb") as FrameworkElement;
        if (thumb != null) thumb.RenderTransform = shift;
        placed = false;
    }

    protected override DependencyObject GetContainerForItemOverride() => new SegmentedItem();
    protected override bool IsItemItsOwnContainerOverride(object item) => item is SegmentedItem;

    protected override void OnSelectionChanged(SelectionChangedEventArgs e)
    {
        // Перемикач завжди має обраний сегмент: не даємо зняти вибір Ctrl+кліком.
        if (SelectedIndex < 0 && e.RemovedItems.Count > 0 && Items.Count > 0)
        {
            SelectedItem = e.RemovedItems[0];
            return;
        }
        base.OnSelectionChanged(e);
        MoveThumb(animate: placed);
    }

    void MoveThumb(bool animate)
    {
        if (thumb == null || SelectedIndex < 0) return;
        if (ItemContainerGenerator.ContainerFromIndex(SelectedIndex) is not FrameworkElement item || !item.IsLoaded) return;
        if (thumb.Parent is not Visual host) return;
        var pos = item.TransformToAncestor(host).Transform(new Point(0, 0));
        thumb.Visibility = Visibility.Visible;
        if (!animate || Motion.Reduced)
        {
            shift.BeginAnimation(TranslateTransform.XProperty, null);
            thumb.BeginAnimation(WidthProperty, null);
            shift.X = pos.X;
            thumb.Width = item.ActualWidth;
        }
        else
        {
            Motion.To(shift, TranslateTransform.XProperty, pos.X);
            Motion.To(thumb, WidthProperty, item.ActualWidth);
        }
        placed = true;
    }
}

/// <summary>Один сегмент перемикача (контейнер елемента).</summary>
public sealed class SegmentedItem : ListBoxItem
{
    static SegmentedItem() =>
        DefaultStyleKeyProperty.OverrideMetadata(typeof(SegmentedItem), new FrameworkPropertyMetadata(typeof(SegmentedItem)));
}
