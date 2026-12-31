// Open Forge — «Код»: сесії агента в папці проєкту. Ти пишеш завдання — модель сама створює файли,
// запускає команди й програми, робить скріншоти й виправляє помилки. Кроки видно компактними рядками (✓ / ✗ / ●),
// кожен можна розгорнути: вивід команди, вміст файлу, знімок вікна.
// Нова сесія — порожнє поле посередині з вибором папки в самому полі, моделлю й дозволами:
// «Питати завжди» / «Авто» / «Повний доступ». Кожна сесія зберігається на диск — після перезапуску все видно,
// і «продовжуй» працює. Кроки й створені файли дублюються в правій панелі («Прогрес», «Результати»).
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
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
    /// <summary>Сесія агента: свій агент, своя стрічка, свої кроки й файли.</summary>
    sealed class Session
    {
        public AgentRunner? Runner;
        public required AgentSessionData Data;
        public readonly StackPanel Feed = new() { Margin = new Thickness(0, 0, 0, 12) };

        /// <summary>Стрічка по центру, шириною . Створюється один раз: елемент WPF має лише одного батька.</summary>
        public readonly Border Holder = new() { MaxWidth = 760, Margin = new Thickness(28, 24, 28, 12) };

        public Session() => Holder.Child = Feed;
        public readonly ObservableCollection<AgentStepRow> Steps = [];
        public readonly ObservableCollection<string> Files = [];
        public CancellationTokenSource? Work;
        public readonly ContextUsage Memory = new(agent: true) { Limit = SettingsStore.Current.ContextSize };
        public string Status = "";

        // Поточний блок тексту моделі (дописується шматочками).
        public MarkdownView? Answer;
        public AgentFeedEntry? AnswerEntry;
        public readonly StringBuilder AnswerText = new();
        public DateTime LastPaint;
        public readonly Dictionary<AgentStep, StepView> Running = [];
    }

    /// <summary>Рядок кроку в стрічці: значок стану, назва, коротко про результат і подробиці, що розгортаються.</summary>
    sealed class StepView
    {
        public required Border Root;
        public required Grid Mark;
        public required TextBlock Summary;
        public required StackPanel Details;
        public required Button Head;
        public required Icon Chevron;
        public AgentStepRow? Row;
    }

    readonly ShellViewModel vm;
    readonly Dictionary<string, Session> sessions = new(StringComparer.OrdinalIgnoreCase);
    Session? current;
    bool switching;

    readonly ChoiceButton models = new() { MenuTitle = "Модель агента" };
    readonly ChoiceButton permission = new() { MenuTitle = "Що агент може робити сам" };
    readonly MemoryMeter meter = new() { Margin = new Thickness(0, 0, 6, 0) };
    string? agentModel;
    AgentPermission allowed = AgentPermission.Auto;
    readonly Button folderChip = new() { MinHeight = 28, Padding = new Thickness(8, 2, 8, 2) };
    readonly TextBlock folderText = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 220 };
    readonly ScrollViewer scroller = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    readonly Grid layout = new();
    readonly RowDefinition bottomRow = new() { Height = new GridLength(0) };
    readonly StackPanel greeting, emptyHints;
    readonly Card composer;
    readonly TextBox input;
    readonly Button send, stop;
    readonly TextBlock status = Kit.Text("", "Text.Caption", wrap: false);
    readonly StatusDot busyDot = new() { Tone = Tone.Success, IsPulsing = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 8, 0) };

    public CodePage(ShellViewModel vm)
    {
        this.vm = vm;

        // ── Поле завдання:  — картка з полем; нижче папка, дозволи, модель і кнопка ──
        input = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 26, MaxHeight = 220, FontSize = 15,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        input.SetResourceReference(StyleProperty, "TextBox.Bare");
        Field.SetPlaceholder(input, "Опиши завдання — наприклад, «Зроби калькулятор на Python з вікном»");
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
        // кнопка «надіслати» сіра, поки поле порожнє.
        send.IsEnabled = false;
        input.TextChanged += (_, _) => send.IsEnabled = input.Text.Trim().Length > 0;
        stop = new Button { ToolTip = "Зупинити агента (Esc)" };
        stop.SetResourceReference(StyleProperty, "Button.Send");
        Ui.SetIcon(stop, "Square");
        Ui.SetIconSize(stop, 13);
        stop.Click += (_, _) => current?.Work?.Cancel();
        stop.Visibility = Visibility.Collapsed;
        var sendBox = new Grid { VerticalAlignment = VerticalAlignment.Center };
        sendBox.Children.Add(send);
        sendBox.Children.Add(stop);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && current?.Work != null) { current.Work.Cancel(); e.Handled = true; } };

        models.ToolTip = "Модель агента — краще та, що вміє інструменти (Qwen 3, Qwen 2.5 Coder…)";
        models.Choices = () => ModelChoices.For(vm, agentModel, m =>
        {
            agentModel = m;
            SettingsStore.Update(s => s.AgentModel = m);
            FillModels();
        });
        permission.ToolTip = "Дозволи агента";
        permission.Choices = () => new[] { AgentPermission.Manual, AgentPermission.Auto, AgentPermission.Full }
            .Select(p => new Choice(PermissionName(p), PermissionDetail(p), p == allowed, () => Allow(p)) { Risky = p == AgentPermission.Full });
        permission.Label = PermissionName(allowed);

        // Папка проєкту — пігулка в полі вводу.
        folderChip.SetResourceReference(StyleProperty, "Button.Ghost");
        var chipIcon = new Icon { Kind = "Folder", Size = 14, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        chipIcon.SetResourceReference(Icon.ForegroundProperty, "Brush.TextSecondary");
        var chipArrow = new Icon { Kind = "ChevronDown", Size = 12, Margin = new Thickness(6, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        chipArrow.SetResourceReference(Icon.ForegroundProperty, "Brush.TextSecondary");
        var chipRow = new StackPanel { Orientation = Orientation.Horizontal };
        chipRow.Children.Add(chipIcon);
        chipRow.Children.Add(folderText);
        chipRow.Children.Add(chipArrow);
        folderChip.Content = chipRow;
        folderChip.Click += (_, _) => ShowFolderMenu();

        var tools = new DockPanel { Margin = new Thickness(-6, 8, 0, 0) };
        DockPanel.SetDock(sendBox, Dock.Right);
        tools.Children.Add(sendBox);
        // Праворуч: модель, дозволи, пам'ять сесії, надіслати.
        foreach (var right in new FrameworkElement[] { meter, permission, models })
        {
            DockPanel.SetDock(right, Dock.Right);
            tools.Children.Add(right);
        }
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(folderChip);
        tools.Children.Add(left);

        var composerBody = new StackPanel();
        composerBody.Children.Add(input);
        composerBody.Children.Add(tools);
        composer = new Card { Content = composerBody, Padding = new Thickness(16, 12, 10, 10), CornerRadius = new CornerRadius(20), MaxWidth = 760 };
        composer.MouseLeftButtonUp += (_, _) => input.Focus();

        var statusLine = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 6), MinHeight = 18, MaxWidth = 760, HorizontalAlignment = HorizontalAlignment.Stretch };
        statusLine.Children.Add(busyDot);
        statusLine.Children.Add(status);
        busyDot.Visibility = Visibility.Collapsed;
        var bottom = new StackPanel { Margin = new Thickness(24, 4, 24, 18) };
        bottom.Children.Add(statusLine);
        bottom.Children.Add(composer);

        // ── Порожня сесія: привітання над полем і підказки під ним (поле — посередині) ──
        greeting = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(32, 0, 32, 26) };
        var greetRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var greetIcon = new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/OpenForge;component/Assets/mascot.png")),
            Height = 44, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 2),
        };
        RenderOptions.SetBitmapScalingMode(greetIcon, BitmapScalingMode.HighQuality);
        greetRow.Children.Add(greetIcon);
        greetRow.Children.Add(Kit.Text("Над чим працюємо?", "Text.Greeting", wrap: false));
        greeting.Children.Add(greetRow);

        emptyHints = new StackPanel { VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 680, Margin = new Thickness(32, 0, 32, 0) };
        var chips = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var (label, icon, text) in new[]
                 {
                     ("Створити програму", "Plus", "Зроби програму, яка "),
                     ("Виправити помилку", "TriangleAlert", "Знайди й виправ помилку: "),
                     ("Пояснити код", "BookOpen", "Поясни, як працює код у цій папці"),
                     ("Написати тести", "Check", "Напиши тести для "),
                 })
        {
            var b = Kit.Button(label, icon, "Button.Secondary", () => { input.Text = text; input.Focus(); input.CaretIndex = input.Text.Length; });
            b.Margin = new Thickness(4);
            chips.Children.Add(b);
        }
        emptyHints.Children.Add(chips);
        var note = Kit.Text("Агент працює лише в обраній папці й показує кожен крок. Зупинився — напиши «продовжуй».", "Text.Secondary");
        note.FontSize = 12;
        note.TextAlignment = TextAlignment.Center;
        note.Margin = new Thickness(0, 14, 0, 0);
        note.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextTertiary");
        emptyHints.Children.Add(note);

        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(bottomRow);
        layout.Children.Add(scroller);
        layout.Children.Add(greeting);
        Grid.SetRow(bottom, 1);
        layout.Children.Add(bottom);
        Grid.SetRow(emptyHints, 2);
        layout.Children.Add(emptyHints);
        Content = layout;

        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.CodeSession)) Dispatcher.BeginInvoke(SwitchSession);
        };
        // Завантажили чи видалили модель — список оновлюється одразу.
        vm.Chat.Models.CollectionChanged += (_, _) => Dispatcher.BeginInvoke(FillModels);
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is not true) return;
            SwitchSession();
            if (current != null) vm.ShowAgentPanel(current.Steps, current.Files);
            Dispatcher.BeginInvoke(() => input.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        };
        Loaded += async (_, _) =>
        {
            SwitchSession();
            FillModels();
            await vm.Chat.RefreshModelsAsync();   // курсор у полі вже стоїть (IsVisibleChanged); тут його не чіпаємо, щоб не закрити відкрите меню
            FillModels();
        };
    }

    void FillModels()
    {
        if (agentModel == null || !vm.Chat.Models.Contains(agentModel))
            agentModel = SettingsStore.Current.AgentModel is { } saved && vm.Chat.Models.Contains(saved) ? saved : PreferredModel();
        models.Label = ModelChoices.NameOf(agentModel);
    }

    static string PermissionName(AgentPermission p) => p switch
    {
        AgentPermission.Manual => "Питати завжди",
        AgentPermission.Full => "Повний доступ",
        _ => "Авто",
    };

    static string PermissionDetail(AgentPermission p) => p switch
    {
        AgentPermission.Manual => "Кожну дію підтверджуєш ти",
        AgentPermission.Full => "Нічого не питає. Лише для папок, які не шкода",
        _ => "Файли змінює сам, а про команди, запуск програм і видалення питає",
    };

    void Allow(AgentPermission p)
    {
        allowed = p;
        permission.Label = PermissionName(p);
    }

    /// <summary>Якщо агентну модель ще не обрано — перша модель для коду, інакше перша встановлена.</summary>
    string? PreferredModel() =>
        vm.Chat.Models.FirstOrDefault(m => m.Contains("coder", StringComparison.OrdinalIgnoreCase))
        ?? vm.Chat.Models.FirstOrDefault(m => m.Contains("qwen", StringComparison.OrdinalIgnoreCase))
        ?? vm.Chat.Models.FirstOrDefault();

    // ── Сесії ──

    void SwitchSession()
    {
        if (switching) return;
        var data = vm.CodeSession;
        if (data == null)
        {
            vm.NewCodeSession();
            return;
        }
        switching = true;
        try
        {
            if (!sessions.TryGetValue(data.Id, out var s))
            {
                s = new Session { Data = data };
                foreach (string f in data.Files) s.Files.Add(f);
                Restore(s);
                sessions[data.Id] = s;
            }
            else if (!ReferenceEquals(s.Data, data))
            {
                // Сесію відкрили з диска ще раз, а в нас уже жива копія (може, агент саме працює) — лишаємо живу.
                vm.CodeSession = s.Data;
            }
            current = s;
            if (!ReferenceEquals(scroller.Content, s.Holder)) scroller.Content = s.Holder;
            meter.Usage = s.Memory;
            UpdateFolderChip();
            UpdateEmptyLayout();
            UpdateRunState();
            vm.ShowAgentPanel(s.Steps, s.Files);
            Dispatcher.BeginInvoke(() => scroller.ScrollToEnd(), System.Windows.Threading.DispatcherPriority.Loaded);
        }
        finally { switching = false; }
    }

    /// <summary>Порожня сесія — поле посередині; з історією — внизу.</summary>
    void UpdateEmptyLayout()
    {
        bool empty = current == null || current.Data.Feed.Count == 0 && current.Work == null;
        bottomRow.Height = empty ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        greeting.Visibility = emptyHints.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        scroller.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        composer.MaxWidth = empty ? 680 : 760;
    }

    void UpdateFolderChip()
    {
        string folder = current?.Data.Folder ?? "";
        folderText.Text = folder.Length == 0 ? "Обрати папку" : current!.Data.FolderName;
        folderChip.ToolTip = folder.Length == 0 ? "Агент працюватиме лише в цій папці" : folder + "\nНатисни, щоб змінити папку чи відкрити її";
    }

    void ShowFolderMenu()
    {
        var menu = new ContextMenu { PlacementTarget = folderChip, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        string? now = current?.Data.Folder is { Length: > 0 } f ? f : null;
        foreach (string recent in SettingsStore.Current.RecentProjects.Where(Directory.Exists).Take(8))
        {
            string folder = recent;
            var item = new MenuItem
            {
                Header = Path.GetFileName(folder.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : folder,
                ToolTip = folder,
                IsChecked = now != null && AgentSessions.SameFolder(now, folder),
            };
            Ui.SetIcon(item, "Folder");
            item.Click += (_, _) => ChangeFolder(folder);
            menu.Items.Add(item);
        }
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        var pick = new MenuItem { Header = "Обрати іншу папку…" };
        Ui.SetIcon(pick, "FolderOpen");
        pick.Click += (_, _) => PickFolder();
        menu.Items.Add(pick);
        if (now != null)
        {
            var open = new MenuItem { Header = "Відкрити в провіднику" };
            Ui.SetIcon(open, "ExternalLink");
            open.Click += (_, _) => Launcher.Open(now);
            menu.Items.Add(open);
        }
        menu.IsOpen = true;
    }

    /// <summary>Діалог вибору папки. Повертає, чи обрано.</summary>
    bool PickFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Папка проєкту для агента" };
        if (current?.Data.Folder is { Length: > 0 } f && Directory.Exists(f)) dialog.InitialDirectory = f;
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return false;
        ChangeFolder(dialog.FolderName);
        return true;
    }

    void ChangeFolder(string folder)
    {
        if (current?.Work != null) return;
        if (current != null && AgentSessions.SameFolder(current.Data.Folder, folder)) return;
        vm.SetCodeFolder(folder);
        SwitchSession();
        UpdateFolderChip();
    }

    /// <summary>Показати збережену стрічку сесії.</summary>
    void Restore(Session s)
    {
        s.Feed.Children.Clear();
        s.Steps.Clear();
        foreach (var e in s.Data.Feed)
            switch (e.Kind)
            {
                case "user": s.Feed.Children.Add(UserBubble(e.Text)); break;
                case "notice": s.Feed.Children.Add(Notice(e.Text, e.Warn)); break;
                case "step":
                    var view = StepRow(e.Text);
                    FillStep(view, e.Ok == true, e.Summary, e.Detail, e.Image, showImage: false);
                    s.Feed.Children.Add(view.Root);
                    s.Steps.Add(new AgentStepRow(e.Text) { Tone = e.Ok == true ? "Success" : "Danger", Running = false });
                    break;
                default:
                    if (e.Text.Trim().Length > 0) s.Feed.Children.Add(new MarkdownView { Markdown = e.Text, Margin = new Thickness(0, 6, 0, 6) });
                    break;
            }
        // У правій панелі — кроки лише останніх завдань.
        while (s.Steps.Count > 40) s.Steps.RemoveAt(0);
    }

    void UpdateRunState()
    {
        bool running = current?.Work != null;
        send.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        stop.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        permission.IsEnabled = !running;
        folderChip.IsEnabled = !running;
        models.IsEnabled = !running;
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
        SwitchSession();
        Allow(AgentPermission.Full);
        input.Text = task;
        var run = RunAsync();
        var until = DateTime.Now + timeout;
        await Task.Delay(500);
        while (current?.Work != null && DateTime.Now < until) await Task.Delay(500);
        if (current?.Work != null) { current.Work.Cancel(); await run; return "TIMEOUT"; }
        await run;
        return current == null ? "no session" : string.Join("\n", current.Data.Feed.Select(f => $"[{f.Kind}{(f.Ok is { } ok ? (ok ? " ok" : " FAIL") : "")}] {f.Text} {f.Summary}".Trim()));
    }

    /// <summary>Для самоперевірки: відкрити меню дозволів.</summary>
    internal ContextMenu? OpenPermissionsForTest() => permission.OpenMenu();

    /// <summary>Для самоперевірки: стан сторінки одним рядком.</summary>
    internal string DescribeForTest() =>
        $"папка «{current?.Data.Folder}», кроків {current?.Data.Feed.Count(f => f.Kind == "step")}, поле посередині: {greeting.Visibility == Visibility.Visible}, папка в полі: «{folderText.Text}», дозвіл: «{permission.Label}», пам'ять: {current?.Memory.Used}";

    async Task RunAsync()
    {
        if (current is not { } s || s.Work != null) return;
        string task = input.Text.Trim();
        if (task.Length == 0) { input.Focus(); return; }
        FillModels();
        if (agentModel is not { } model || !vm.Chat.Models.Contains(model))
        {
            vm.Error = vm.OllamaRunning
                ? "Немає моделі для агента — завантаж модель для коду в «Моделях» (наприклад, Qwen 2.5 Coder)."
                : "Ollama не запущена — запусти її кнопкою вгорі, і моделі з'являться.";
            return;
        }
        // без папки сесію не почати — спершу обрати папку.
        if (s.Data.Folder.Length == 0 || !Directory.Exists(s.Data.Folder))
        {
            if (!PickFolder()) return;
            if (current is not { } picked) return;
            s = picked;
        }

        string full = Path.GetFullPath(s.Data.Folder).TrimEnd('\\', '/');
        if (s.Runner == null || !AgentSessions.SameFolder(s.Runner.Folder, full))
        {
            s.Runner = new AgentRunner(full);
            s.Runner.ImportHistory(s.Data.History);
        }
        var runner = s.Runner;
        input.Text = "";
        AddUser(s, task);
        s.Answer = null;
        s.AnswerEntry = null;
        s.Work = new CancellationTokenSource();
        SetStatus(s, "Завантажує модель…");
        UpdateEmptyLayout();
        UpdateRunState();
        vm.RefreshCodeSessions();

        runner.Model = model;
        runner.Permission = allowed;
        s.Memory.Limit = SettingsStore.Current.ContextSize;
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
        Action<string> onReset = t => Ui(() => { s.AnswerText.Clear().Append(t); FlushText(s); });
        Action<bool> onThink = on => Ui(() => SetStatus(s, on ? "Модель думає над наступним кроком…" : "Пише…"));
        Action<AgentStep> onStart = st => Ui(() => StartStep(s, st));
        Action<AgentStep> onDone = st => Ui(() => FinishStep(s, st));
        Action<string> onNotice = n => Ui(() => AddNotice(s, n));
        Action<string> onFile = f => Ui(() => AddFile(s, f));
        Action<int, int, int> onMemory = (instruction, agentTools, talk) => Ui(() => s.Memory.Set(instruction, talk, 0, agentTools));
        runner.TextReceived += onText;
        runner.TextReset += onReset;
        runner.ThinkingChanged += onThink;
        runner.StepStarted += onStart;
        runner.StepFinished += onDone;
        runner.Notice += onNotice;
        runner.FileChanged += onFile;
        runner.MemoryUsed += onMemory;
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
            runner.TextReset -= onReset;
            runner.ThinkingChanged -= onThink;
            runner.StepStarted -= onStart;
            runner.StepFinished -= onDone;
            runner.Notice -= onNotice;
            runner.FileChanged -= onFile;
            runner.MemoryUsed -= onMemory;
            await Dispatcher.InvokeAsync(() => { });   // дочекатися подій, що ще в черзі
            EndText(s);
            foreach (var r in s.Running.Values)
            {
                if (r.Row != null) { r.Row.Running = false; r.Row.Tone = "Danger"; }
                SetMark(r.Mark, ok: false);
            }
            s.Running.Clear();
            s.Work.Dispose();
            s.Work = null;
            s.Data.History = runner.ExportHistory();
            AgentSessions.Save(s.Data);
            SetStatus(s, finalStatus);
            UpdateRunState();
            vm.RefreshCodeSessions();
            string project = s.Data.FolderName;
            Services.Notifier.Done(finalStatus == "Готово" ? "Агент закінчив — " + project : "Агент: " + finalStatus.ToLowerInvariant() + " — " + project,
                                   s.Data.Feed.LastOrDefault(f => f.Kind == "text")?.Text ?? task);
            if (ReferenceEquals(s, current) && Keyboard.FocusedElement is not (System.Windows.Controls.MenuItem or System.Windows.Controls.ContextMenu)) input.Focus();
        }
    }

    async Task<bool> AskAsync(Session s, string tool, string what)
    {
        // Якщо зараз відкрито інше вікно (аркуш), дочекатися, поки його закриють, — не закривати його мовчки.
        var sheets = SheetHost.For(this);
        while (sheets is { IsSheetOpen: true } && s.Work is { IsCancellationRequested: false })
            await Task.Delay(300);
        if (s.Work is null or { IsCancellationRequested: true }) return false;
        if (!ReferenceEquals(s, current)) vm.CodeSession = s.Data;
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
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 14.5 };
        t.SetResourceReference(StyleProperty, "Text.Body");
        t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextPrimary");
        var b = new Border
        {
            Child = t,
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 10, 14, 11),
            HorizontalAlignment = HorizontalAlignment.Right,
            MaxWidth = 600,
            Margin = new Thickness(60, 16, 0, 10),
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

    /// <summary>Крок — компактний рядок: значок, дія, коротко, ⌄ — подробиці.</summary>
    static StepView StepRow(string titleText)
    {
        var mark = new Grid { Width = 18, Height = 18, Margin = new Thickness(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        SetMark(mark, ok: null);
        var name = Kit.Text(titleText, "Text.Body", wrap: false);
        name.FontSize = 13.5;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var summary = Kit.Text("", "Text.Caption", wrap: false);
        summary.FontSize = 12;
        summary.TextTrimming = TextTrimming.CharacterEllipsis;
        summary.Visibility = Visibility.Collapsed;
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(name);
        texts.Children.Add(summary);
        var chevron = new Icon { Kind = "ChevronRight", Size = 13, Margin = new Thickness(8, 2, 0, 0), VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Collapsed };
        chevron.SetResourceReference(Icon.ForegroundProperty, "Brush.TextTertiary");
        var row = new DockPanel();
        DockPanel.SetDock(mark, Dock.Left);
        row.Children.Add(mark);
        DockPanel.SetDock(chevron, Dock.Right);
        row.Children.Add(chevron);
        row.Children.Add(texts);

        var details = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(28, 6, 0, 4) };
        var head = new Button { Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Cursor = Cursors.Arrow, IsHitTestVisible = false, Padding = new Thickness(8, 5, 8, 5) };
        head.SetResourceReference(StyleProperty, "Button.Plain");
        head.Click += (_, _) =>
        {
            bool open = details.Visibility != Visibility.Visible;
            details.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            chevron.Kind = open ? "ChevronDown" : "ChevronRight";
        };

        var body = new StackPanel();
        body.Children.Add(head);
        body.Children.Add(details);
        var root = new Border { Child = body, Margin = new Thickness(-8, 1, 0, 1) };
        return new StepView { Root = root, Mark = mark, Summary = summary, Details = details, Head = head, Chevron = chevron };
    }

    /// <summary>Значок кроку: ● пульсує — виконується, ✓ — готово, ✗ — помилка.</summary>
    static void SetMark(Grid mark, bool? ok)
    {
        mark.Children.Clear();
        if (ok == null)
        {
            mark.Children.Add(new StatusDot { Tone = Tone.Accent, IsPulsing = true, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            return;
        }
        var icon = new Icon { Kind = ok == true ? "Check" : "X", Size = 15, StrokeWidth = 2.2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(Icon.ForegroundProperty, ok == true ? "Brush.Success" : "Brush.Danger");
        mark.Children.Add(icon);
    }

    static void FillStep(StepView v, bool ok, string summaryText, string detail, string? imageFile, bool showImage)
    {
        SetMark(v.Mark, ok);
        v.Summary.Text = summaryText;
        v.Summary.Visibility = summaryText.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

        if (imageFile != null && ImageOf(imageFile) is { } bmp)
        {
            v.Details.Children.Add(new Image { Source = bmp, MaxHeight = 420, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) });
            if (showImage)   // свіжі знімки показуємо одразу
            {
                v.Details.Visibility = Visibility.Visible;
                v.Chevron.Kind = "ChevronDown";
            }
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
                FontSize = 12,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 8, 10, 8),
            };
            box.SetResourceReference(FontFamilyProperty, "Font.Mono");
            box.SetResourceReference(BackgroundProperty, "Brush.CodeBg");
            box.SetResourceReference(BorderBrushProperty, "Brush.Separator");
            box.SetResourceReference(ForegroundProperty, "Brush.TextPrimary");
            v.Details.Children.Add(box);
        }
        // Без подробиць крок не розгортається, але й не сіріє, як вимкнений.
        bool expandable = v.Details.Children.Count > 0;
        v.Head.IsHitTestVisible = expandable;
        v.Head.Cursor = expandable ? Cursors.Hand : Cursors.Arrow;
        v.Chevron.Visibility = expandable ? Visibility.Visible : Visibility.Collapsed;
    }

    void StartStep(Session s, AgentStep st)
    {
        EndText(s);
        SetStatus(s, st.Title);
        var view = StepRow(st.Title);
        s.Feed.Children.Add(view.Root);
        view.Row = new AgentStepRow(st.Title);
        s.Steps.Add(view.Row);
        while (s.Steps.Count > 40) s.Steps.RemoveAt(0);
        s.Running[st] = view;
        if (ReferenceEquals(s, current)) vm.RefreshAgentPanel();
        ScrollDown(s);
    }

    void FinishStep(Session s, AgentStep st)
    {
        if (!s.Running.Remove(st, out var v)) return;
        bool ok = st.Ok == true;
        string summaryText = ok && st.Tool != "run_command" ? "" : st.Summary;
        string? image = st.Image != null ? AgentSessions.SaveImage(s.Data, st.Image) : null;
        FillStep(v, ok, summaryText, st.Detail, image, showImage: true);
        if (v.Row != null)
        {
            v.Row.Running = false;
            v.Row.Tone = ok ? "Success" : "Danger";
        }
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
        t.FontSize = 13;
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
