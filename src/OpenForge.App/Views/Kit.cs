// Open Forge — цеглинки для сторінок, що будуються в коді: заголовок сторінки, підзаголовок розділу з плиткою,
// картка, рядок «назва — пояснення — кнопки», кнопки. Стилі беруться з тем (Themes/*.xaml) через ресурси,
// тож усе виглядає так само, як сторінки в XAML, і перемикається разом зі світлою / темною темою.
using System.Windows;
using System.Windows.Controls;
using OpenForge.App.Controls;

namespace OpenForge.App.Views;

public static class Kit
{
    public static TextBlock Text(string text, string style = "Text.Body", bool wrap = true)
    {
        var t = new TextBlock { Text = text, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };
        if (!wrap) t.TextTrimming = TextTrimming.CharacterEllipsis;
        t.SetResourceReference(FrameworkElement.StyleProperty, style);
        return t;
    }

    public static Button Button(string text, string? icon = null, string style = "Button.Secondary", Action? click = null)
    {
        // Кнопка ніколи не розтягується на висоту сусіднього тексту (у DockPanel це стається само собою).
        var b = new Button { Content = text, VerticalAlignment = VerticalAlignment.Center };
        b.SetResourceReference(FrameworkElement.StyleProperty, style);
        if (icon != null) Ui.SetIcon(b, icon);
        if (click != null) b.Click += (_, _) => click();
        return b;
    }

    public static Button IconButton(string icon, string tip, Action click)
    {
        var b = new Button { ToolTip = tip, Width = 30, Height = 30 };
        b.SetResourceReference(FrameworkElement.StyleProperty, "Button.Icon");
        Ui.SetIcon(b, icon);
        b.Click += (_, _) => click();
        return b;
    }

    /// <summary>Сторінка з прокруткою: великий заголовок, підзаголовок, кнопки праворуч. Вміст додається в <paramref name="body"/>.</summary>
    public static ScrollViewer Page(string title, string subtitle, out StackPanel body, params UIElement[] actions)
    {
        var root = new StackPanel { Margin = new Thickness(32, 24, 32, 40), MaxWidth = 860 };
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        if (actions.Length > 0)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 6, 0, 0) };
            foreach (var a in actions)
            {
                if (a is FrameworkElement fe) fe.Margin = new Thickness(8, 0, 0, 0);
                buttons.Children.Add(a);
            }
            DockPanel.SetDock(buttons, Dock.Right);
            head.Children.Add(buttons);
        }
        head.Children.Add(Text(title, "Text.LargeTitle", wrap: false));
        root.Children.Add(head);
        if (subtitle.Length > 0)
        {
            var sub = Text(subtitle, "Text.Secondary");
            sub.Margin = new Thickness(0, 0, 0, 8);
            root.Children.Add(sub);
        }
        body = new StackPanel();
        root.Children.Add(body);
        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };
    }

    /// <summary>Підзаголовок групи з кольоровою плиткою, як у «Налаштуваннях».</summary>
    public static DockPanel Section(string title, Tone tone, string icon, UIElement? right = null)
    {
        var d = new DockPanel { Margin = new Thickness(0, 24, 0, 8) };
        if (right != null)
        {
            DockPanel.SetDock(right, Dock.Right);
            d.Children.Add(right);
        }
        var tile = new ToneTile { Tone = tone, Icon = icon, Size = 24, Margin = new Thickness(0, 0, 10, 0) };
        DockPanel.SetDock(tile, Dock.Left);
        d.Children.Add(tile);
        var t = Text(title, "Text.Headline", wrap: false);
        t.VerticalAlignment = VerticalAlignment.Center;
        d.Children.Add(t);
        return d;
    }

    public static Card Card(UIElement content, double padding = 0) =>
        new() { Padding = new Thickness(padding), Content = content, Margin = new Thickness(0, 0, 0, 10) };

    public static Border Divider()
    {
        var b = new Border();
        b.SetResourceReference(FrameworkElement.StyleProperty, "Divider");
        return b;
    }

    /// <summary>Рядок у картці: плитка (необов'язково), назва, пояснення і кнопки праворуч.</summary>
    public static DockPanel Row(string title, string detail, UIElement? leading = null, params UIElement[] right)
    {
        var d = new DockPanel { Margin = new Thickness(16, 12, 12, 12) };
        if (right.Length > 0)
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var r in right)
            {
                if (r is FrameworkElement fe) fe.Margin = new Thickness(6, 0, 0, 0);
                buttons.Children.Add(r);
            }
            DockPanel.SetDock(buttons, Dock.Right);
            d.Children.Add(buttons);
        }
        if (leading != null)
        {
            if (leading is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(leading, Dock.Left);
            d.Children.Add(leading);
        }
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        texts.Children.Add(Text(title, "Text.Body", wrap: false));
        if (detail.Length > 0) texts.Children.Add(Text(detail, "Text.Secondary"));
        d.Children.Add(texts);
        return d;
    }

    /// <summary>Рядок, де широкий елемент (перемикач на кілька варіантів, повзунок) стоїть під текстом, а не стискає його збоку.</summary>
    public static StackPanel Stacked(string title, string detail, FrameworkElement control)
    {
        var s = new StackPanel { Margin = new Thickness(16, 12, 16, 14) };
        s.Children.Add(Text(title, "Text.Body", wrap: false));
        if (detail.Length > 0) s.Children.Add(Text(detail, "Text.Secondary"));
        control.HorizontalAlignment = HorizontalAlignment.Left;
        control.VerticalAlignment = VerticalAlignment.Top;
        control.Margin = new Thickness(0, 10, 0, 0);
        s.Children.Add(control);
        return s;
    }

    /// <summary>Порожній стан усередині сторінки (коли список порожній).</summary>
    public static StackPanel Empty(Tone tone, string icon, string title, string text, UIElement? action = null)
    {
        var s = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 48, 0, 24), MaxWidth = 440 };
        s.Children.Add(new ToneTile { Tone = tone, Icon = icon, Size = 48, HorizontalAlignment = HorizontalAlignment.Center });
        var t = Text(title, "Text.Title");
        t.TextAlignment = TextAlignment.Center;
        t.Margin = new Thickness(0, 14, 0, 6);
        s.Children.Add(t);
        var d = Text(text, "Text.Secondary");
        d.TextAlignment = TextAlignment.Center;
        s.Children.Add(d);
        if (action is FrameworkElement a)
        {
            a.HorizontalAlignment = HorizontalAlignment.Center;
            a.Margin = new Thickness(0, 16, 0, 0);
            s.Children.Add(a);
        }
        return s;
    }

    /// <summary>Багаторядкове поле вводу.</summary>
    public static TextBox Area(string text = "", double height = 120)
    {
        var box = new TextBox
        {
            Text = text, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = height,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top,
        };
        return box;
    }
}
