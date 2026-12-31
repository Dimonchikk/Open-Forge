// Open Forge — кнопка вибору в полі вводу: назва поточного варіанта й стрілка. Натискаєш — меню, де під кожним
// варіантом є коротке пояснення, а біля обраного — галочка. Так обираються модель, рівень «Думати» й дозволи агента.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace OpenForge.App.Controls;

/// <summary>Варіант у меню: назва, пояснення, чи обраний, що зробити.</summary>
public sealed record Choice(string Title, string Detail, bool Selected, Action Pick)
{
    public string Icon { get; init; } = "";

    /// <summary>Ризикований варіант — пояснення червоним.</summary>
    public bool Risky { get; init; }

    /// <summary>Перед цим варіантом — риска.</summary>
    public bool Separated { get; init; }
}

public sealed class ChoiceButton : Button
{
    readonly TextBlock label = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 13, MaxWidth = 190, TextTrimming = TextTrimming.CharacterEllipsis };

    /// <summary>Заголовок меню.</summary>
    public string MenuTitle { get; set; } = "";

    /// <summary>Варіанти збираються щоразу перед відкриттям — список завжди свіжий.</summary>
    public Func<IEnumerable<Choice>>? Choices { get; set; }

    public ChoiceButton()
    {
        SetResourceReference(StyleProperty, "Button.Ghost");
        Padding = new Thickness(9, 0, 7, 0);
        MinHeight = 30;
        VerticalAlignment = VerticalAlignment.Center;
        label.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextSecondary");
        var arrow = new Icon { Kind = "ChevronDown", Size = 12, Margin = new Thickness(5, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        arrow.SetResourceReference(Icon.ForegroundProperty, "Brush.TextTertiary");
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(label);
        row.Children.Add(arrow);
        Content = row;
        Click += (_, _) => OpenMenu();
    }

    public string Label
    {
        get => label.Text;
        set
        {
            label.Text = value;
            System.Windows.Automation.AutomationProperties.SetName(this, value);
        }
    }

    /// <summary>Меню, відкрите останнім.</summary>
    public ContextMenu? LastMenu { get; private set; }

    /// <summary>Відкрити меню над кнопкою.</summary>
    public ContextMenu? OpenMenu()
    {
        if (Choices == null) return null;
        var menu = new ContextMenu { PlacementTarget = this, Placement = PlacementMode.Top, MinWidth = 230 };
        if (MenuTitle.Length > 0)
        {
            var title = new TextBlock { Text = MenuTitle, FontSize = 12, FontWeight = FontWeights.Medium, Margin = new Thickness(0, -1, 0, -1) };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextSecondary");
            menu.Items.Add(new MenuItem { Header = title, IsHitTestVisible = false, Focusable = false });
        }
        foreach (var c in Choices())
        {
            if (c.Separated && menu.Items.Count > 0) menu.Items.Add(new Separator());
            var texts = new StackPanel { MaxWidth = 290, Margin = new Thickness(0, 1, 0, 1) };
            texts.Children.Add(new TextBlock { Text = c.Title, FontSize = 13.5, FontWeight = c.Detail.Length > 0 ? FontWeights.Medium : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis });
            if (c.Detail.Length > 0)
            {
                var detail = new TextBlock { Text = c.Detail, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) };
                detail.SetResourceReference(TextBlock.ForegroundProperty, c.Risky ? "Brush.Danger" : "Brush.TextSecondary");
                texts.Children.Add(detail);
            }
            var item = new MenuItem { Header = texts, IsChecked = c.Selected };
            if (c.Icon.Length > 0) Ui.SetIcon(item, c.Icon);
            var pick = c.Pick;
            item.Click += (_, _) => pick();
            menu.Items.Add(item);
        }
        LastMenu = menu;
        menu.IsOpen = true;
        return menu;
    }
}
