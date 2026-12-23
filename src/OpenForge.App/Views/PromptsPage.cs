// Open Forge — «Промти»: бібліотека шаблонів зі змінними на кшталт {мова} і {текст}.
// Створити, змінити, видалити, а «Використати» відкриває чат: якщо в шаблоні є змінні — спершу питає їх значення.
using System.Windows;
using System.Windows.Controls;
using OpenForge.App.Controls;
using OpenForge.App.Shell;
using OpenForge.Core.Chat;

namespace OpenForge.App.Views;

public sealed class PromptsPage : UserControl
{
    readonly ShellViewModel vm;
    readonly StackPanel list = new();
    readonly TextBox search = new() { MinWidth = 220 };

    /// <param name="embedded">Усередині «Налаштувань» — без власного заголовка й прокрутки.</param>
    public PromptsPage(ShellViewModel vm, bool embedded = false)
    {
        this.vm = vm;
        FrameworkElement root;
        StackPanel body;
        if (embedded)
        {
            body = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var add = Kit.Button("Новий шаблон", "Plus", "Button.Primary", () => _ = EditAsync(null));
            add.VerticalAlignment = VerticalAlignment.Top;
            add.Margin = new Thickness(16, 0, 0, 0);
            DockPanel.SetDock(add, Dock.Right);
            head.Children.Add(add);
            head.Children.Add(Kit.Text("Збережені запити. У полі вводу чату набери «/», щоб вставити шаблон; змінні в {фігурних дужках} програма спитає перед вставкою.", "Text.Secondary"));
            body.Children.Add(head);
            root = body;
        }
        else
            root = Kit.Page("Шаблони", "Збережені шаблони. У полі вводу чату набери «/», щоб вставити шаблон; змінні в {фігурних дужках} програма спитає перед вставкою.",
                out body, Kit.Button("Новий шаблон", "Plus", "Button.Primary", () => _ = EditAsync(null)));
        search.SetResourceReference(StyleProperty, "TextBox.Search");
        Field.SetPlaceholder(search, "Пошук у шаблонах");
        search.Margin = new Thickness(0, 12, 0, 4);
        search.TextChanged += (_, _) => Fill();
        body.Children.Add(search);
        body.Children.Add(list);
        Content = root;
        Library.Changed += OnLibraryChanged;
        Unloaded += (_, _) => Library.Changed -= OnLibraryChanged;
        Loaded += (_, _) => { Library.Changed -= OnLibraryChanged; Library.Changed += OnLibraryChanged; Fill(); };
    }

    void OnLibraryChanged() => Dispatcher.BeginInvoke(Fill);

    void Fill()
    {
        list.Children.Clear();
        var all = Library.Prompts();
        string q = search.Text.Trim();
        var shown = all.Where(p => q.Length == 0 || p.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                                                  || p.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (all.Count == 0)
        {
            list.Children.Add(Kit.Empty(Tone.Warning, "Library", "Шаблонів ще немає",
                "Збережи запит, яким користуєшся часто, — наприклад «Переклади на {мова}: {текст}».",
                Kit.Button("Новий шаблон", "Plus", "Button.Primary", () => _ = EditAsync(null))));
            return;
        }
        if (shown.Count == 0)
        {
            var none = Kit.Text("Нічого не знайдено.", "Text.Secondary");
            none.Margin = new Thickness(2, 12, 0, 0);
            list.Children.Add(none);
            return;
        }

        list.Children.Add(Kit.Section($"Шаблони · {shown.Count}", Tone.Warning, "Library"));
        // Один список з роздільниками: назва, рядок попереднього перегляду, змінні — і дії праворуч.
        var rows = new StackPanel();
        foreach (var p in shown)
        {
            if (rows.Children.Count > 0) rows.Children.Add(Kit.Divider());
            var row = new DockPanel { Margin = new Thickness(16, 10, 10, 10) };
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var use = Kit.Button("Вставити", "Send", "Button.Secondary", () => _ = UseAsync(p));
            use.ToolTip = "Вставити в поле вводу чату";
            actions.Children.Add(use);
            var edit = Kit.IconButton("Pencil", "Змінити", () => _ = EditAsync(p));
            edit.Margin = new Thickness(6, 0, 0, 0);
            actions.Children.Add(edit);
            var del = Kit.IconButton("Trash2", "Видалити", () => _ = DeleteAsync(p));
            del.Margin = new Thickness(2, 0, 0, 0);
            actions.Children.Add(del);
            DockPanel.SetDock(actions, Dock.Right);
            row.Children.Add(actions);

            var texts = new StackPanel { Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            var title = new WrapPanel();
            var name = Kit.Text(p.Title, "Text.Headline", wrap: false);
            name.Margin = new Thickness(0, 0, 8, 0);
            title.Children.Add(name);
            foreach (string v in p.Variables)
                title.Children.Add(new Pill { Tone = Tone.Warning, Text = "{" + v + "}", Margin = new Thickness(0, 1, 4, 0), VerticalAlignment = VerticalAlignment.Center });
            texts.Children.Add(title);
            texts.Children.Add(Kit.Text(OneLine(p.Text), "Text.Secondary", wrap: false));
            row.Children.Add(texts);
            rows.Children.Add(row);
        }
        list.Children.Add(Kit.Card(rows));
    }

    /// <summary>Текст шаблону одним рядком: без ``` і порожніх рядків.</summary>
    static string OneLine(string text)
    {
        var parts = text.Replace("```", " ").Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(" · ", parts);
    }

    /// <summary>Вставити шаблон у чат (зі змінними — через аркуш вибору, який питає значення).</summary>
    async Task UseAsync(PromptTemplate p)
    {
        string text = p.Text;
        if (p.Variables.Count > 0)
        {
            if (SheetHost.For(this) is not { } sheets) return;
            if (await sheets.Show(new PromptPickerSheet([p]), 560) is not string filled || filled.Length == 0) return;
            text = filled;
        }
        vm.ModeIndex = 0;
        vm.Page = Shell.Page.Chat;
        vm.Chat.InsertPrompt(text);
    }

    Task EditAsync(PromptTemplate? existing) => EditTemplateAsync(this, existing);

    /// <summary>Аркуш «Новий шаблон» / «Змінити шаблон» (також з віконця «/» у чаті).</summary>
    public static async Task EditTemplateAsync(FrameworkElement owner, PromptTemplate? existing)
    {
        if (SheetHost.For(owner) is not { } sheets) return;
        var title = new TextBox { Text = existing?.Title ?? "" };
        Field.SetPlaceholder(title, "Назва, наприклад «Переклад»");
        var text = Kit.Area(existing?.Text ?? "", 180);
        Field.SetPlaceholder(text, "Текст шаблону. Змінні — у фігурних дужках: {мова}, {текст}");

        var panel = new StackPanel();
        panel.Children.Add(Kit.Text(existing == null ? "Новий шаблон" : "Змінити шаблон", "Text.Title"));
        var hint = Kit.Text("Змінні в {фігурних дужках} програма спитає щоразу перед вставкою в чат.", "Text.Secondary");
        hint.Margin = new Thickness(0, 6, 0, 14);
        panel.Children.Add(hint);
        panel.Children.Add(title);
        text.Margin = new Thickness(0, 10, 0, 0);
        panel.Children.Add(text);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var cancel = Kit.Button("Скасувати", click: () => sheets.Close(null));
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0, 0, 8, 0);
        var save = Kit.Button("Зберегти", style: "Button.Primary", click: () =>
        {
            if (title.Text.Trim().Length == 0 || text.Text.Trim().Length == 0) return;
            sheets.Close(true);
        });
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        panel.Children.Add(buttons);
        panel.Loaded += (_, _) => title.Focus();

        if (await sheets.Show(panel, 560) is not true) return;
        var all = Library.Prompts();
        int index = existing == null ? -1 : all.FindIndex(x => x.Title == existing.Title && x.Text == existing.Text);
        var item = new PromptTemplate { Title = title.Text.Trim(), Text = text.Text.Trim() };
        if (index >= 0) all[index] = item; else all.Add(item);
        Library.SavePrompts(all);
    }

    async Task DeleteAsync(PromptTemplate p)
    {
        if (!await ConfirmSheet.AskAsync(this, $"Видалити «{p.Title}»?", "Шаблон буде видалено з бібліотеки.", "Видалити", destructive: true)) return;
        var all = Library.Prompts();
        all.RemoveAll(x => x.Title == p.Title && x.Text == p.Text);
        Library.SavePrompts(all);
    }
}
