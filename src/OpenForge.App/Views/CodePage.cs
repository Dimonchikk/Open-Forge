// Open Forge — «Код»: агент працює в обраній папці проєкту. Ти пишеш завдання — модель сама створює файли,
// запускає команди й програми, робить скріншоти й виправляє помилки. Кожен крок видно (✓ / ✗), його можна
// розгорнути: вивід команди, вміст файлу, знімок вікна. Дозволи: «Питати завжди» / «Авто» / «Повний доступ».
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OpenForge.App.Controls;
using OpenForge.App.Services;
using OpenForge.App.Shell;
using OpenForge.Core.Agent;
using OpenForge.Core.Chat;
using OpenForge.Core.Ollama;
using OpenForge.Core.Storage;

namespace OpenForge.App.Views;

public sealed class CodePage : UserControl
{
    /// <summary>Розмова з агентом в одній папці: свій агент і своя стрічка кроків.</summary>
    sealed class Session
    {
        public required AgentRunner Runner;
        public readonly StackPanel Feed = new();
    }

    readonly ShellViewModel vm;
    readonly Dictionary<string, Session> sessions = new(StringComparer.OrdinalIgnoreCase);
    Session? current;

    readonly TextBlock title = Kit.Text("", "Text.LargeTitle", wrap: false);
    readonly TextBlock path = Kit.Text("", "Text.Secondary", wrap: false);
    readonly ComboBox models = new() { MinWidth = 200 };
    readonly SegmentedControl permission = new();
    readonly ScrollViewer scroller = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly TextBox input;
    readonly Button send, stop;
    readonly TextBlock status = Kit.Text("", "Text.Caption", wrap: false);
    CancellationTokenSource? work;

    // Поточний блок тексту моделі (дописується шматочками).
    MarkdownView? answer;
    readonly System.Text.StringBuilder answerText = new();
    DateTime lastPaint;

    public CodePage(ShellViewModel vm)
    {
        this.vm = vm;
        var root = new DockPanel { Margin = new Thickness(24, 20, 24, 16) };

        // ── Шапка: проєкт і кнопки ──
        var head = new DockPanel { Margin = new Thickness(8, 0, 8, 8) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        void Act(Button b) { b.Margin = new Thickness(8, 0, 0, 0); actions.Children.Add(b); }
        Act(Kit.Button("Відкрити папку", "FolderOpen", click: () => { if (vm.ProjectFolder is { } f) Launcher.Open(f); }));
        Act(Kit.Button("Інша папка", "FolderCode", click: () => vm.PickProjectCommand.Execute(null)));
        Act(Kit.Button("Нова розмова", "MessageSquarePlus", click: NewConversation));
        DockPanel.SetDock(actions, Dock.Right);
        head.Children.Add(actions);
        var titles = new StackPanel();
        titles.Children.Add(title);
        titles.Children.Add(path);
        head.Children.Add(titles);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        // ── Модель і дозволи ──
        var bar = new WrapPanel { Margin = new Thickness(8, 4, 8, 12) };
        var modelLabel = Kit.Text("Модель", "Text.Secondary", wrap: false);
        modelLabel.VerticalAlignment = VerticalAlignment.Center;
        modelLabel.Margin = new Thickness(0, 0, 8, 0);
        bar.Children.Add(modelLabel);
        models.Margin = new Thickness(0, 0, 20, 6);
        models.SelectionChanged += (_, _) =>
        {
            if (models.SelectedItem is string m) SettingsStore.Update(s => s.AgentModel = m);
        };
        bar.Children.Add(models);
        foreach (string p in new[] { "Питати завжди", "Авто", "Повний доступ" })
            permission.Items.Add(new SegmentedItem { Content = p });
        permission.SelectedIndex = 1;
        permission.Margin = new Thickness(0, 0, 0, 6);
        permission.ToolTip = "Питати завжди — кожну дію підтверджуєш ти.\nАвто — файли агент змінює сам, а команди, запуск програм і видалення — з твого дозволу.\nПовний доступ — без підтверджень (лише для папок, які не шкода).";
        bar.Children.Add(permission);
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);

        // ── Поле завдання ──
        input = Kit.Area("", 76);
        Field.SetPlaceholder(input, "Що зробити? Наприклад: «Зроби калькулятор на Python з вікном» · Enter — надіслати, Shift+Enter — новий рядок");
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                _ = RunAsync();
            }
        };
        send = Kit.Button("Надіслати", "Send", "Button.Primary", () => _ = RunAsync());
        stop = Kit.Button("Зупинити", "Square", "Button.Destructive", () => work?.Cancel());
        stop.Visibility = Visibility.Collapsed;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(10, 0, 0, 0) };
        buttons.Children.Add(stop);
        buttons.Children.Add(send);
        var bottom = new DockPanel { Margin = new Thickness(8, 8, 8, 0) };
        status.Margin = new Thickness(2, 0, 0, 6);
        DockPanel.SetDock(status, Dock.Top);
        bottom.Children.Add(status);
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(input);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        root.Children.Add(scroller);
        Content = root;

        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.ProjectFolder)) Dispatcher.BeginInvoke(SwitchProject);
        };
        Loaded += async (_, _) =>
        {
            SwitchProject();
            await vm.Chat.RefreshModelsAsync();
            FillModels();
            input.Focus();
        };
    }

    void FillModels()
    {
        string? keep = models.SelectedItem as string ?? SettingsStore.Current.AgentModel;
        models.ItemsSource = vm.Chat.Models.ToList();
        models.SelectedItem = keep != null && vm.Chat.Models.Contains(keep) ? keep : PreferredModel();
    }

    /// <summary>Якщо агентну модель ще не обрано — перша модель для коду, інакше перша встановлена.</summary>
    string? PreferredModel() =>
        vm.Chat.Models.FirstOrDefault(m => m.Contains("coder", StringComparison.OrdinalIgnoreCase))
        ?? vm.Chat.Models.FirstOrDefault(m => m.Contains("qwen", StringComparison.OrdinalIgnoreCase))
        ?? vm.Chat.Models.FirstOrDefault();

    void SwitchProject()
    {
        if (vm.ProjectFolder is not { } folder) return;
        if (current != null && string.Equals(current.Runner.Folder, Path.GetFullPath(folder).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) return;
        if (work != null) work.Cancel();

        if (!sessions.TryGetValue(folder, out var s))
        {
            s = new Session { Runner = new AgentRunner(folder) };
            s.Feed.Margin = new Thickness(8, 0, 8, 12);
            s.Feed.Children.Add(Welcome());
            sessions[folder] = s;
        }
        current = s;
        scroller.Content = s.Feed;
        answer = null;
        string name = Path.GetFileName(folder.TrimEnd('\\', '/'));
        title.Text = name.Length > 0 ? name : folder;
        path.Text = folder;
        status.Text = "";

        SettingsStore.Update(st =>
        {
            st.RecentProjects.RemoveAll(p => string.Equals(p, folder, StringComparison.OrdinalIgnoreCase));
            st.RecentProjects.Insert(0, folder);
            if (st.RecentProjects.Count > 10) st.RecentProjects.RemoveRange(10, st.RecentProjects.Count - 10);
        });
    }

    UIElement Welcome()
    {
        var hint = "Опиши, що потрібно зробити, — агент сам створить файли, запустить програму, подивиться на результат і виправить помилки. " +
                   "Працює лише в цій папці. Якщо агент зупинився — напиши «продовжуй».";
        return Kit.Empty(Tone.Purple, "SquareTerminal", "Що зробимо?", hint);
    }

    void NewConversation()
    {
        if (current == null || work != null) return;
        current.Runner.Reset();
        current.Runner.StopPrograms();
        current.Feed.Children.Clear();
        current.Feed.Children.Add(Welcome());
        answer = null;
        status.Text = "";
    }

    AgentPermission Permission => permission.SelectedIndex switch
    {
        0 => AgentPermission.Manual,
        2 => AgentPermission.Full,
        _ => AgentPermission.Auto,
    };

    // ── Запуск ──

    async Task RunAsync()
    {
        if (work != null || current == null) return;
        string task = input.Text.Trim();
        if (task.Length == 0) { input.Focus(); return; }
        if (models.SelectedItem is not string model)
        {
            vm.Error = "Немає моделі для агента — завантаж модель для коду в «Моделях» (наприклад, Qwen 2.5 Coder).";
            return;
        }

        var session = current;
        var runner = session.Runner;
        if (session.Feed.Children.Count == 1 && session.Feed.Children[0] is StackPanel) session.Feed.Children.Clear();   // прибрати привітання
        input.Text = "";
        AddUser(task);
        answer = null;
        work = new CancellationTokenSource();
        send.Visibility = Visibility.Collapsed;
        stop.Visibility = Visibility.Visible;
        permission.IsEnabled = models.IsEnabled = false;
        status.Text = "Завантажує модель…";

        runner.Model = model;
        runner.Permission = Permission;
        try
        {
            var abilities = await OllamaChat.AbilitiesAsync(model, work.Token);
            runner.ModelSeesImages = abilities.Vision;
            if (!abilities.Tools)
                AddNotice("Схоже, «" + model + "» не вміє користуватися інструментами. Якщо агент нічого не робитиме — обери модель для коду (Qwen 2.5 Coder, Qwen 3, Llama 3.1).", warn: true);
        }
        catch (Exception e) when (e is not OperationCanceledException) { runner.ModelSeesImages = false; }

        void Ui(Action a) => Dispatcher.BeginInvoke(a);
        Action<string> onText = t => Ui(() => AppendText(t));
        Action<bool> onThink = on => Ui(() => status.Text = on ? "Міркує…" : "Пише…");
        Action<AgentStep> onStart = s => Ui(() => StartStep(s));
        Action<AgentStep> onDone = s => Ui(() => FinishStep(s));
        Action<string> onNotice = n => Ui(() => AddNotice(n));
        runner.TextReceived += onText;
        runner.ThinkingChanged += onThink;
        runner.StepStarted += onStart;
        runner.StepFinished += onDone;
        runner.Notice += onNotice;
        runner.Confirm = (tool, what) => Dispatcher.InvokeAsync(() => AskAsync(tool, what)).Task.Unwrap();

        try
        {
            var token = work.Token;
            await Task.Run(() => runner.RunAsync(task, null, token), token);
            status.Text = "Готово";
        }
        catch (OperationCanceledException)
        {
            AddNotice("Зупинено. Зроблене лишилось у папці — напиши «продовжуй», щоб агент продовжив.");
            status.Text = "Зупинено";
        }
        catch (Exception e)
        {
            AddNotice(e is FriendlyException ? e.Message : OllamaChat.Friendly(e.Message, model), warn: true);
            status.Text = "Помилка";
        }
        finally
        {
            runner.TextReceived -= onText;
            runner.ThinkingChanged -= onThink;
            runner.StepStarted -= onStart;
            runner.StepFinished -= onDone;
            runner.Notice -= onNotice;
            await Dispatcher.InvokeAsync(() => { });   // дочекатися подій, що ще в черзі
            FlushText();
            work.Dispose();
            work = null;
            send.Visibility = Visibility.Visible;
            stop.Visibility = Visibility.Collapsed;
            permission.IsEnabled = models.IsEnabled = true;
            input.Focus();
        }
    }

    async Task<bool> AskAsync(string tool, string what)
    {
        string text = tool switch
        {
            "run_command" => "Агент хоче виконати команду в папці проєкту:\n\n" + what,
            "start_program" => "Агент хоче запустити програму:\n\n" + what,
            "delete_file" => "Агент хоче видалити файл:\n\n" + what,
            _ => what,
        };
        return await ConfirmSheet.AskAsync(this, "Дозволити дію?", text, "Дозволити", destructive: tool == "delete_file");
    }

    // ── Стрічка ──

    Panel? Feed => current?.Feed;

    void ScrollDown() => scroller.ScrollToEnd();

    void AddUser(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.OnAccent");
        t.SetResourceReference(StyleProperty, "Text.Body");
        t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.OnAccent");
        var b = new Border
        {
            Child = t,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 9, 14, 9),
            HorizontalAlignment = HorizontalAlignment.Right,
            MaxWidth = 620,
            Margin = new Thickness(60, 14, 0, 6),
        };
        b.SetResourceReference(Border.BackgroundProperty, "Brush.Accent");
        Feed?.Children.Add(b);
        ScrollDown();
    }

    void AppendText(string t)
    {
        if (Feed == null) return;
        if (answer == null)
        {
            answer = new MarkdownView { Margin = new Thickness(0, 6, 0, 6), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
            answerText.Clear();
            Feed.Children.Add(answer);
        }
        answerText.Append(t);
        status.Text = "Пише…";
        if (DateTime.Now - lastPaint > TimeSpan.FromMilliseconds(120)) FlushText();
    }

    void FlushText()
    {
        if (answer == null) return;
        string text = StripThink(answerText.ToString()).Trim();
        if (text.Length == 0) return;
        answer.Markdown = text;
        lastPaint = DateTime.Now;
        ScrollDown();
    }

    static string StripThink(string s)
    {
        int a;
        while ((a = s.IndexOf("<think>", StringComparison.Ordinal)) >= 0)
        {
            int b = s.IndexOf("</think>", a, StringComparison.Ordinal);
            s = b < 0 ? s[..a] : s[..a] + s[(b + 8)..];
        }
        return s;
    }

    readonly Dictionary<AgentStep, (Pill pill, TextBlock summary, StackPanel details, Button head)> steps = [];

    void StartStep(AgentStep s)
    {
        FlushText();
        if (answer != null && answerText.ToString().Trim().Length == 0) Feed?.Children.Remove(answer);
        answer = null;
        status.Text = s.Title;

        var pill = new Pill { Tone = Tone.Neutral, Text = "…", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        var name = Kit.Text(s.Title, "Text.Body", wrap: false);
        var summary = Kit.Text("", "Text.Caption", wrap: false);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(name);
        texts.Children.Add(summary);
        var row = new DockPanel();
        DockPanel.SetDock(pill, Dock.Left);
        row.Children.Add(pill);
        row.Children.Add(texts);

        var details = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
        var head = new Button { Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Cursor = Cursors.Hand, IsEnabled = false };
        head.SetResourceReference(StyleProperty, "Button.Plain");
        head.Click += (_, _) => details.Visibility = details.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

        var body = new StackPanel { Margin = new Thickness(12, 8, 12, 8) };
        body.Children.Add(head);
        body.Children.Add(details);
        var card = Kit.Card(body);
        card.Margin = new Thickness(0, 3, 0, 3);
        Feed?.Children.Add(card);
        steps[s] = (pill, summary, details, head);
        ScrollDown();
    }

    void FinishStep(AgentStep s)
    {
        if (!steps.Remove(s, out var v)) return;
        v.pill.Tone = s.Ok == true ? Tone.Success : Tone.Danger;
        v.pill.Text = s.Ok == true ? "✓" : "✗";
        v.summary.Text = s.Ok == true && s.Tool != "run_command" ? "" : s.Summary;
        if (v.summary.Text.Length == 0) v.summary.Visibility = Visibility.Collapsed;

        if (s.Image is { } img && ImageOf(img) is { } bmp)
        {
            var image = new Image { Source = bmp, MaxHeight = 420, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
            v.details.Children.Add(image);
            v.details.Visibility = Visibility.Visible;   // знімки показуємо одразу
        }
        if (s.Detail.Trim().Length > 0)
        {
            var box = new TextBox
            {
                Text = s.Detail,
                IsReadOnly = true,
                TextWrapping = TextWrapping.Wrap,
                MaxHeight = 320,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontFamily = new FontFamily("Cascadia Mono, Consolas"),
                FontSize = 12,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(10, 8, 10, 8),
            };
            box.SetResourceReference(BackgroundProperty, "Brush.CodeBg");
            box.SetResourceReference(ForegroundProperty, "Brush.TextPrimary");
            v.details.Children.Add(box);
        }
        v.head.IsEnabled = v.details.Children.Count > 0;
        status.Text = "Думає над наступним кроком…";
        ScrollDown();
    }

    static BitmapImage? ImageOf(string b64)
    {
        try
        {
            var bmp = new BitmapImage();
            using var ms = new MemoryStream(Convert.FromBase64String(b64));
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception e) when (e is FormatException or NotSupportedException or IOException) { return null; }
    }

    void AddNotice(string text, bool warn = false)
    {
        if (text.Length == 0) return;
        FlushText();
        answer = null;
        var t = Kit.Text((warn ? "⚠ " : "↻ ") + text, "Text.Secondary");
        if (warn) t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger");
        t.Margin = new Thickness(2, 6, 0, 6);
        Feed?.Children.Add(t);
        ScrollDown();
    }
}
