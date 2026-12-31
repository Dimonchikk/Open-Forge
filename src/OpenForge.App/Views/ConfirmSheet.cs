// Open Forge — аркуш-підтвердження «Видалити …?» з двома кнопками. Повертає true, якщо користувач погодився.
using System.Windows;
using System.Windows.Controls;
using OpenForge.App.Controls;

namespace OpenForge.App.Views;

public static class ConfirmSheet
{
    public static async Task<bool> AskAsync(FrameworkElement owner, string title, string text, string okLabel, bool destructive = false)
    {
        if (SheetHost.For(owner) is not { } sheets) return false;

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = title, Style = (Style)owner.FindResource("Text.Title"), TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock
        {
            Text = text,
            Style = (Style)owner.FindResource("Text.Secondary"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 20),
        });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "Скасувати", Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        var ok = new Button
        {
            Content = okLabel,
            Style = (Style)owner.FindResource(destructive ? "Button.Destructive" : "Button.Primary"),
            IsDefault = !destructive,   // для небезпечної дії Enter не натискає її випадково
        };
        cancel.Click += (_, _) => sheets.Close(false);
        ok.Click += (_, _) => sheets.Close(true);
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);

        return await sheets.Show(panel, 440) is true;
    }
}
