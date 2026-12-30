// Open Forge — «Код»: агент працює в обраній папці проєкту. Ти пишеш завдання — модель сама створює файли,
// запускає команди й програми, робить скріншоти й виправляє помилки. Кожен крок видно (✓ / ✗), його можна
// розгорнути: вивід команди, вміст файлу, знімок вікна. Дозволи: «Питати завжди» / «Авто» / «Повний доступ».
// Розмова кожного проєкту зберігається на диск — після перезапуску програми все видно, і «продовжуй» працює.
// Кроки й створені файли дублюються в правій панелі («Прогрес», «Результати»).
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OpenForge.App.Controls;
using OpenForge.App.Shell;
using OpenForge.Core.Agent;
using OpenForge.Core.Chat;
using OpenForge.Core.Ollama;
using OpenForge.Core.Storage;

namespace OpenForge.App.Views;

public sealed class CodePage : UserControl
{
    /// <summary>Розмова з агентом в одній папці: свій агент, своя стрічка, свої кроки й файли.</summary>
    sealed class Session
    {
        public required AgentRunner Runner;
        public required AgentSessionData Data;
        public readonly StackPanel Feed = new() { Margin = new Thickness(8, 0, 8, 12) };
        public readonly ObservableCollection<AgentStepRow> Steps = [];
        public readonly ObservableCollection<string> Files = [];
        public CancellationTokenSource? Work;
        public string Status = "";

        // Поточний блок тексту моделі (дописується шматочками).
        public MarkdownView? Answer;
        public AgentFeedEntry? AnswerEntry;
        public readonly StringBuilder AnswerText = new();
        public DateTime LastPaint;
        public readonly Dictionary<AgentStep, (Pill Pill, TextBlock Summary, StackPanel Details, Button Head, AgentStepRow Row)> Running = [];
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
    readonly StatusDot busyDot = new() { Tone = Tone.Success, IsPulsing = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 8, 0) };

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
        Act(Kit.Button("Нова розмова", "MessageSquarePlus", click: () => _ = NewConversationAsync()));
        DockPanel.SetDock(actions, Dock.Right);
        head.Children.Add(actions);
        var titles = new StackPanel();
        titles.Children.Add(title);
        titles.Children.Add(path);
        head.Children.Add(titles);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        // ── Поле завдання: як у чаті — картка з полем, нижче модель, дозволи й кругла кнопка ──
        input = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 24, MaxHeight = 200, FontSize = 14,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        input.SetResourceReference(StyleProperty, "TextBox.Bare");
        Field.SetPlaceholder(input, "Що зробити? Наприклад: «Зроби калькулятор на Python з вікном»");
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                _ = RunAsync();
            }
        };
        send = new Button { ToolTip = "Надіслати (Enter) · Shift+Enter — новий рядок" };
        send.SetResourceReference(StyleProperty, "Button.Send");
        send.Click += (_, _) => _ = RunAsync();
        stop = new Button { ToolTip = "Зупинити агента" };
        stop.SetResourceReference(StyleProperty, "Button.Send");
        Ui.SetIcon(stop, "Square");
        Ui.SetIconSize(stop, 13);
        stop.Click += (_, _) => current?.Work?.Cancel();
        stop.Visibility = Visibility.Collapsed;
        var sendBox = new Grid { VerticalAlignment = VerticalAlignment.Center };
        sendBox.Children.Add(send);
        sendBox.Children.Add(stop);

        models.MinWidth = 170;
        models.MaxWidth = 260;
        models.VerticalAlignment = VerticalAlignment.Center;
        models.ToolTip = "Модель агента — краще та, що вміє інструменти (Qwen 3, Qwen 2.5 Coder…)";
        models.SelectionChanged += (_, _) =>
        {
            if (models.SelectedItem is string m && vm.Chat.Models.Contains(m)) SettingsStore.Update(s => s.AgentModel = m);
        };
        foreach (string p in new[] { "Питати завжди", "Авто", "Повний доступ" })
            permission.Items.Add(new SegmentedItem { Content = p });
        permission.SelectedIndex = 1;
        permission.VerticalAlignment = VerticalAlignment.Center;
        permission.Margin = new Thickness(0, 0, 8, 0);
        permission.ToolTip = "Питати завжди — кожну дію підтверджуєш ти.\nАвто — файли агент змінює сам, а команди, запуск програм і видалення — з твого дозволу.\nПовний доступ — без підтверджень (лише для папок, які не шкода).";

        var tools = new DockPanel { Margin = new Thickness(-2, 8, 0, 0) };
        DockPanel.SetDock(sendBox, Dock.Right);
        tools.Children.Add(sendBox);
        models.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(models, Dock.Right);
        tools.Children.Add(models);
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(permission);
        tools.Children.Add(left);

        var composerBody = new StackPanel();
        composerBody.Children.Add(input);
        composerBody.Children.Add(tools);
        var composer = new Card { Content = composerBody, Padding = new Thickness(14, 10, 10, 10), CornerRadius = new CornerRadius(18), MaxWidth = 860 };
        composer.MouseLeftButtonUp += (_, _) => input.Focus();

        var bottom = new StackPanel { Margin = new Thickness(8, 8, 8, 0) };
        var statusLine = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 6), MinHeight = 18, MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Stretch };
        statusLine.Children.Add(busyDot);
        statusLine.Children.Add(status);
        busyDot.Visibility = Visibility.Collapsed;
        bottom.Children.Add(statusLine);
        bottom.Children.Add(composer);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        root.Children.Add(scroller);
        Content = root;

        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.ProjectFolder)) Dispatcher.BeginInvoke(SwitchProject);
        };
        // Завантажили чи видалили модель — список оновлюється одразу.
        vm.Chat.Models.CollectionChanged += (_, _) => Dispatcher.BeginInvoke(FillModels);
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true && current != null) vm.ShowAgentPanel(current.Steps, current.Files);
        };
        Loaded += async (_, _) =>
        {
            SwitchProject();
            FillModels();
            await vm.Chat.RefreshModelsAsync();
            FillModels();
            input.Focus();
        };
    }

    void FillModels()
    {
        if (vm.Chat.Models.Count == 0)
        {
            // Порожній список виглядає як збій — кажемо прямо, чого бракує.
            models.ItemsSource = new[] { "Немає моделей" };
            models.SelectedIndex = 0;
            models.IsEnabled = false;
            return;
        }
        models.IsEnabled = current?.Work == null;
        string? keep = models.SelectedItem as string is { } sel && vm.Chat.Models.Contains(sel) ? sel : SettingsStore.Current.AgentModel;
        models.ItemsSource = vm.Chat.Models.ToList();
        models.SelectedItem = keep != null && vm.Chat.Models.Contains(keep) ? keep : PreferredModel();
    }

    /// <summary>Якщо агентну модель ще не обрано — перша модель для коду, інакше перша встановлена.</summary>
    string? PreferredModel() =>
        vm.Chat.Models.FirstOrDefault(m => m.Contains("coder", StringComparison.OrdinalIgnoreCase))
        ?? vm.Chat.Models.FirstOrDefault(m => m.Contains("qwen", StringComparison.OrdinalIgnoreCase))
        ?? vm.Chat.Models.FirstOrDefault();

    // ── Проєкти ──

    void SwitchProject()
    {
        if (vm.ProjectFolder is not { } folder) return;
        string full = Path.GetFullPath(folder).TrimEnd('\\', '/');
        if (current != null && string.Equals(current.Runner.Folder, full, StringComparison.OrdinalIgnoreCase)) return;

        if (!sessions.TryGetValue(full, out var s))
        {
            s = new Session { Runner = new AgentRunner(full), Data = AgentSessions.Load(full) ?? new AgentSessionData { Folder = full } };
            s.Data.Folder = full;
            s.Runner.ImportHistory(s.Data.History);
            foreach (string f in s.Data.Files) s.Files.Add(f);
            Restore(s);
            sessions[full] = s;
        }
        current = s;
        scroller.Content = s.Feed;
        string name = Path.GetFileName(full);
        title.Text = name.Length > 0 ? name : full;
        path.Text = full;
        UpdateRunState();
        vm.ShowAgentPanel(s.Steps, s.Files);
        Dispatcher.BeginInvoke(() => scroller.ScrollToEnd(), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    static UIElement Welcome()
    {
        var hint = "Опиши, що потрібно зробити, — агент сам створить файли, запустить програму, подивиться на результат і виправить помилки. " +
                   "Працює лише в цій папці. Якщо агент зупинився — напиши «продовжуй». Розмова зберігається й після закриття програми.";
        return Kit.Empty(Tone.Teal, "SquareTerminal", "Що зробимо?", hint);
    }

    /// <summary>Показати збережену стрічку проєкту.</summary>
    void Restore(Session s)
    {
        s.Feed.Children.Clear();
        s.Steps.Clear();
        if (s.Data.Feed.Count == 0)
        {
            s.Feed.Children.Add(Welcome());
            return;
        }
        foreach (var e in s.Data.Feed)
            switch (e.Kind)
            {
                case "user": s.Feed.Children.Add(UserBubble(e.Text)); break;
                case "notice": s.Feed.Children.Add(Notice(e.Text, e.Warn)); break;
                case "step":
                    var card = StepCard(e.Text, out var pill, out var summary, out var details, out var headButton);
                    FillStep(pill, summary, details, headButton, e.Ok == true, e.Summary, e.Detail, e.Image, showImage: false);
                    s.Feed.Children.Add(card);
                    s.Steps.Add(new AgentStepRow(e.Text) { Tone = e.Ok == true ? "Success" : "Danger", Running = false });
                    break;
                default:
                    if (e.Text.Trim().Length > 0) s.Feed.Children.Add(new MarkdownView { Markdown = e.Text, Margin = new Thickness(0, 6, 0, 6) });
                    break;
            }
        // У правій панелі — кроки лише останніх завдань.
        while (s.Steps.Count > 40) s.Steps.RemoveAt(0);
    }

    async Task NewConversationAsync()
    {
        if (current is not { } s || s.Work != null) return;
        if (s.Data.Feed.Count > 0 && !await ConfirmSheet.AskAsync(this, "Почати нову розмову?",
                "Агент забуде цю розмову, а програми й сервери, які він запустив, буде зупинено. Файли в папці проєкту залишаться.", "Почати"))
            return;
        s.Runner.Reset();
        s.Runner.StopPrograms();
        AgentSessions.Delete(s.Data.Folder);
        s.Data.Feed.Clear();
        s.Data.History.Clear();
        s.Data.Files.Clear();
        s.Files.Clear();
        s.Steps.Clear();
        s.Answer = null;
        s.AnswerEntry = null;
        s.Feed.Children.Clear();
        s.Feed.Children.Add(Welcome());
        s.Status = "";
        UpdateRunState();
        vm.RefreshAgentPanel();
    }

    AgentPermission Permission => permission.SelectedIndex switch
    {
        0 => AgentPermission.Manual,
        2 => AgentPermission.Full,
        _ => AgentPermission.Auto,
    };

    void UpdateRunState()
    {
        bool running = current?.Work != null;
        send.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        stop.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        permission.IsEnabled = !running;
        models.IsEnabled = !running && vm.Chat.Models.Count > 0;
        busyDot.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        status.Text = current?.Status ?? "";
    }

    void SetStatus(Session s, string text)
    {
        s.Status = text;
        if (ReferenceEquals(s, current)) status.Text = text;
    }

    // ── Запуск ──

    /// <summary>Для самоперевірки (/selftest): дати агенту завдання з повним доступом і дочекатися кінця.</summary>
    internal async Task<string> SelfTestAsync(string task, TimeSpan timeout)
    {
        permission.SelectedIndex = 2;
        input.Text = task;
        var run = RunAsync();
        var until = DateTime.Now + timeout;
        await Task.Delay(500);
        while (current?.Work != null && DateTime.Now < until) await Task.Delay(500);
        if (current?.Work != null) { current.Work.Cancel(); await run; return "TIMEOUT"; }
        await run;
        return current == null ? "no session" : string.Join("\n", current.Data.Feed.Select(f => $"[{f.Kind}{(f.Ok is { } ok ? (ok ? " ok" : " FAIL") : "")}] {f.Text} {f.Summary}".Trim()));
    }

    async Task RunAsync()
    {
        if (current is not { } s || s.Work != null) return;
        string task = input.Text.Trim();
        if (task.Length == 0) { input.Focus(); return; }
        if (models.SelectedItem is not string model)
        {
            vm.Error = vm.OllamaRunning
                ? "Немає моделі для агента — завантаж модель для коду в «Моделях» (наприклад, Qwen 2.5 Coder)."
                : "Ollama не запущена — запусти її кнопкою «Ollama» вгорі, і моделі з'являться.";
            return;
        }

        var runner = s.Runner;
        if (s.Data.Feed.Count == 0) s.Feed.Children.Clear();   // прибрати привітання
        input.Text = "";
        AddUser(s, task);
        s.Answer = null;
        s.AnswerEntry = null;
        s.Work = new CancellationTokenSource();
        SetStatus(s, "Завантажує модель…");
        UpdateRunState();

        runner.Model = model;
        runner.Permission = Permission;
        try
        {
            var abilities = await OllamaChat.AbilitiesAsync(model, s.Work.Token);
            runner.ModelSeesImages = abilities.Vision;
            if (!abilities.Tools)
                AddNotice(s, "Схоже, «" + model + "» не вміє користуватися інструментами. Якщо агент нічого не робитиме — обери модель для коду (Qwen 2.5 Coder, Qwen 3, Llama 3.1).", warn: true);
        }
        catch (Exception e) when (e is not OperationCanceledException) { runner.ModelSeesImages = false; }

        void Ui(Action a) => Dispatcher.BeginInvoke(a);
        Action<string> onText = t => Ui(() => AppendText(s, t));
        Action<bool> onThink = on => Ui(() => SetStatus(s, on ? "Модель думає над наступним кроком…" : "Пише…"));
        Action<AgentStep> onStart = st => Ui(() => StartStep(s, st));
        Action<AgentStep> onDone = st => Ui(() => FinishStep(s, st));
        Action<string> onNotice = n => Ui(() => AddNotice(s, n));
        Action<string> onFile = f => Ui(() => AddFile(s, f));
        runner.TextReceived += onText;
        runner.ThinkingChanged += onThink;
        runner.StepStarted += onStart;
        runner.StepFinished += onDone;
        runner.Notice += onNotice;
        runner.FileChanged += onFile;
        runner.Confirm = (tool, what) => Dispatcher.InvokeAsync(() => AskAsync(s, tool, what)).Task.Unwrap();

        string finalStatus = "Готово";
        try
        {
            var token = s.Work.Token;
            await Task.Run(() => runner.RunAsync(task, null, token), token);
        }
        catch (OperationCanceledException)
        {
            AddNotice(s, "Зупинено. Зроблене лишилось у папці — напиши «продовжуй», щоб агент продовжив.");
            finalStatus = "Зупинено";
        }
        catch (Exception e)
        {
            AddNotice(s, e is FriendlyException ? e.Message : OllamaChat.Friendly(e.Message, model), warn: true);
            finalStatus = "Помилка";
        }
        finally
        {
            runner.TextReceived -= onText;
            runner.ThinkingChanged -= onThink;
            runner.StepStarted -= onStart;
            runner.StepFinished -= onDone;
            runner.Notice -= onNotice;
            runner.FileChanged -= onFile;
            await Dispatcher.InvokeAsync(() => { });   // дочекатися подій, що ще в черзі
            EndText(s);
            foreach (var r in s.Running.Values) { r.Row.Running = false; r.Row.Tone = "Danger"; }
            s.Running.Clear();
            s.Work.Dispose();
            s.Work = null;
            s.Data.History = runner.ExportHistory();
            AgentSessions.Save(s.Data);
            SetStatus(s, finalStatus);
            UpdateRunState();
            string project = Path.GetFileName(s.Data.Folder);
            Services.Notifier.Done(finalStatus == "Готово" ? "Агент закінчив — " + project : "Агент: " + finalStatus.ToLowerInvariant() + " — " + project,
                                   s.Data.Feed.LastOrDefault(f => f.Kind == "text")?.Text ?? task);
            if (ReferenceEquals(s, current)) input.Focus();
        }
    }

    async Task<bool> AskAsync(Session s, string tool, string what)
    {
        // Якщо зараз відкрито інше вікно (аркуш), дочекатися, поки його закриють, — не закривати його мовчки.
        var sheets = SheetHost.For(this);
        while (sheets is { IsSheetOpen: true } && s.Work is { IsCancellationRequested: false })
            await Task.Delay(300);
        if (s.Work is null or { IsCancellationRequested: true }) return false;
        if (!ReferenceEquals(s, current)) vm.ProjectFolder = s.Data.Folder;
        vm.Page = Shell.Page.Code;
        SetStatus(s, "Чекає твого дозволу…");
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

    void ScrollDown(Session s)
    {
        if (ReferenceEquals(s, current)) scroller.ScrollToEnd();
    }

    static Border UserBubble(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(StyleProperty, "Text.Body");
        t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextPrimary");
        var b = new Border
        {
            Child = t,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 9, 14, 10),
            HorizontalAlignment = HorizontalAlignment.Right,
            MaxWidth = 620,
            Margin = new Thickness(60, 14, 0, 6),
        };
        b.SetResourceReference(Border.BackgroundProperty, "Brush.UserBubble");
        return b;
    }

    void AddUser(Session s, string text)
    {
        s.Feed.Children.Add(UserBubble(text));
        s.Data.Feed.Add(new AgentFeedEntry { Kind = "user", Text = text });
        AgentSessions.Save(s.Data);
        ScrollDown(s);
    }

    void AppendText(Session s, string t)
    {
        if (s.Answer == null)
        {
            s.Answer = new MarkdownView { Margin = new Thickness(0, 6, 0, 6) };
            s.AnswerText.Clear();
            s.AnswerEntry = new AgentFeedEntry { Kind = "text" };
            s.Data.Feed.Add(s.AnswerEntry);
            s.Feed.Children.Add(s.Answer);
        }
        s.AnswerText.Append(t);
        SetStatus(s, "Пише…");
        // Довгий текст перемальовуємо рідше — інакше стрічка гальмує.
        int interval = s.AnswerText.Length < 3000 ? 120 : s.AnswerText.Length < 10000 ? 300 : 600;
        if (DateTime.Now - s.LastPaint > TimeSpan.FromMilliseconds(interval)) FlushText(s);
    }

    void FlushText(Session s)
    {
        if (s.Answer == null) return;
        string text = StripThink(s.AnswerText.ToString()).Trim();
        if (s.AnswerEntry != null) s.AnswerEntry.Text = text;
        if (text.Length == 0) return;
        s.Answer.Markdown = text;
        s.LastPaint = DateTime.Now;
        ScrollDown(s);
    }

    /// <summary>Закінчити поточний блок тексту (перед кроком чи приміткою); порожній — прибрати.</summary>
    void EndText(Session s)
    {
        FlushText(s);
        if (s.Answer != null && StripThink(s.AnswerText.ToString()).Trim().Length == 0)
        {
            s.Feed.Children.Remove(s.Answer);
            if (s.AnswerEntry != null) s.Data.Feed.Remove(s.AnswerEntry);
        }
        s.Answer = null;
        s.AnswerEntry = null;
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

    static Card StepCard(string titleText, out Pill pill, out TextBlock summary, out StackPanel details, out Button head)
    {
        pill = new Pill { Tone = Tone.Neutral, Text = "…", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        var name = Kit.Text(titleText, "Text.Body", wrap: false);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        summary = Kit.Text("", "Text.Caption", wrap: false);
        summary.TextTrimming = TextTrimming.CharacterEllipsis;
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(name);
        texts.Children.Add(summary);
        var row = new DockPanel();
        DockPanel.SetDock(pill, Dock.Left);
        row.Children.Add(pill);
        row.Children.Add(texts);

        var d = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
        details = d;
        head = new Button { Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Cursor = Cursors.Arrow, IsHitTestVisible = false };
        head.SetResourceReference(StyleProperty, "Button.Plain");
        head.Click += (_, _) => d.Visibility = d.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

        var body = new StackPanel { Margin = new Thickness(12, 8, 12, 8) };
        body.Children.Add(head);
        body.Children.Add(d);
        var card = Kit.Card(body);
        card.Margin = new Thickness(0, 3, 0, 3);
        return card;
    }

    static void FillStep(Pill pill, TextBlock summary, StackPanel details, Button head, bool ok, string summaryText, string detail,
                         string? imageFile, bool showImage)
    {
        pill.Tone = ok ? Tone.Success : Tone.Danger;
        pill.Text = ok ? "✓" : "✗";
        summary.Text = summaryText;
        if (summaryText.Length == 0) summary.Visibility = Visibility.Collapsed;

        if (imageFile != null && ImageOf(imageFile) is { } bmp)
        {
            details.Children.Add(new Image { Source = bmp, MaxHeight = 420, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) });
            if (showImage) details.Visibility = Visibility.Visible;   // свіжі знімки показуємо одразу
        }
        if (detail.Trim().Length > 0)
        {
            var box = new TextBox
            {
                Text = detail,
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
            details.Children.Add(box);
        }
        // Без подробиць крок не розгортається, але й не сіріє, як вимкнений.
        head.IsHitTestVisible = details.Children.Count > 0;
        head.Cursor = head.IsHitTestVisible ? Cursors.Hand : Cursors.Arrow;
    }

    void StartStep(Session s, AgentStep st)
    {
        EndText(s);
        SetStatus(s, st.Title);
        var card = StepCard(st.Title, out var pill, out var summary, out var details, out var head);
        s.Feed.Children.Add(card);
        var row = new AgentStepRow(st.Title);
        s.Steps.Add(row);
        while (s.Steps.Count > 40) s.Steps.RemoveAt(0);
        s.Running[st] = (pill, summary, details, head, row);
        if (ReferenceEquals(s, current)) vm.RefreshAgentPanel();
        ScrollDown(s);
    }

    void FinishStep(Session s, AgentStep st)
    {
        if (!s.Running.Remove(st, out var v)) return;
        bool ok = st.Ok == true;
        string summaryText = ok && st.Tool != "run_command" ? "" : st.Summary;
        string? image = st.Image != null ? AgentSessions.SaveImage(s.Data.Folder, st.Image) : null;
        FillStep(v.Pill, v.Summary, v.Details, v.Head, ok, summaryText, st.Detail, image, showImage: true);
        v.Row.Running = false;
        v.Row.Tone = ok ? "Success" : "Danger";
        s.Data.Feed.Add(new AgentFeedEntry { Kind = "step", Text = st.Title, Ok = ok, Summary = summaryText, Detail = st.Detail, Image = image });
        AgentSessions.Save(s.Data);
        SetStatus(s, "Готує наступний крок…");
        ScrollDown(s);
    }

    void AddFile(Session s, string file)
    {
        s.Files.Remove(file);
        s.Files.Insert(0, file);
        s.Data.Files.Remove(file);
        s.Data.Files.Insert(0, file);
        while (s.Files.Count > 60) s.Files.RemoveAt(s.Files.Count - 1);
        if (ReferenceEquals(s, current)) vm.RefreshAgentPanel();
    }

    static BitmapImage? ImageOf(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(file);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UriFormatException) { return null; }
    }

    static TextBlock Notice(string text, bool warn)
    {
        var t = Kit.Text((warn ? "⚠ " : "↻ ") + text, "Text.Secondary");
        if (warn) t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger");
        t.Margin = new Thickness(2, 6, 0, 6);
        return t;
    }

    void AddNotice(Session s, string text, bool warn = false)
    {
        if (text.Length == 0) return;
        EndText(s);
        s.Feed.Children.Add(Notice(text, warn));
        s.Data.Feed.Add(new AgentFeedEntry { Kind = "notice", Text = text, Warn = warn });
        ScrollDown(s);
    }
}
