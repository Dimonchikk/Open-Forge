// Open Forge — аркуш «Шаблони»: пошук по збережених промтах; якщо в шаблоні є змінні ({мова}, {текст}),
// одразу просимо їх заповнити. Результат — готовий текст для поля вводу.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OpenForge.App.Controls;
using OpenForge.Core.Chat;

namespace OpenForge.App.Views;

public sealed class PromptPickerSheet : UserControl
{
    readonly List<PromptTemplate> prompts;
    readonly TextBox search = new() { Style = null };
    readonly ListBox list = new() { MaxHeight = 360, Margin = new Thickness(0, 10, 0, 0) };
    readonly StackPanel root = new();

    /// <summary>Результат аркуша, коли натиснули «Новий шаблон».</summary>
    public const string NewTemplate = "\u0001new-template";

    public PromptPickerSheet(List<PromptTemplate> prompts)
    {
        this.prompts = prompts;
        search.Style = (Style)FindResource("TextBox.Search");
        Field.SetPlaceholder(search, "Знайти шаблон");
        search.TextChanged += (_, _) => Fill();
        search.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && list.Items.Count > 0)
            {
                list.SelectedIndex = 0;
                (list.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && list.Items.Count > 0)
            {
                Choose((PromptTemplate)((ListBoxItem)list.Items[0]).Tag);
                e.Handled = true;
            }
        };
        list.MouseDoubleClick += (_, _) => ChooseSelected();
        list.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                ChooseSelected();
                e.Handled = true;
            }
        };
        list.MouseLeftButtonUp += (_, _) => ChooseSelected();

        root.Children.Add(new TextBlock { Text = "Шаблони промтів", Style = (Style)FindResource("Text.Title"), Margin = new Thickness(0, 0, 0, 12) });
        root.Children.Add(search);
        root.Children.Add(list);
        var hint = new TextBlock
        {
            Text = "Свої шаблони додавай кнопкою «Новий шаблон» нижче або в «Налаштування» → «Шаблони». Змінні пиши у фігурних дужках: {мова}.",
            Style = (Style)FindResource("Text.Caption"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0),
        };
        root.Children.Add(hint);
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var close = new Button { Content = "Скасувати" };
        close.Click += (_, _) => SheetHost.For(this)?.Close(null);
        DockPanel.SetDock(close, Dock.Right);
        footer.Children.Add(close);
        var create = new Button { Content = "Новий шаблон", HorizontalAlignment = HorizontalAlignment.Left, Style = (Style)FindResource("Button.Ghost") };
        Ui.SetIcon(create, "Plus");
        create.Click += (_, _) => SheetHost.For(this)?.Close(NewTemplate);
        footer.Children.Add(create);
        root.Children.Add(footer);
        Content = root;
        Fill();
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => search.Focus(), System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    void Fill()
    {
        list.Items.Clear();
        string q = search.Text.Trim();
        foreach (var p in prompts.Where(p => q.Length == 0 || p.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) ||
                                             p.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase)))
        {
            var panel = new StackPanel { Margin = new Thickness(0, 2, 0, 2) };
            panel.Children.Add(new TextBlock { Text = p.Title, Style = (Style)FindResource("Text.Body"), FontWeight = FontWeights.Medium });
            panel.Children.Add(new TextBlock
            {
                Text = p.Text.Replace('\n', ' '),
                Style = (Style)FindResource("Text.Secondary"),
                FontSize = 12,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
            });
            list.Items.Add(new ListBoxItem { Content = panel, Tag = p, Padding = new Thickness(10, 6, 10, 6) });
        }
        if (list.Items.Count == 0)
            list.Items.Add(new ListBoxItem { Content = new TextBlock { Text = "Нічого не знайдено.", Style = (Style)FindResource("Text.Secondary") }, IsEnabled = false });
    }

    void ChooseSelected()
    {
        if (list.SelectedItem is ListBoxItem { Tag: PromptTemplate p }) Choose(p);
    }

    /// <summary>Шаблон без змінних вставляється одразу; зі змінними — показуємо поля.</summary>
    void Choose(PromptTemplate p)
    {
        if (p.Variables.Count == 0)
        {
            SheetHost.For(this)?.Close(p.Text);
            return;
        }

        root.Children.Clear();
        root.Children.Add(new TextBlock { Text = p.Title, Style = (Style)FindResource("Text.Title"), Margin = new Thickness(0, 0, 0, 4) });
        root.Children.Add(new TextBlock { Text = "Заповни змінні — решта шаблону підставиться сама.", Style = (Style)FindResource("Text.Secondary"), Margin = new Thickness(0, 0, 0, 12) });
        var boxes = new Dictionary<string, TextBox>();
        foreach (string v in p.Variables)
        {
            root.Children.Add(new TextBlock { Text = v, Style = (Style)FindResource("Text.Caption"), Margin = new Thickness(0, 6, 0, 4) });
            bool big = v.Contains("текст", StringComparison.OrdinalIgnoreCase) || v.Contains("код", StringComparison.OrdinalIgnoreCase);
            var box = new TextBox
            {
                AcceptsReturn = big,
                TextWrapping = TextWrapping.Wrap,
                MinHeight = big ? 90 : 0,
                MaxHeight = 220,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            boxes[v] = box;
            root.Children.Add(box);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var cancel = new Button { Content = "Скасувати", Margin = new Thickness(0, 0, 8, 0) };
        cancel.Click += (_, _) => SheetHost.For(this)?.Close(null);
        var insert = new Button { Content = "Вставити", Style = (Style)FindResource("Button.Primary"), IsDefault = !boxes.Values.Any(b => b.AcceptsReturn) };
        insert.Click += (_, _) => SheetHost.For(this)?.Close(Library.Fill(p.Text, boxes.ToDictionary(b => b.Key, b => b.Value.Text)));
        buttons.Children.Add(cancel);
        buttons.Children.Add(insert);
        root.Children.Add(buttons);
        Dispatcher.BeginInvoke(() => boxes.Values.First().Focus(), System.Windows.Threading.DispatcherPriority.ContextIdle);
    }
}
