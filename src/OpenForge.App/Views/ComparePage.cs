// Open Forge — «Порівняння»: одне питання — до трьох моделей поруч.
// Моделі відповідають по черзі (щоб не ділити відеопам'ять), кожна колонка показує відповідь наживо,
// швидкість (токенів/с) і час. Внизу — поле питання, «Порівняти» і «Зупинити».
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using OpenForge.App.Controls;
using OpenForge.App.Shell;
using OpenForge.Core.Chat;
using OpenForge.Core.Storage;

namespace OpenForge.App.Views;

public sealed class ComparePage : UserControl
{
    sealed class Column
    {
        public ComboBox Picker = new() { MinWidth = 160 };
        public MarkdownView Answer = new();
        public TextBlock Stats = Kit.Text("", "Text.Caption", wrap: false);
        public TextBlock State = Kit.Text("", "Text.Secondary", wrap: false);
        public Card Card = new();
    }

    readonly ShellViewModel vm;
    readonly List<Column> columns = [];
    readonly Grid grid = new();
    readonly TextBox question;
    readonly Button run, stop, add;
    CancellationTokenSource? work;

    public ComparePage(ShellViewModel vm)
    {
        this.vm = vm;
        add = Kit.Button("Додати модель", "Plus", click: () => { AddColumn(null); Layout(); });
        var root = new DockPanel { Margin = new Thickness(24, 20, 24, 20) };

        // ── Шапка ──
        var head = new DockPanel { Margin = new Thickness(8, 0, 8, 16) };
        add.VerticalAlignment = VerticalAlignment.Top;
        add.Margin = new Thickness(16, 6, 0, 0);
        DockPanel.SetDock(add, Dock.Right);
        head.Children.Add(add);
        var titles = new StackPanel();
        titles.Children.Add(Kit.Text("Порівняння", "Text.LargeTitle", wrap: false));
        titles.Children.Add(Kit.Text("Одне питання — до трьох моделей. Вони відповідають по черзі, щоб не ділити відеопам'ять, і видно швидкість кожної.", "Text.Secondary"));
        head.Children.Add(titles);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        // ── Поле питання ──
        question = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 24, MaxHeight = 180, FontSize = 14,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalAlignment = VerticalAlignment.Center,
        };
        question.SetResourceReference(StyleProperty, "TextBox.Bare");
        Field.SetPlaceholder(question, "Питання для всіх моделей…   Ctrl+Enter — порівняти");
        question.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
            {
                e.Handled = true;
                _ = RunAsync();
            }
        };
        run = Kit.Button("Порівняти", "Columns3", "Button.Primary", () => _ = RunAsync());
        stop = Kit.Button("Зупинити", "Square", click: () => work?.Cancel());
        stop.Visibility = Visibility.Collapsed;
        var inner = new DockPanel();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 0, 0) };
        buttons.Children.Add(stop);
        buttons.Children.Add(run);
        stop.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(buttons, Dock.Right);
        inner.Children.Add(buttons);
        inner.Children.Add(question);
        var bottom = new Card { Content = inner, Padding = new Thickness(14, 10, 10, 10), CornerRadius = new CornerRadius(18), Margin = new Thickness(8, 12, 8, 0) };
        bottom.MouseLeftButtonUp += (_, _) => question.Focus();
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        root.Children.Add(grid);
        Content = root;

        Loaded += async (_, _) =>
        {
            // Колонки — одразу з уже відомих моделей; оновлення списку з Ollama може тривати кілька секунд.
            Build();
            await vm.Chat.RefreshModelsAsync();
            Build();
        };
    }

    void Build()
    {
        if (columns.Count == 0 && vm.Chat.Models.Count > 0)
        {
            var models = vm.Chat.Models.ToList();
            AddColumn(models.ElementAtOrDefault(0));
            AddColumn(models.ElementAtOrDefault(1) ?? models.ElementAtOrDefault(0));
        }
        else foreach (var c in columns) FillPicker(c, c.Picker.SelectedItem as string);
        Layout();
    }

    void FillPicker(Column c, string? select)
    {
        c.Picker.ItemsSource = vm.Chat.Models.ToList();
        c.Picker.SelectedItem = select != null && vm.Chat.Models.Contains(select) ? select : vm.Chat.Models.FirstOrDefault();
    }

    void AddColumn(string? model)
    {
        if (columns.Count >= 3) return;
        var c = new Column();
        FillPicker(c, model);
        c.Answer.IsReadOnly = true;
        c.Answer.Markdown = "";

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var remove = Kit.IconButton("X", "Прибрати колонку", () =>
        {
            if (columns.Count <= 1 || work != null) return;
            columns.Remove(c);
            Layout();
        });
        DockPanel.SetDock(remove, Dock.Right);
        head.Children.Add(remove);
        head.Children.Add(c.Picker);

        var body = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        body.Children.Add(head);
        var foot = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(c.Stats, Dock.Right);
        foot.Children.Add(c.Stats);
        foot.Children.Add(c.State);
        DockPanel.SetDock(foot, Dock.Bottom);
        body.Children.Add(foot);
        body.Children.Add(new ScrollViewer { Content = c.Answer, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        c.Card.Padding = new Thickness(14);
        c.Card.Content = body;
        c.Card.Margin = new Thickness(8, 0, 8, 0);
        columns.Add(c);
    }

    void Layout()
    {
        grid.Children.Clear();
        grid.ColumnDefinitions.Clear();
        for (int i = 0; i < columns.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(columns[i].Card, i);
            grid.Children.Add(columns[i].Card);
        }
        add.IsEnabled = columns.Count < 3 && work == null && vm.Chat.Models.Count > 0;
        run.IsEnabled = work == null && vm.Chat.Models.Count > 0;
        if (vm.Chat.Models.Count == 0)
        {
            // Без моделей порожні колонки нічого не пояснюють — показуємо, що робити.
            grid.Children.Clear();
            grid.ColumnDefinitions.Clear();
            var empty = Kit.Empty(Tone.Purple, "Columns3", "Спершу потрібні моделі",
                "Встанови дві-три моделі в «Моделях» — і тут побачиш їхні відповіді на одне питання поруч, зі швидкістю кожної.",
                Kit.Button("Відкрити «Моделі»", "Package", "Button.Primary", () => vm.Page = Shell.Page.Models));
            empty.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(empty);
        }
    }

    /// <summary>Для самоперевірки: поставити питання всім колонкам і повернути відповіді.</summary>
    internal async Task<string> SelfTestAsync(string q, TimeSpan timeout)
    {
        Build();
        question.Text = q;
        var t = RunAsync();
        var until = DateTime.Now + timeout;
        while (work != null && DateTime.Now < until) await Task.Delay(500);
        if (work != null) { work.Cancel(); }
        await t;
        return string.Join("\n", columns.Select(c => $"{c.Picker.SelectedItem}: [{c.Stats.Text}] [{c.State.Text}] {c.Answer.Markdown?.Replace('\n', ' ')}"));
    }

    async Task RunAsync()
    {
        if (work != null) return;
        string q = question.Text.Trim();
        if (q.Length == 0) { question.Focus(); return; }
        work = new CancellationTokenSource();
        run.IsEnabled = add.IsEnabled = false;
        stop.Visibility = Visibility.Visible;
        foreach (var c in columns)
        {
            c.Answer.Markdown = "";
            c.Stats.Text = "";
            c.State.Text = "Чекає своєї черги…";
            c.Picker.IsEnabled = false;
        }

        var settings = SettingsStore.Current;
        var options = new ChatOptions { ContextSize = settings.ContextSize, Temperature = settings.Temperature };
        var turns = new List<ChatTurn>();
        if (settings.SystemPrompt.Trim().Length > 0) turns.Add(new ChatTurn("system", settings.SystemPrompt.Trim()));
        turns.Add(new ChatTurn("user", q));

        try
        {
            foreach (var c in columns)
            {
                if (work.IsCancellationRequested) break;
                if (c.Picker.SelectedItem is not string model) { c.State.Text = "Модель не обрано."; continue; }
                c.State.Text = "Завантажує модель і думає…";
                var answer = new System.Text.StringBuilder();
                var sw = Stopwatch.StartNew();
                var lastPaint = TimeSpan.Zero;
                try
                {
                    await foreach (var chunk in OllamaChat.StreamAsync(model, turns, options, null, work.Token))
                    {
                        if (chunk.Content is { Length: > 0 } text)
                        {
                            answer.Append(text);
                            c.State.Text = "Пише…";
                            if (sw.Elapsed - lastPaint > TimeSpan.FromMilliseconds(120))
                            {
                                c.Answer.Markdown = answer.ToString();
                                lastPaint = sw.Elapsed;
                            }
                        }
                        else if (chunk.Thinking is { Length: > 0 }) c.State.Text = "Міркує…";
                        if (chunk.Done)
                            c.Stats.Text = $"{chunk.TokensPerSecond:0.#} ток/с · {sw.Elapsed.TotalSeconds:0.#} с";
                    }
                    c.Answer.Markdown = answer.ToString();
                    c.State.Text = "Готово";
                }
                catch (OperationCanceledException)
                {
                    c.Answer.Markdown = answer.ToString();
                    c.State.Text = "Зупинено";
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    c.State.Text = OllamaChat.Friendly(e.Message, model);
                }
            }
        }
        finally
        {
            foreach (var c in columns)
            {
                c.Picker.IsEnabled = true;
                if (c.State.Text == "Чекає своєї черги…") c.State.Text = "Зупинено";
            }
            work.Dispose();
            work = null;
            run.IsEnabled = true;
            add.IsEnabled = columns.Count < 3;
            stop.Visibility = Visibility.Collapsed;
        }
    }
}
