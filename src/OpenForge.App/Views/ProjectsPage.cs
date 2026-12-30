// Open Forge — «Проєкти», як у Claude: список проєктів карточками, а всередині проєкту — його чати,
// інструкція для моделі й файли (їх модель бачить у кожному чаті проєкту).
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OpenForge.App.Controls;
using OpenForge.App.Shell;
using OpenForge.Core.Chat;
using OpenForge.Core.Knowledge;

namespace OpenForge.App.Views;

public sealed class ProjectsPage : UserControl
{
    readonly ShellViewModel vm;
    string? openId;

    public ProjectsPage(ShellViewModel vm)
    {
        this.vm = vm;
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) Render(); };
        ProjectStore.Changed += () => Dispatcher.BeginInvoke(() => { if (IsVisible) Render(); });
    }

    /// <summary>Відкрити конкретний проєкт (з бічного меню чи після створення).</summary>
    public void Show(string? id)
    {
        openId = id;
        Render();
    }

    void Render()
    {
        if (openId != null && ProjectStore.Get(openId) is { } p) Content = Detail(p);
        else
        {
            openId = null;
            Content = List();
        }
    }

    // ═════════════ Список проєктів ═════════════

    UIElement List()
    {
        var root = Kit.Page("Проєкти",
            "Проєкт — це чати зі спільною інструкцією й файлами. Модель бачить їх у кожному чаті проєкту.",
            out var body, Kit.Button("Новий проєкт", "Plus", "Button.Primary", () => _ = CreateAsync()));

        var projects = ProjectStore.All();
        if (projects.Count == 0)
        {
            body.Children.Add(Kit.Empty(Tone.Accent, "FolderOpen", "Ще немає проєктів",
                "Створи проєкт для навчання, роботи чи хобі: додай інструкцію («відповідай коротко», «ти — мій репетитор») і файли — конспекти, код, документи.",
                Kit.Button("Новий проєкт", "Plus", "Button.Primary", () => _ = CreateAsync())));
            return root;
        }

        var grid = new UniformGrid2(2);
        foreach (var p in projects)
        {
            int chats = ProjectStore.Chats(p.Id).Count;
            var stack = new StackPanel();
            stack.Children.Add(Kit.Text(p.Name, "Text.Headline", wrap: false));
            var desc = Kit.Text(p.Description.Length > 0 ? p.Description : "Без опису", "Text.Secondary");
            desc.MaxHeight = 40;
            desc.Margin = new Thickness(0, 4, 0, 12);
            stack.Children.Add(desc);
            var meta = Kit.Text($"{Plural(chats, "чат", "чати", "чатів")} · {Plural(p.Files.Count, "файл", "файли", "файлів")} · оновлено {p.Updated:dd.MM.yyyy}", "Text.Caption", wrap: false);
            stack.Children.Add(meta);
            var card = new Card { Padding = new Thickness(18, 16, 18, 16), Content = stack, IsInteractive = true, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 12, 12) };
            string id = p.Id;
            card.MouseLeftButtonUp += (_, _) => Show(id);
            grid.Add(card);
        }
        body.Children.Add(grid.Panel);
        return root;
    }

    async Task CreateAsync()
    {
        string? name = await InputSheet.AskAsync(this, "Новий проєкт", "Назва проєкту — наприклад «Курсова», «Мій сайт» чи «Англійська».", "", "Створити");
        if (string.IsNullOrWhiteSpace(name)) return;
        var p = new Project { Name = name.Trim() };
        ProjectStore.Save(p);
        Show(p.Id);
    }

    // ═════════════ Один проєкт ═════════════

    UIElement Detail(Project p)
    {
        var root = new Grid { Margin = new Thickness(32, 20, 32, 32), MaxWidth = 1080 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });

        // Шапка: «← Усі проєкти», назва (засічками, як у Claude), опис, меню.
        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
        var back = Kit.Button("Усі проєкти", "ChevronLeft", "Button.Plain", () => Show(null));
        back.HorizontalAlignment = HorizontalAlignment.Left;
        back.Margin = new Thickness(-8, 0, 0, 6);
        head.Children.Add(back);
        var titleRow = new DockPanel();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(Kit.IconButton("Pencil", "Перейменувати й змінити опис", () => _ = EditAsync(p)));
        actions.Children.Add(Kit.IconButton("Trash2", "Видалити проєкт (чати лишаться)", () => _ = DeleteAsync(p)));
        DockPanel.SetDock(actions, Dock.Right);
        titleRow.Children.Add(actions);
        var title = Kit.Text(p.Name, "Text.Greeting", wrap: false);
        title.FontSize = 28;
        titleRow.Children.Add(title);
        head.Children.Add(titleRow);
        if (p.Description.Length > 0)
        {
            var d = Kit.Text(p.Description, "Text.Secondary");
            d.Margin = new Thickness(0, 4, 0, 0);
            head.Children.Add(d);
        }
        Grid.SetColumnSpan(head, 2);
        root.Children.Add(head);

        // Ліворуч: «Новий чат у проєкті» і чати проєкту.
        var left = new StackPanel { Margin = new Thickness(0, 0, 24, 0) };
        var start = new Card { Padding = new Thickness(16, 14, 12, 14), CornerRadius = new CornerRadius(20), Cursor = Cursors.Hand, IsInteractive = true };
        var startRow = new DockPanel();
        var send = new Button { IsHitTestVisible = false };
        send.SetResourceReference(StyleProperty, "Button.Send");
        DockPanel.SetDock(send, Dock.Right);
        startRow.Children.Add(send);
        var hint = Kit.Text("Почати новий чат у цьому проєкті…", "Text.Secondary", wrap: false);
        hint.FontSize = 15;
        hint.VerticalAlignment = VerticalAlignment.Center;
        startRow.Children.Add(hint);
        start.Content = startRow;
        string pid = p.Id;
        start.MouseLeftButtonUp += (_, _) =>
        {
            vm.Chat.NewChatInProject(pid);
            vm.Page = Shell.Page.Chat;
        };
        left.Children.Add(start);

        var chats = ProjectStore.Chats(p.Id);
        var chatsHead = Kit.Text(chats.Count == 0 ? "Чатів ще немає" : $"Чати · {chats.Count}", "Text.Caption");
        chatsHead.Margin = new Thickness(4, 22, 0, 8);
        left.Children.Add(chatsHead);
        if (chats.Count == 0)
            left.Children.Add(Kit.Text("Почни перший — модель уже знатиме інструкцію й файли проєкту.", "Text.Secondary"));
        else
        {
            var list = new StackPanel();
            for (int i = 0; i < chats.Count; i++)
            {
                var c = chats[i];
                if (i > 0) list.Children.Add(Kit.Divider());
                var row = Kit.Row(c.Title, "Оновлено " + c.Updated.ToString("dd.MM.yyyy HH:mm"));
                row.Cursor = Cursors.Hand;
                row.Background = System.Windows.Media.Brushes.Transparent;
                string cid = c.Id;
                row.MouseLeftButtonUp += (_, _) =>
                {
                    vm.Chat.Open(cid);
                    vm.Page = Shell.Page.Chat;
                };
                list.Children.Add(row);
            }
            left.Children.Add(Kit.Card(list));
        }
        Grid.SetRow(left, 1);
        root.Children.Add(left);

        // Праворуч: інструкція й файли проєкту.
        var right = new StackPanel();
        right.Children.Add(InstructionsCard(p));
        right.Children.Add(FilesCard(p));
        Grid.SetRow(right, 1);
        Grid.SetColumn(right, 1);
        root.Children.Add(right);

        return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = root };
    }

    UIElement InstructionsCard(Project p)
    {
        var s = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };
        s.Children.Add(Kit.Text("Інструкція", "Text.Headline"));
        var hint = Kit.Text("Як моделі поводитися в усіх чатах проєкту.", "Text.Secondary");
        hint.Margin = new Thickness(0, 2, 0, 10);
        s.Children.Add(hint);
        var box = Kit.Area(p.Instructions, 140);
        Field.SetPlaceholder(box, "Наприклад: «Відповідай коротко, українською, з прикладами коду на Python»");
        s.Children.Add(box);
        var status = Kit.Text("", "Text.Caption", wrap: false);
        var save = Kit.Button("Зберегти", null, "Button.Secondary", () =>
        {
            if (ProjectStore.Get(p.Id) is not { } fresh) return;
            fresh.Instructions = box.Text;
            ProjectStore.Save(fresh);
            status.Text = "Збережено";
        });
        var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(save, Dock.Right);
        row.Children.Add(save);
        status.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(status);
        box.TextChanged += (_, _) => status.Text = box.Text == (ProjectStore.Get(p.Id)?.Instructions ?? "") ? "" : "Є незбережені зміни";
        s.Children.Add(row);
        return Kit.Card(s);
    }

    UIElement FilesCard(Project p)
    {
        var s = new StackPanel { Margin = new Thickness(16, 14, 16, 14) };
        var head = new DockPanel();
        var add = Kit.Button("Додати", "Plus", "Button.Secondary", () => AddFiles(p));
        DockPanel.SetDock(add, Dock.Right);
        head.Children.Add(add);
        head.Children.Add(Kit.Text("Файли", "Text.Headline"));
        s.Children.Add(head);
        var hint = Kit.Text(p.Files.Count == 0
            ? "Додай конспекти, код чи документи (PDF, Word, текст) — модель читатиме їх у кожному чаті проєкту."
            : $"{p.FileChars:N0} символів — модель бачить їх у кожному чаті проєкту.", "Text.Secondary");
        hint.Margin = new Thickness(0, 4, 0, 6);
        s.Children.Add(hint);
        foreach (var f in p.Files)
        {
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            string name = f.Name;
            var remove = Kit.IconButton("X", "Прибрати з проєкту", () =>
            {
                if (ProjectStore.Get(p.Id) is not { } fresh) return;
                fresh.Files.RemoveAll(x => x.Name == name);
                ProjectStore.Save(fresh);
            });
            remove.Width = remove.Height = 24;
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            var icon = new Icon { Kind = "FileText", Size = 15, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            icon.SetResourceReference(Icon.ForegroundProperty, "Brush.TextSecondary");
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            var t = Kit.Text(f.Name, "Text.Body", wrap: false);
            t.FontSize = 13;
            t.VerticalAlignment = VerticalAlignment.Center;
            t.ToolTip = $"{f.Name} · {f.Text.Length:N0} символів";
            row.Children.Add(t);
            s.Children.Add(row);
        }
        return Kit.Card(s);
    }

    void AddFiles(Project p)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Файли для проєкту «" + p.Name + "»",
            Multiselect = true,
            Filter = "Документи й код|*.txt;*.md;*.pdf;*.docx;*.csv;*.json;*.py;*.cs;*.js;*.ts;*.html;*.css;*.xml;*.yaml;*.yml;*.ps1;*.bat;*.c;*.cpp;*.h;*.java;*.go;*.rs;*.sql|Усі файли|*.*",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true || ProjectStore.Get(p.Id) is not { } fresh) return;
        var skipped = new List<string>();
        foreach (string path in dialog.FileNames)
        {
            string name = Path.GetFileName(path);
            string? text = TextExtractor.CanRead(path) ? TextExtractor.Read(path) : null;
            if (string.IsNullOrWhiteSpace(text)) { skipped.Add(name); continue; }
            fresh.Files.RemoveAll(x => x.Name == name);
            fresh.Files.Add(new AttachedFile { Name = name, Text = text, Chars = text.Length });
        }
        ProjectStore.Save(fresh);
        if (skipped.Count > 0)
            vm.ShowError("Не вдалося прочитати текст: " + string.Join(", ", skipped) + ". Підходять PDF, Word, текст і код.");
    }

    async Task EditAsync(Project p)
    {
        string? name = await InputSheet.AskAsync(this, "Назва проєкту", "", p.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        string? desc = await InputSheet.AskAsync(this, "Опис проєкту", "Коротко: для чого цей проєкт (можна лишити порожнім).", p.Description);
        if (ProjectStore.Get(p.Id) is not { } fresh) return;
        fresh.Name = name.Trim();
        if (desc != null) fresh.Description = desc.Trim();
        ProjectStore.Save(fresh);
    }

    async Task DeleteAsync(Project p)
    {
        if (!await ConfirmSheet.AskAsync(this, $"Видалити проєкт «{p.Name}»?",
                "Інструкція й файли проєкту зникнуть. Самі чати залишаться в «Недавніх».", "Видалити", destructive: true)) return;
        ProjectStore.Delete(p.Id);
        Show(null);
    }

    static string Plural(int n, string one, string few, string many)
    {
        int m10 = n % 10, m100 = n % 100;
        string w = m10 == 1 && m100 != 11 ? one : m10 is >= 2 and <= 4 && (m100 < 12 || m100 > 14) ? few : many;
        return $"{n} {w}";
    }

    /// <summary>Сітка карток у N колонок однакової ширини.</summary>
    sealed class UniformGrid2(int columns)
    {
        public readonly System.Windows.Controls.Primitives.UniformGrid Panel = new() { Columns = columns, Margin = new Thickness(0, 12, -12, 0) };
        public void Add(UIElement e) => Panel.Children.Add(e);
    }
}
