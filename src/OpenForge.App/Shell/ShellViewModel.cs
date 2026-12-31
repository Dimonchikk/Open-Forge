// Open Forge — стан головного вікна: режим «Чат / Код», поточний розділ, бічне меню й права панель,
// статус Ollama (з кнопкою запуску/зупинки) і навантаження ПК наживо.
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenForge.App.Theme;
using OpenForge.Core.Hardware;
using OpenForge.Core.Ollama;
using System.IO;
using OpenForge.Core.Chat;
using OpenForge.Core.Storage;

namespace OpenForge.App.Shell;

public sealed partial class ShellViewModel : ObservableObject, IDisposable
{
    readonly DispatcherTimer ollamaTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    readonly CancellationTokenSource life = new();
    readonly LiveMonitor monitor = new();
    bool busy;

    public ShellViewModel()
    {
        sidebarOpen = !SettingsStore.Current.SidebarCollapsed;
        RefreshProjects();
        RefreshCodeSessions();
        codeSession = (ProjectFolder != null ? Core.Agent.AgentSessions.LatestFor(ProjectFolder) : null)
                      ?? Core.Agent.AgentSessions.Create(ProjectFolder ?? "");
        Core.Agent.AgentSessions.Changed += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(RefreshCodeSessions);
        Models.InstallOllamaRequested += () => InstallOllamaRequested?.Invoke();
        Models.Notify += (text, isError) =>
        {
            if (isError) Error = text;
            else ShowNotice(text);
        };
        Chat.Notify += (text, isError) =>
        {
            if (isError) Error = text;
            else ShowNotice(text);
        };
        Chat.MemoryChanged += (instruction, messages, files) =>
        {
            Memory.Set(instruction, messages, files, 0);
            RefreshMemory();
        };
        Chat.ShowRequested += () => Page = Page.Chat;
        Chat.OpenCatalogRequested += () => Page = Page.Models;
        Chat.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(global::OpenForge.App.Chat.ChatViewModel.CurrentId))
            {
                OnPropertyChanged(nameof(ToolbarTitle));
                TrackPlace();
            }
            if (e.PropertyName is nameof(global::OpenForge.App.Chat.ChatViewModel.Title) or nameof(global::OpenForge.App.Chat.ChatViewModel.ProjectName))
                OnPropertyChanged(nameof(ToolbarTitle));
            if (e.PropertyName is nameof(global::OpenForge.App.Chat.ChatViewModel.CurrentId) or nameof(global::OpenForge.App.Chat.ChatViewModel.IsEmpty))
                OnPropertyChanged(nameof(ShareVisible));
            if (e.PropertyName == nameof(global::OpenForge.App.Chat.ChatViewModel.Busy)) RefreshMemory();
        };
        CompactRequested += () => _ = Chat.CompactConversationCommand.ExecuteAsync(null);
        Memory.Limit = SettingsStore.Current.ContextSize;
        TrackPlace();
        ollamaTimer.Tick += async (_, _) => await RefreshOllamaAsync();
        ollamaTimer.Start();
        _ = RefreshOllamaAsync();
        _ = Task.Run(() => MonitorLoopAsync(life.Token));
        _ = Task.Run(() => Specs = HardwareInfo.Specs);
        _ = CheckUpdateAsync();
    }

    // ── Режим і розділ ──

    [ObservableProperty] AppMode mode = AppMode.Chat;
    [ObservableProperty] Page page = Page.Chat;

    public PageInfo Info => Pages.All[Page];
    public bool IsCodeMode => Mode == AppMode.Code;
    public int ModeIndex
    {
        get => (int)Mode;
        set
        {
            if (value < 0 || value == (int)Mode) return;
            Mode = (AppMode)value;
        }
    }

    partial void OnModeChanged(AppMode value)
    {
        // Перемикання режиму веде на його головний розділ, якщо зараз відкрито розділ іншого режиму.
        if (value == AppMode.Code && Page is Page.Chat or Page.Chats or Page.Artifacts or Page.Projects or Page.Compare or Page.Prompts or Page.Knowledge) Page = Page.Code;
        if (value == AppMode.Chat && Page == Page.Code) Page = Page.Chat;
        OnPropertyChanged(nameof(IsCodeMode));
        OnPropertyChanged(nameof(ModeIndex));
        OnPropertyChanged(nameof(NewItemLabel));
    }

    partial void OnPageChanged(Page value)
    {
        if (value == Page.Code && Mode != AppMode.Code) Mode = AppMode.Code;
        if (value is Page.Chat or Page.Chats or Page.Artifacts or Page.Projects or Page.Compare or Page.Prompts or Page.Knowledge && Mode != AppMode.Chat) Mode = AppMode.Chat;
        OnPropertyChanged(nameof(Info));
        OnPropertyChanged(nameof(HasPageAction));
        OnPropertyChanged(nameof(ToolbarTitle));
        OnPropertyChanged(nameof(IsChatPage));
        OnPropertyChanged(nameof(ShareVisible));
        OnPropertyChanged(nameof(IsCodePage));
        OnPropertyChanged(nameof(InspectorShown));
        TrackPlace();
    }

    public bool IsChatPage => Page == Page.Chat;
    /// <summary>«Поділитися» — лише для збереженого чату з повідомленнями.</summary>
    public bool ShareVisible => IsChatPage && Chat.CurrentId != null && !Chat.IsEmpty && !Chat.Temporary;
    public bool IsCodePage => Page == Page.Code;

    /// <summary>Права панель (кроки й файли агента) є лише в «Коді».</summary>
    public bool InspectorShown => InspectorOpen && IsCodePage;

    /// <summary>Чи показувати Знання, Порівняння й Пристрої.</summary>
    public bool ExtraTools => SettingsStore.Current.ExtraTools;

    // ── Закріплені чати: згорнуті чи ні ──

    public bool PinnedOpen => !SettingsStore.Current.PinnedCollapsed;
    public string PinnedArrow => PinnedOpen ? "ChevronDown" : "ChevronRight";

    [RelayCommand]
    void TogglePinned()
    {
        SettingsStore.Update(s => s.PinnedCollapsed = !s.PinnedCollapsed);
        OnPropertyChanged(nameof(PinnedOpen));
        OnPropertyChanged(nameof(PinnedArrow));
    }

    public bool RecentOpen => !SettingsStore.Current.RecentCollapsed;
    public string RecentArrow => RecentOpen ? "ChevronDown" : "ChevronRight";

    [RelayCommand]
    void ToggleRecent()
    {
        SettingsStore.Update(s => s.RecentCollapsed = !s.RecentCollapsed);
        OnPropertyChanged(nameof(RecentOpen));
        OnPropertyChanged(nameof(RecentArrow));
    }

    // ── «Назад» і «Вперед» ──

    /// <summary>Місце в програмі: розділ і відкритий у ньому чат чи сесія.</summary>
    sealed record Place(Page Page, string? Id);

    readonly List<Place> places = [];
    int placeIndex = -1;
    bool trackQueued, travelling;

    Place Here() => new(Page, Page switch
    {
        Page.Chat => Chat.CurrentId,
        Page.Code => CodeSession is { Feed.Count: > 0 } s ? s.Id : null,
        _ => null,
    });

    /// <summary>Запам'ятати місце після переходу. Кілька змін поспіль (відкрився чат, тоді розділ) — це один перехід.</summary>
    void TrackPlace()
    {
        if (trackQueued) return;
        trackQueued = true;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            trackQueued = false;
            RecordPlace();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    void RecordPlace()
    {
        var here = Here();
        if (travelling || placeIndex >= 0 && places[placeIndex] == here) { travelling = false; }
        else
        {
            // Порожній чат, у якому щойно з'явилося перше повідомлення, — те саме місце, а не нове.
            if (placeIndex >= 0 && places[placeIndex] is { Id: null } p && p.Page == here.Page && here.Page is Page.Chat or Page.Code && here.Id != null)
                places.RemoveRange(placeIndex, places.Count - placeIndex);
            else if (placeIndex >= 0) places.RemoveRange(placeIndex + 1, places.Count - placeIndex - 1);
            places.Add(here);
            if (places.Count > 60) places.RemoveAt(0);
            placeIndex = places.Count - 1;
        }
        GoBackCommand.NotifyCanExecuteChanged();
        GoForwardCommand.NotifyCanExecuteChanged();
    }

    bool CanGoBack() => placeIndex > 0;
    bool CanGoForward() => placeIndex >= 0 && placeIndex < places.Count - 1;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    void GoBack() => Travel(-1);

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    void GoForward() => Travel(+1);

    void Travel(int step)
    {
        // Чати й сесії, які вже видалено, пропускаємо.
        int target = placeIndex + step;
        while (target >= 0 && target < places.Count && !Exists(places[target])) target += step;
        if (target < 0 || target >= places.Count) return;
        placeIndex = target;
        var p = places[target];
        travelling = true;
        if (p.Page == Page.Chat && p.Id != Chat.CurrentId)
        {
            if (p.Id == null) Chat.NewChat();
            else Chat.Open(p.Id);
        }
        else if (p.Page == Page.Code && p.Id != Here().Id && !(p.Id == null && Page != Page.Code && CodeSession is { Feed.Count: 0 }))
        {
            if (p.Id == null) NewCodeSession();
            else OpenCodeSession(p.Id);
        }
        Page = p.Page;
        TrackPlace();
        GoBackCommand.NotifyCanExecuteChanged();
        GoForwardCommand.NotifyCanExecuteChanged();
    }

    static bool Exists(Place p) => p.Id == null || (p.Page == Page.Chat ? ChatStore.Open(p.Id) != null : p.Page != Page.Code || Core.Agent.AgentSessions.Load(p.Id) != null);

    /// <summary>Вийти з «Налаштувань» чи каталогу моделей: туди, звідки прийшли, а якщо нікуди — у чат.</summary>
    [RelayCommand]
    void Leave()
    {
        if (CanGoBack()) GoBack();
        else Page = IsCodeMode ? Page.Code : Page.Chat;
    }

    /// <summary>Показати повідомлення про помилку вгорі вікна.</summary>
    public void ShowError(string text) => Error = text;

    /// <summary>Заголовок на панелі інструментів: у чаті — назва розмови, інакше — назва розділу.</summary>
    public string ToolbarTitle
    {
        // Розділи з власним великим заголовком не дублюють його на панелі інструментів.
        // Чат у проєкті — «Проєкт / Назва чату», як у Claude.
        // Порожній новий чат — без назви: привітання й так посередині.
        get => Page == Page.Chat ? (Chat.CurrentId == null ? Chat.ProjectName ?? ""
                                    : Chat.ProjectName is { } project ? project + "  /  " + Chat.Title : Chat.Title)
             : Page == Page.Code ? (CodeSession is { } s && s.Feed.Count > 0 ? s.Title : "")
             : "";
    }

    /// <summary>Ім'я користувача Windows для рядка профілю внизу бічного меню .</summary>
    public string UserName => DisplayName();

    /// <summary>Перша літера імені — у кружечку профілю.</summary>
    public string UserInitial => UserName[..1].ToUpper();

    /// <summary>Ім'я з налаштувань («Як до тебе звертатися»), інакше — ім'я користувача Windows з великої літери.</summary>
    public static string DisplayName()
    {
        string? n = SettingsStore.Current.DisplayName?.Trim();
        if (string.IsNullOrEmpty(n)) n = Environment.UserName;
        return string.IsNullOrEmpty(n) ? "Користувач" : char.ToUpper(n[0]) + n[1..];
    }

    /// <summary>Ім'я змінили в налаштуваннях — оновити профіль і привітання.</summary>
    public void RefreshUserName()
    {
        OnPropertyChanged(nameof(UserName));
        OnPropertyChanged(nameof(UserInitial));
    }

    /// <summary>Підпис головної кнопки бічного меню.</summary>
    public string NewItemLabel => IsCodeMode ? "Нова сесія" : "Новий чат";

    [RelayCommand]
    void Navigate(Page target) => Page = target;

    [RelayCommand]
    void NewItem()
    {
        // У «Коді» — нова сесія, як «New session» у Claude Code (папку можна змінити в полі вводу).
        if (IsCodeMode) NewCodeSession();
        else Chat.NewChat();
        NewItemDone?.Invoke();
    }

    /// <summary>Після «Новий чат» вікно ставить курсор у поле вводу.</summary>
    public event Action? NewItemDone;

    // ── Чат ──

    public global::OpenForge.App.Chat.ChatViewModel Chat { get; } = new();

    // ── Бічне меню й права панель ──

    [ObservableProperty] bool sidebarOpen;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InspectorShown))]
    bool inspectorOpen;

    bool autoSidebar;

    partial void OnSidebarOpenChanged(bool value)
    {
        if (!autoSidebar) SettingsStore.Update(s => s.SidebarCollapsed = !value);
    }

    /// <summary>Сховати або повернути бічне меню через ширину вікна — без запису в налаштування.</summary>
    public void SetSidebarAuto(bool open)
    {
        autoSidebar = true;
        try { SidebarOpen = open; }
        finally { autoSidebar = false; }
    }

    [RelayCommand] void ToggleSidebar() => SidebarOpen = !SidebarOpen;
    [RelayCommand] void ToggleInspector() => InspectorOpen = !InspectorOpen;

    // ── Тема ──

    public int ThemeIndex
    {
        get => (int)SettingsStore.Current.Theme;
        set
        {
            if (value < 0 || value == ThemeIndex) return;
            ThemeService.SetMode((ThemeMode)value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(ThemeIcon));
        }
    }

    [RelayCommand]
    void SetTheme(ThemeMode mode)
    {
        ThemeIndex = (int)mode;
        OnPropertyChanged(nameof(ThemeIcon));
    }

    /// <summary>Іконка кнопки теми: сонце, місяць або «як у Windows».</summary>
    public string ThemeIcon => SettingsStore.Current.Theme switch
    {
        ThemeMode.Light => "Sun",
        ThemeMode.Dark => "Moon",
        _ => "SunMoon",
    };

    // ── Папка проєкту (режим «Код») ──

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProjectText), nameof(ProjectHint), nameof(HasPageAction), nameof(ToolbarTitle))]
    string? projectFolder = SettingsStore.Current.RecentProjects.FirstOrDefault(System.IO.Directory.Exists);

    public string ProjectText => ProjectFolder ?? "Папку проєкту ще не обрано";

    public string ProjectHint => ProjectFolder is { } f
        ? System.IO.Path.GetFileName(f.TrimEnd('\\', '/')) is { Length: > 0 } name ? name : f
        : "Обери папку — агент працюватиме лише в ній.";

    /// <summary>Останні папки проєктів для бічного меню режиму «Код».</summary>
    public System.Collections.ObjectModel.ObservableCollection<ProjectRow> Projects { get; } = [];

    void RefreshProjects()
    {
        Projects.Clear();
        foreach (string f in SettingsStore.Current.RecentProjects.Where(Directory.Exists))
            Projects.Add(new ProjectRow(Path.GetFileName(f.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : f, f));
        OnPropertyChanged(nameof(HasProjects));
    }

    public bool HasProjects => Projects.Count > 0;

    partial void OnProjectFolderChanged(string? value)
    {
        if (value == null) return;
        SettingsStore.Update(st =>
        {
            st.RecentProjects.RemoveAll(p => string.Equals(p, value, StringComparison.OrdinalIgnoreCase));
            st.RecentProjects.Insert(0, value);
            if (st.RecentProjects.Count > 12) st.RecentProjects.RemoveRange(12, st.RecentProjects.Count - 12);
        });
        RefreshProjects();
        if (rememberingFolder) return;
        // Папку обрали ззовні (діалог, «Знайти папку»): відкрити останню сесію цієї папки або нову.
        if (CodeSession == null || !Core.Agent.AgentSessions.SameFolder(CodeSession.Folder, value))
        {
            CodeSession = Core.Agent.AgentSessions.LatestFor(value) ?? Core.Agent.AgentSessions.Create(value);
            OnPropertyChanged(nameof(CodeSessionId));
        }
        Page = Page.Code;
    }

    [RelayCommand]
    void OpenProject(string folder)
    {
        if (!Directory.Exists(folder))
        {
            Error = "Папку «" + folder + "» не знайдено — можливо, її перенесли або видалили.";
            ForgetProject(folder);
            return;
        }
        if (string.Equals(folder, ProjectFolder, StringComparison.OrdinalIgnoreCase)) Page = Page.Code;
        else ProjectFolder = folder;
    }

    [RelayCommand]
    void ForgetProject(string folder)
    {
        SettingsStore.Update(st => st.RecentProjects.RemoveAll(p => string.Equals(p, folder, StringComparison.OrdinalIgnoreCase)));
        RefreshProjects();
    }

    // ── Сесії агента (нової сесії): кілька сесій, у кожної — своя папка ──

    /// <summary>Відкрита сесія «Коду». Порожня сесія (без завдань) ще не збережена на диск.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToolbarTitle))]
    Core.Agent.AgentSessionData? codeSession;

    partial void OnCodeSessionChanged(Core.Agent.AgentSessionData? value) => TrackPlace();

    /// <summary>Збережені сесії для бічного меню.</summary>
    public System.Collections.ObjectModel.ObservableCollection<Core.Agent.AgentSessionSummary> CodeSessions { get; } = [];

    public bool HasCodeSessions => CodeSessions.Count > 0;

    /// <summary>Id відкритої сесії — для підсвічування в бічному меню.</summary>
    public string? CodeSessionId
    {
        get => CodeSession?.Id;
        set
        {
            if (value == null || value == CodeSession?.Id) return;
            OpenCodeSession(value);
        }
    }

    public void RefreshCodeSessions()
    {
        var all = Core.Agent.AgentSessions.All();
        if (all.Select(s => (s.Id, s.Title, s.FolderName)).SequenceEqual(CodeSessions.Select(s => (s.Id, s.Title, s.FolderName))))
            return;
        CodeSessions.Clear();
        foreach (var s in all) CodeSessions.Add(s);
        OnPropertyChanged(nameof(HasCodeSessions));
        OnPropertyChanged(nameof(CodeSessionId));
    }

    /// <summary>Відкрити збережену сесію (її папку, стрічку й пам'ять).</summary>
    [RelayCommand]
    public void OpenCodeSession(string id)
    {
        if (Core.Agent.AgentSessions.Load(id) is not { } data)
        {
            Error = "Цю сесію не вдалося відкрити — файл зник або пошкоджений.";
            RefreshCodeSessions();
            return;
        }
        if (data.Folder.Length > 0 && !Directory.Exists(data.Folder))
            Error = "Папку цієї сесії («" + data.Folder + "») не знайдено — агент не зможе в ній працювати.";
        CodeSession = data;
        if (data.Folder.Length > 0 && Directory.Exists(data.Folder)) RememberFolder(data.Folder);
        OnPropertyChanged(nameof(CodeSessionId));
        Page = Page.Code;
    }

    /// <summary>Нова сесія — як «New session» у Claude Code: порожнє поле, папка — остання (її можна змінити в полі).</summary>
    [RelayCommand]
    public void NewCodeSession()
    {
        CodeSession = Core.Agent.AgentSessions.Create(ProjectFolder ?? "");
        OnPropertyChanged(nameof(CodeSessionId));
        Page = Page.Code;
    }

    /// <summary>Сесія в іншій папці: порожня сесія просто міняє папку, а сесія з історією — починається нова.</summary>
    public void SetCodeFolder(string folder)
    {
        RememberFolder(folder);
        if (CodeSession is { } s && s.Feed.Count == 0)
        {
            s.Folder = folder;
            OnPropertyChanged(nameof(CodeSession));
            OnPropertyChanged(nameof(ToolbarTitle));
        }
        else CodeSession = Core.Agent.AgentSessions.Create(folder);
        OnPropertyChanged(nameof(CodeSessionId));
    }

    [RelayCommand]
    void DeleteCodeSession(string id)
    {
        Core.Agent.AgentSessions.Delete(id);
        if (CodeSession?.Id == id) NewCodeSession();
        RefreshCodeSessions();
    }

    /// <summary>Записати папку як останню (без перемикання сесії).</summary>
    void RememberFolder(string folder)
    {
        rememberingFolder = true;
        try { ProjectFolder = folder; }
        finally { rememberingFolder = false; }
    }

    bool rememberingFolder;

    // ── Права панель у режимі «Код»: кроки агента й створені файли ──

    [ObservableProperty] System.Collections.ObjectModel.ObservableCollection<AgentStepRow> agentSteps = [];
    [ObservableProperty] System.Collections.ObjectModel.ObservableCollection<string> agentFiles = [];
    [ObservableProperty] bool hasAgentSteps;
    [ObservableProperty] bool hasAgentFiles;

    /// <summary>Сторінка «Код» показує в правій панелі кроки й файли поточного проєкту.</summary>
    public void ShowAgentPanel(System.Collections.ObjectModel.ObservableCollection<AgentStepRow> steps,
                               System.Collections.ObjectModel.ObservableCollection<string> files)
    {
        AgentSteps = steps;
        AgentFiles = files;
        RefreshAgentPanel();
    }

    public void RefreshAgentPanel()
    {
        HasAgentSteps = AgentSteps.Count > 0;
        HasAgentFiles = AgentFiles.Count > 0;
    }

    [RelayCommand]
    static void OpenPath(string path)
    {
        if (File.Exists(path) || Directory.Exists(path)) Launcher.Open(path);
    }

    [RelayCommand]
    void PickProject()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Папка проєкту для агента" };
        if (ProjectFolder != null) dialog.InitialDirectory = ProjectFolder;
        if (dialog.ShowDialog() == true)
        {
            if (string.Equals(dialog.FolderName, ProjectFolder, StringComparison.OrdinalIgnoreCase)) Page = Page.Code;
            else ProjectFolder = dialog.FolderName;
        }
    }

    /// <summary>Чи показувати кнопку дії на порожній сторінці розділу (поки — вибір папки в режимі «Код»).</summary>
    public bool HasPageAction => Page == Page.Code;

    [RelayCommand]
    void PageAction()
    {
        if (Page == Page.Code) PickProject();
    }

    // ── Сховище: одна папка для моделей, чатів, навичок і всього іншого ──

    [ObservableProperty] string storageFolder = DataLocation.Current;
    [ObservableProperty] IReadOnlyList<StorageRow> storageParts = [];
    [ObservableProperty] string storageTotal = "Рахую…";
    [ObservableProperty] string storageFree = "";
    [ObservableProperty] bool ollamaModelsHere = DataLocation.OllamaUsesDataFolder;
    [ObservableProperty] string ollamaModelsText = "";
    [ObservableProperty] string ollamaAdoptLabel = "Зберігати тут";

    /// <summary>Перерахувати розміри (після перенесення або при відкритті «Налаштувань»).</summary>
    public void RefreshStorage() => _ = MeasureStorageAsync();

    async Task MeasureStorageAsync()
    {
        StorageFolder = DataLocation.Current;
        // Пошук моделей поза папкою даних заглядає на кожен диск — робимо це у фоні.
        var (foreign, foreignBytes) = await Task.Run(DataLocation.ForeignModelsSize);
        bool pointsHere = await Task.Run(() => string.Equals(
            Path.GetFullPath(DataLocation.OllamaModelsFolder).TrimEnd('\\'),
            Path.GetFullPath(Path.Combine(DataLocation.Current, "models")).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));
        OllamaModelsHere = pointsHere && foreign == null;
        if (foreign != null)
        {
            OllamaModelsText = $"Завантажені моделі ({DataLocation.FormatSize(foreignBytes)}) лежать в іншій папці: {foreign}. " +
                               "Перенеси їх сюди — інакше Ollama їх не бачить.";
            OllamaAdoptLabel = "Перенести сюди";
        }
        else if (!pointsHere)
        {
            OllamaModelsText = "Ollama зараз зберігає моделі окремо: " + DataLocation.OllamaModelsFolder;
            OllamaAdoptLabel = "Зберігати тут";
        }
        else OllamaModelsText = "Ollama зберігає моделі в цій папці.";
        long free = DataLocation.FreeSpace(StorageFolder);
        StorageFree = free < 0 ? "" : "Вільно на диску " + DataLocation.FormatSize(free);
        StorageTotal = "Рахую…";

        var parts = await Task.Run(() => DataLocation.Measure());
        long total = parts.Sum(p => p.Bytes);
        StorageParts = parts.Select(p => new StorageRow(p.Name, p.Icon, DataLocation.FormatSize(p.Bytes),
            total <= 0 ? 0 : p.Bytes * 100.0 / total, p.Folder)).ToList();
        StorageTotal = "Разом " + DataLocation.FormatSize(total);
    }

    [RelayCommand]
    void OpenStorage() => Launcher.Open(DataLocation.Current);

    [RelayCommand]
    static void OpenFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        Launcher.Open(folder);
    }

    // ── Пам'ять розмови ──

    public ContextUsage Memory { get; } = new();

    /// <summary>Чат підписується на це, щоб стиснути розмову (переказати старі повідомлення).</summary>
    public event Action? CompactRequested;

    [RelayCommand(CanExecute = nameof(CanCompact))]
    void Compact() => CompactRequested?.Invoke();

    bool CanCompact() => Memory.Used > 0 && CompactRequested != null && Chat.CompactConversationCommand.CanExecute(null);

    /// <summary>Чат викликає після зміни розбивки пам'яті, щоб оновилася кнопка «Стиснути розмову».</summary>
    public void RefreshMemory() => CompactCommand.NotifyCanExecuteChanged();

    // ── Ollama ──

    [ObservableProperty] OllamaState ollama = OllamaState.Unknown;
    [ObservableProperty] string? ollamaVersion;

    public string OllamaText => Ollama switch
    {
        OllamaState.Running => OllamaVersion is { } v ? $"Ollama {v} працює" : "Ollama працює",
        OllamaState.Starting => "Ollama запускається…",
        OllamaState.Stopped => "Ollama не запущена",
        OllamaState.NotInstalled => "Ollama не встановлена",
        _ => "Перевіряю Ollama…",
    };

    public string OllamaTone => Ollama switch
    {
        OllamaState.Running => "Success",
        OllamaState.Starting or OllamaState.Unknown => "Warning",
        _ => "Danger",
    };

    public bool OllamaRunning => Ollama == OllamaState.Running;
    public bool OllamaBusy => Ollama is OllamaState.Starting or OllamaState.Unknown;
    public bool CanStartOllama => Ollama == OllamaState.Stopped;
    public bool OllamaInstalled => Ollama != OllamaState.NotInstalled;

    partial void OnOllamaChanged(OllamaState value)
    {
        NotifyOllama();
        if (value == OllamaState.Running)
        {
            _ = Models.RefreshInstalledAsync();
            _ = Chat.RefreshModelsAsync();
        }
        Models.OllamaNotInstalled = value == OllamaState.NotInstalled;
    }
    partial void OnOllamaVersionChanged(string? value) => NotifyOllama();

    void NotifyOllama()
    {
        OnPropertyChanged(nameof(OllamaText));
        OnPropertyChanged(nameof(OllamaTone));
        OnPropertyChanged(nameof(OllamaRunning));
        OnPropertyChanged(nameof(OllamaInstalled));
        OnPropertyChanged(nameof(OllamaBusy));
        OnPropertyChanged(nameof(CanStartOllama));
    }

    async Task RefreshOllamaAsync()
    {
        if (busy) return;
        string? version = await OllamaClient.VersionAsync(life.Token);
        if (busy) return;
        OllamaVersion = version;
        Ollama = version != null ? OllamaState.Running
            : await Task.Run(() => OllamaService.Installed) ? OllamaState.Stopped : OllamaState.NotInstalled;
    }

    [RelayCommand]
    async Task StartOllamaAsync()
    {
        if (busy) return;
        busy = true;
        try
        {
            Ollama = OllamaState.Starting;
            // Нові моделі — у папку Open Forge, якщо старих моделей деінде немає (інакше вони б «зникли» зі списку).
            await Task.Run(() =>
            {
                if (DataLocation.IsChosen && DataLocation.ForeignModelFolders().Count == 0) DataLocation.PointOllamaHere();
            });
            string? error = await Task.Run(OllamaService.Start);
            if (error != null)
            {
                Error = "Не вдалося запустити Ollama: " + error;
                return;
            }
            OllamaVersion = await OllamaService.WaitUntilUpAsync(TimeSpan.FromSeconds(30), life.Token);
            if (OllamaVersion == null) Error = "Ollama не відповіла за 30 секунд. Спробуй ще раз або перезавантаж ПК.";
        }
        finally
        {
            busy = false;
            await RefreshOllamaAsync();
        }
    }

    [RelayCommand]
    async Task StopOllamaAsync()
    {
        if (busy) return;
        busy = true;
        try
        {
            await Task.Run(OllamaService.Stop);
        }
        finally
        {
            busy = false;
            await RefreshOllamaAsync();
        }
    }

    [RelayCommand]
    async Task RestartOllamaAsync()
    {
        await StopOllamaAsync();
        await StartOllamaAsync();
    }

    [RelayCommand]
    static void DownloadOllama() => Launcher.Open(OllamaService.DownloadUrl);

    /// <summary>Вікно показує аркуш «Встановити Ollama».</summary>
    public event Action? InstallOllamaRequested;

    [RelayCommand]
    void InstallOllama() => InstallOllamaRequested?.Invoke();

    /// <summary>Після встановлення — одразу оновити статус і список моделей.</summary>
    public async Task AfterOllamaInstalledAsync()
    {
        await RefreshOllamaAsync();
        ShowNotice("Ollama встановлено й запущено. Тепер обери модель у каталозі.");
        Page = Page.Models;
    }

    // ── Каталог моделей ──

    public OpenForge.App.Models.ModelsViewModel Models { get; } = new();

    // ── Повідомлення внизу вікна ──

    /// <summary>Коротке повідомлення «готово» (саме зникає за 5 секунд).</summary>
    [ObservableProperty] string? notice;
    CancellationTokenSource? noticeTimer;

    public void ShowNotice(string text) => ShowNotice(text, 5);

    public async void ShowNotice(string text, int seconds)
    {
        noticeTimer?.Cancel();
        var timer = noticeTimer = new CancellationTokenSource();
        Notice = text;
        try
        {
            await Task.Delay(seconds * 1000, timer.Token);
            Notice = null;
        }
        catch (TaskCanceledException)
        {
            // Прийшло нове повідомлення — воно саме сховає себе.
        }
    }

    [RelayCommand] void DismissNotice() => Notice = null;

    /// <summary>Раз на добу тихо перевірити, чи вийшла нова версія (і сказати про це).</summary>
    async Task CheckUpdateAsync()
    {
        try
        {
            if ((DateTime.UtcNow - SettingsStore.Current.LastUpdateCheck).TotalHours < 20) return;
            await Task.Delay(TimeSpan.FromSeconds(15), life.Token);
            var update = await Services.Updates.AvailableAsync(life.Token);
            SettingsStore.Update(s => s.LastUpdateCheck = DateTime.UtcNow);
            if (update != null)
                ShowNotice($"Вийшла нова версія Open Forge {update.Version}. Оновити: «Налаштування» → «Про програму».", 15);
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>Повідомлення про помилку для показу внизу вікна (людською мовою).</summary>
    [ObservableProperty] string? error;

    [RelayCommand] void DismissError() => Error = null;

    // ── Навантаження ПК ──

    [ObservableProperty] LoadSample load = new(-1, -1, 0, 0, -1, -1, 0, 0);
    [ObservableProperty] PcSpecs? specs;

    public double CpuValue => Math.Max(0, Load.Cpu);
    public string CpuText => Load.Cpu < 0 ? "—" : $"{Load.Cpu:0} %";
    public double RamValue => Math.Max(0, Load.Ram);
    public string RamText => Load.RamTotalGb <= 0 ? "—" : $"{Load.RamUsedGb:0.0} / {Load.RamTotalGb:0} ГБ";
    public bool HasGpu => Load.Gpu >= 0;
    public double GpuValue => Math.Max(0, Load.Gpu);
    public string GpuText => Load.Gpu < 0 ? "—" : $"{Load.Gpu:0} %";
    public bool HasVram => Load.Vram >= 0;
    public double VramValue => Math.Max(0, Load.Vram);
    /// <summary>Друга смужка в бічному меню: відеопам'ять, а якщо її не видно — оперативна.</summary>
    public double SidebarMemoryValue => HasVram ? VramValue : RamValue;
    public string VramText => Load.VramTotalGb <= 0 ? "—" : $"{Load.VramUsedGb:0.0} / {Load.VramTotalGb:0} ГБ";

    partial void OnLoadChanged(LoadSample value)
    {
        foreach (var name in new[] { nameof(CpuValue), nameof(CpuText), nameof(RamValue), nameof(RamText), nameof(HasGpu),
                     nameof(GpuValue), nameof(GpuText), nameof(HasVram), nameof(VramValue), nameof(VramText), nameof(SidebarMemoryValue) })
            OnPropertyChanged(name);
    }

    /// <summary>Підпис моделі ПК у правій панелі: «RTX 4060 · 8 ГБ · RAM 32 ГБ».</summary>
    public string SpecsText => Specs is { } s
        ? $"{(string.IsNullOrWhiteSpace(s.GpuName) ? "Відеокарта невідома" : s.GpuName)} · {s.VramGb:0} ГБ · RAM {s.RamGb:0} ГБ · {s.Threads} потоків"
        : "Визначаю…";

    partial void OnSpecsChanged(PcSpecs? value) => OnPropertyChanged(nameof(SpecsText));

    async Task MonitorLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var sample = monitor.Sample();
            Application.Current?.Dispatcher.BeginInvoke(() => Load = sample);
            try { await Task.Delay(1500, ct); }
            catch (TaskCanceledException) { return; }
        }
    }

    public void Dispose()
    {
        life.Cancel();
        ollamaTimer.Stop();
        monitor.Dispose();
        life.Dispose();
    }
}

/// <summary>Рядок таблички «Сховище»: що це, скільки займає і яку частку від усього.</summary>
public sealed record StorageRow(string Name, string Icon, string Size, double Share, string Folder);

/// <summary>Папка проєкту в бічному меню режиму «Код».</summary>
public sealed record ProjectRow(string Name, string Folder);

/// <summary>Крок агента в правій панелі: назва й стан (виконується / готово / помилка).</summary>
public sealed partial class AgentStepRow : ObservableObject
{
    public AgentStepRow(string title) => Title = title;

    public string Title { get; }

    [ObservableProperty] string tone = "Warning";
    [ObservableProperty] bool running = true;
}
