// Open Forge — маленький аркуш з одним полем (перейменувати чат, назва шаблону тощо).
using System.Windows;
using System.Windows.Controls;
using OpenForge.App.Controls;

namespace OpenForge.App.Views;

public sealed class InputSheet : UserControl
{
    readonly TextBox box = new();

    InputSheet(string title, string hint, string value, string action)
    {
        box.Text = value;
        var root = new StackPanel();
        root.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("Text.Title"), Margin = new Thickness(0, 0, 0, 4) });
        if (hint.Length > 0)
            root.Children.Add(new TextBlock { Text = hint, Style = (Style)FindResource("Text.Secondary"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) });
        root.Children.Add(box);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var cancel = new Button { Content = "Скасувати", Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        cancel.Click += (_, _) => SheetHost.For(this)?.Close(null);
        var ok = new Button { Content = action, Style = (Style)FindResource("Button.Primary"), IsDefault = true };
        ok.Click += (_, _) => SheetHost.For(this)?.Close(box.Text.Trim());
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            box.Focus();
            box.SelectAll();
        }, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    /// <summary>Показати аркуш. null — скасовано.</summary>
    public static async Task<string?> AskAsync(FrameworkElement owner, string title, string hint, string value, string action = "Зберегти")
    {
        if (SheetHost.For(owner) is not { } sheets) return null;
        return await sheets.Show(new InputSheet(title, hint, value, action), 460) as string;
    }
}
