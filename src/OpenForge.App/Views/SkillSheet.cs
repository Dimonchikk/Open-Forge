// Open Forge — аркуш «Навичка»: назва, коли застосовувати й сама інструкція. Використовується, коли модель
// запропонувала навичку («Змінити…»), і в розділі «Налаштування» → «Пам'ять і навички» (створити чи змінити вручну).
using System.Windows;
using System.Windows.Controls;
using OpenForge.App.Controls;

namespace OpenForge.App.Views;

public sealed class SkillSheet : UserControl
{
    readonly TextBox name = new();
    readonly TextBox description = new();
    readonly TextBox body = new()
    {
        AcceptsReturn = true,
        AcceptsTab = true,
        TextWrapping = TextWrapping.Wrap,
        MinHeight = 200,
        MaxHeight = 380,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };

    public SkillSheet(string skillName, string skillDescription, string skillBody, string title = "Навичка")
    {
        name.Text = skillName;
        description.Text = skillDescription;
        body.Text = skillBody;
        body.SetResourceReference(FontFamilyProperty, "Font.Mono");
        body.FontSize = 13;
        Field.SetPlaceholder(name, "Наприклад: Звіт для керівника");
        Field.SetPlaceholder(description, "Коли застосовувати: «коли прошу тижневий звіт»");
        Field.SetPlaceholder(body, "Покрокова інструкція для моделі");

        var root = new StackPanel();
        root.Children.Add(new TextBlock { Text = title, Style = (Style)FindResource("Text.Title") });
        root.Children.Add(new TextBlock
        {
            Text = "Модель бачить назву й опис кожної увімкненої навички і, коли запит підходить, діє за інструкцією. " +
                   "Зберігається файлом SKILL.md у папці даних (skills).",
            Style = (Style)FindResource("Text.Secondary"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 14),
        });
        root.Children.Add(Label("Назва"));
        root.Children.Add(name);
        root.Children.Add(Label("Коли застосовувати"));
        root.Children.Add(description);
        root.Children.Add(Label("Інструкція"));
        root.Children.Add(body);

        var error = new TextBlock { Style = (Style)FindResource("Text.Secondary"), Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        error.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger");
        root.Children.Add(error);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var cancel = new Button { Content = "Скасувати", Margin = new Thickness(0, 0, 8, 0) };
        cancel.Click += (_, _) => SheetHost.For(this)?.Close(false);
        var save = new Button { Content = "Зберегти", Style = (Style)FindResource("Button.Primary") };
        save.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(name.Text) || string.IsNullOrWhiteSpace(body.Text))
            {
                error.Text = "Потрібні назва й інструкція.";
                error.Visibility = Visibility.Visible;
                return;
            }
            SheetHost.For(this)?.Close(true);
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => name.Focus(), System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    public string SkillName => name.Text.Trim();
    public string SkillDescription => description.Text.Trim();
    public string SkillBody => body.Text.Trim();

    TextBlock Label(string text) => new() { Text = text, Style = (Style)FindResource("Text.Caption"), Margin = new Thickness(0, 10, 0, 4) };
}
