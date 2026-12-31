// Open Forge — порожній стан розділу. При зміні розділу вміст м'яко з'являється знизу.
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using OpenForge.App.Shell;
using OpenForge.App.Theme;

namespace OpenForge.App.Views;

public partial class EmptyPage : UserControl
{
    ShellViewModel? vm;

    public EmptyPage()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (vm != null) vm.PropertyChanged -= OnVmChanged;
            vm = e.NewValue as ShellViewModel;
            if (vm != null) vm.PropertyChanged += OnVmChanged;
        };
    }

    void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ShellViewModel.Info) || Motion.Reduced) return;
        Body.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, Motion.Normal) { EasingFunction = Motion.Smooth });
        Slide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new DoubleAnimation(10, 0, Motion.Spring) { EasingFunction = Motion.SpringCurve });
    }
}
