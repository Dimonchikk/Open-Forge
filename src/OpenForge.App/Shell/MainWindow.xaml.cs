// Open Forge — головне вікно: навігація бічним меню, анімоване відкриття панелей, меню теми й Ollama,
// гарячі клавіші, палітра команд, автоматичне згортання у вузькому вікні, запам'ятовування розміру й положення.
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using OpenForge.App.Controls;
using OpenForge.App.Theme;
using OpenForge.App.Views;
using OpenForge.Core.Chat;
using OpenForge.Core.Storage;

namespace OpenForge.App.Shell;

public partial class MainWindow : AppWindow
{
    const double SidebarWidth = 260;
    const double InspectorWidth = 300;
    const double NarrowSidebar = 820;     // вужче — бічне меню ховається саме
    const double MinContent = 460;        // найвужчий розділ, поруч з яким ще поміщається права панель

    readonly ShellViewModel vm = new();
    readonly ListBox[] navLists;
    bool syncingNav;
    bool autoCollapsed;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = vm;
        navLists = [ChatNav];
        foreach (var list in navLists) list.SelectionChanged += OnNavSelected;
        ShowPage(vm.Page);

        Sidebar.Width = vm.SidebarOpen ? SidebarWidth : 0;
        Inspector.Width = vm.InspectorShown ? InspectorWidth : 0;
        SyncNav(vm.Page);
        vm.PropertyChanged += OnVmChanged;
        vm.InstallOllamaRequested += () => _ = ShowInstallOllamaAsync();
        vm.NewItemDone += () => chatPage?.FocusInput();
        // Клік по вже відкритому чату, коли на екрані інший розділ, — повертає до чату.
        foreach (var list in new[] { PinnedChats, RecentChats })
            list.PreviewMouseLeftButtonUp += (_, _) => Dispatcher.BeginInvoke(() => vm.Page = Page.Chat);
        CodeSessionList.PreviewMouseLeftButtonUp += (_, _) => Dispatcher.BeginInvoke(() => vm.Page = Page.Code);

        // Артефакти з відповідей — у панелі праворуч від чату.
        Controls.MarkdownView.ArtifactRequested += ShowArtifact;
        Closed += (_, _) => Controls.MarkdownView.ArtifactRequested -= ShowArtifact;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ShellViewModel.Page) && vm.Page != Page.Chat) CloseArtifact(); };
        // Інший чат (чи новий) — панель закривається. Список чатів теж повідомляє CurrentId, тож порівнюємо, чи чат справді інший.
        string? artifactChat = vm.Chat.CurrentId;
        vm.Chat.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(Chat.ChatViewModel.CurrentId)) return;
            string? now = vm.Chat.CurrentId;
            bool savedNewChat = artifactChat == null && now != null && vm.Chat.Messages.Count > 0;   // перше повідомлення щойно зберегло чат
            if (now != artifactChat && !savedNewChat) CloseArtifact();
            artifactChat = now;
        };

        InstallShortcuts();
        SourceInitialized += (_, _) => RestorePlacement();
        Closing += (_, _) => SavePlacement();
        Closed += (_, _) => vm.Dispose();
        SizeChanged += (_, _) => { AdaptToWidth(); SizeArtifact(); };
        Loaded += async (_, _) =>
        {
            if (App.ShotsDir is { } shots && App.SelfTest) await SelfTestAsync(shots);
            else if (App.ShotsDir is { } shots2) await TakeShotsAsync(shots2);
            else if (App.StartWithUninstall) await UninstallSheet.ShowAsync(Sheets);
            else await AskStorageAsync();
        };
    }

    // ── Артефакт ──

    ArtifactPanel? artifact;

    /// <summary>Показати код чи сторінку з відповіді в панелі праворуч (ширина — близько половини області чату).</summary>
    public void ShowArtifact(string lang, string code)
    {
        if (artifact == null)
        {
            artifact = new ArtifactPanel();
            artifact.CloseRequested += CloseArtifact;
            ArtifactHost.Content = artifact;
        }
        artifact.Show(lang, code);
        ArtifactHost.Visibility = Visibility.Visible;
        SizeArtifact();
    }

    void SizeArtifact()
    {
        if (ArtifactHost.Visibility != Visibility.Visible) return;
        double area = ActualWidth - (vm.SidebarOpen ? SidebarWidth : 0) - (vm.InspectorShown ? InspectorWidth : 0);
        ArtifactHost.Width = Math.Clamp(area * 0.5, 320, 900);
    }

    void CloseArtifact()
    {
        ArtifactHost.Visibility = Visibility.Collapsed;
    }

    // ── Сторінки розділів ──

    readonly EmptyPage emptyPage = new();
    SettingsPage? settingsPage;
    ModelsPage? modelsPage;
    ChatPage? chatPage;
    KnowledgePage? knowledgePage;
    ProjectsPage? projectsPage;
    ChatsPage? chatsPage;
    ArtifactsPage? artifactsPage;
    ComparePage? comparePage;
    DevicesPage? devicesPage;
    CodePage? codePage;

    /// <summary>Розділи, які вже зроблено, мають свою сторінку; решта поки показує порожній стан з поясненням.</summary>
    void ShowPage(Page page)
    {
        if (page == Page.Prompts)
        {
            // Шаблони тепер живуть у «Налаштуваннях».
            vm.Page = Page.Settings;
            settingsPage?.Show("templates");
            return;
        }
        if (page == Page.Settings)
        {
            // Налаштування не замінюють сторінку — відкриваються вікном поверх неї.
            SettingsHost.Content = settingsPage ??= new SettingsPage();
            SettingsOverlay.Visibility = Visibility.Visible;
            if (PageHost.Content == null) PageHost.Content = chatPage ??= NewChatPage();
            return;
        }
        SettingsOverlay.Visibility = Visibility.Collapsed;
        FrameworkElement view = page switch
        {
            Page.Chat => chatPage ??= NewChatPage(),
            Page.Settings => settingsPage ??= new SettingsPage(),
            Page.Models => modelsPage ??= new ModelsPage { DataContext = vm.Models },
            Page.Knowledge => knowledgePage ??= new KnowledgePage(vm),
            Page.Projects => projectsPage ??= new ProjectsPage(vm),
            Page.Chats => chatsPage ??= new ChatsPage(vm),
            Page.Artifacts => artifactsPage ??= new ArtifactsPage(vm, ShowArtifact),
            Page.Compare => comparePage ??= new ComparePage(vm),
            Page.Devices => devicesPage ??= new DevicesPage(vm),
            Page.Code => codePage ??= new CodePage(vm),
            _ => emptyPage,
        };
        if (!ReferenceEquals(PageHost.Content, view)) PageHost.Content = view;
    }

    void OnSettingsBackdrop(object sender, System.Windows.Input.MouseButtonEventArgs e) => vm.LeaveCommand.Execute(null);

    ChatPage NewChatPage()
    {
        var page = new ChatPage { DataContext = vm.Chat };
        page.Connect(vm);
        return page;
    }

    // ── Чати в бічному меню (меню правою кнопкою) ──

    static string? ChatIdOf(object sender) => (sender as FrameworkElement)?.Tag as string;

    async void OnRenameChat(object sender, RoutedEventArgs e)
    {
        if (ChatIdOf(sender) is not { } id) return;
        string current = vm.Chat.AllChats.FirstOrDefault(c => c.Id == id)?.Title ?? "";
        if (await InputSheet.AskAsync(this, "Перейменувати чат", "", current) is { Length: > 0 } title)
            vm.Chat.Rename(id, title);
    }

    void OnPinChat(object sender, RoutedEventArgs e)
    {
        if (ChatIdOf(sender) is { } id) vm.Chat.TogglePin(id);
    }

    /// <summary>«Додати в проєкт»: список проєктів, позначено поточний.</summary>
    void OnProjectMenu(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.MenuItem menu || menu.Tag is not string id) return;
        if (!ReferenceEquals(e.OriginalSource, menu)) return;
        FillProjectMenu(menu, id);
    }

    void FillProjectMenu(System.Windows.Controls.MenuItem menu, string id)
    {
        string? currentProject = ChatStore.All().FirstOrDefault(c => c.Id == id)?.Project;
        menu.Items.Clear();
        var projects = ProjectStore.All();
        foreach (var p in projects)
        {
            var item = new System.Windows.Controls.MenuItem { Header = p.Name, IsChecked = p.Id == currentProject };
            string pid = p.Id;
            item.Click += (_, _) => vm.Chat.SetProject(id, pid);
            menu.Items.Add(item);
        }
        if (projects.Count > 0) menu.Items.Add(new System.Windows.Controls.Separator());
        var create = new System.Windows.Controls.MenuItem { Header = "Новий проєкт…" };
        Ui.SetIcon(create, "Plus");
        create.Click += async (_, _) =>
        {
            if (await InputSheet.AskAsync(this, "Новий проєкт", "Назва проєкту — наприклад «Курсова» чи «Мій сайт».", "", "Створити") is { Length: > 0 } name)
            {
                var p = new Project { Name = name.Trim() };
                ProjectStore.Save(p);
                vm.Chat.SetProject(id, p.Id);
            }
        };
        menu.Items.Add(create);
        if (currentProject != null)
        {
            var none = new System.Windows.Controls.MenuItem { Header = "Вийняти з проєкту" };
            none.Click += (_, _) => vm.Chat.SetProject(id, null);
            menu.Items.Add(none);
        }
    }

    /// <summary>Меню назви чату вгорі — ті самі дії, що й правою кнопкою на чаті в бічному меню.</summary>
    void OnTitleMenu(object sender, RoutedEventArgs e)
    {
        if (!vm.IsChatPage || vm.Chat.CurrentId is not { } id)
        {
            if (vm.IsChatPage) vm.ShowNotice("Чат з'явиться в історії після першого повідомлення.");
            return;
        }
        bool pinned = ChatStore.All().FirstOrDefault(c => c.Id == id)?.Pinned == true;
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = TitleButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        System.Windows.Controls.MenuItem Item(string header, string icon, RoutedEventHandler click)
        {
            var m = new System.Windows.Controls.MenuItem { Header = header, Tag = id };
            Ui.SetIcon(m, icon);
            m.Click += click;
            menu.Items.Add(m);
            return m;
        }
        Item(pinned ? "Відкріпити" : "Закріпити", "Pin", OnPinChat);
        Item("Перейменувати…", "Pencil", OnRenameChat);
        var project = new System.Windows.Controls.MenuItem { Header = "Додати в проєкт", Tag = id };
        Ui.SetIcon(project, "FolderOpen");
        FillProjectMenu(project, id);
        menu.Items.Add(project);
        var save = new System.Windows.Controls.MenuItem { Header = "Зберегти як" };
        Ui.SetIcon(save, "Share");
        foreach (var (label, format) in new[] { ("Markdown (.md)", "md"), ("PDF", "pdf"), ("Word (.docx)", "docx") })
        {
            var f = new System.Windows.Controls.MenuItem { Header = label };
            string fmt = format;
            f.Click += (_, _) => _ = ExportAsync(id, fmt);
            save.Items.Add(f);
        }
        menu.Items.Add(save);
        menu.Items.Add(new System.Windows.Controls.Separator());
        var del = Item("Видалити…", "Trash2", OnDeleteChat);
        del.SetResourceReference(StyleProperty, "MenuItem.Destructive");
        menu.IsOpen = true;
    }

    // ── Папки й мітки ──

    void OnFolderMenu(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.MenuItem menu || menu.Tag is not string id) return;
        if (!ReferenceEquals(e.OriginalSource, menu)) return;
        string? currentFolder = ChatStore.All().FirstOrDefault(c => c.Id == id)?.Folder;
        menu.Items.Clear();
        var create = new System.Windows.Controls.MenuItem { Header = "Нова папка…" };
        Ui.SetIcon(create, "Plus");
        create.Click += async (_, _) =>
        {
            if (await InputSheet.AskAsync(this, "Нова папка", "Наприклад: «Навчання», «Робота», «Ідеї».", "", "Створити") is { Length: > 0 } name)
                vm.Chat.SetFolder(id, name);
        };
        menu.Items.Add(create);
        var folders = ChatStore.Folders();
        if (folders.Count > 0) menu.Items.Add(new System.Windows.Controls.Separator());
        foreach (string f in folders)
        {
            var item = new System.Windows.Controls.MenuItem { Header = f, IsChecked = string.Equals(f, currentFolder, StringComparison.CurrentCultureIgnoreCase) };
            string folder = f;
            item.Click += (_, _) => vm.Chat.SetFolder(id, folder);
            menu.Items.Add(item);
        }
        if (currentFolder != null)
        {
            menu.Items.Add(new System.Windows.Controls.Separator());
            var none = new System.Windows.Controls.MenuItem { Header = "Вийняти з папки" };
            none.Click += (_, _) => vm.Chat.SetFolder(id, null);
            menu.Items.Add(none);
        }
    }

    void OnColorChat(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.MenuItem { Tag: string id, CommandParameter: string color })
            vm.Chat.SetColor(id, color.Length == 0 ? null : color);
    }

    async void OnRenameFolder(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.MenuItem { Tag: string name }) return;
        if (await InputSheet.AskAsync(this, "Перейменувати папку", "", name) is { Length: > 0 } newName)
            vm.Chat.RenameFolder(name, newName);
    }

    void OnRemoveFolder(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.MenuItem { Tag: string name }) vm.Chat.RemoveFolder(name);
    }

    // ── Експорт ──

    void OnShare(object sender, RoutedEventArgs e)
    {
        if (vm.Chat.CurrentId is not { } id) return;
        var menu = new System.Windows.Controls.ContextMenu { PlacementTarget = ShareButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var (label, format, icon) in new[] { ("Markdown (.md)", "md", "FileText"), ("PDF", "pdf", "FileText"), ("Word (.docx)", "docx", "FileText") })
        {
            var f = new System.Windows.Controls.MenuItem { Header = label };
            Ui.SetIcon(f, icon);
            string fmt = format;
            f.Click += (_, _) => _ = ExportAsync(id, fmt);
            menu.Items.Add(f);
        }
        menu.IsOpen = true;
    }

    void OnExportChat(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.MenuItem { Tag: string id, CommandParameter: string format }) _ = ExportAsync(id, format);
    }

    async Task ExportAsync(string id, string format)
    {
        if (ChatStore.Open(id) is not { } chat) return;
        string safe = string.Concat(chat.Title.Split(System.IO.Path.GetInvalidFileNameChars())).Trim();
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = (safe.Length > 0 ? safe : "Чат") + "." + format,
            Filter = format switch
            {
                "pdf" => "PDF|*.pdf",
                "docx" => "Документ Word|*.docx",
                _ => "Markdown|*.md",
            },
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dialog.ShowDialog(this) != true) return;
        string file = dialog.FileName;
        try
        {
            switch (format)
            {
                case "pdf":
                    vm.ShowNotice("Створюю PDF…");
                    await Services.ChatExport.SavePdfAsync(chat, file);
                    break;
                case "docx":
                    await Task.Run(() => Services.ChatExport.SaveDocx(chat, file));
                    break;
                default:
                    await System.IO.File.WriteAllTextAsync(file, Services.ChatExport.ToMarkdown(chat), new System.Text.UTF8Encoding(false));
                    break;
            }
            vm.ShowNotice("Збережено: " + System.IO.Path.GetFileName(file));
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{file}\"")?.Dispose();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception
                                       or InvalidOperationException or System.Xml.XmlException)
        {
            vm.Error = "Не вдалося зберегти чат: " + ex.Message;
        }
    }

    void OnRevealChat(object sender, RoutedEventArgs e)
    {
        if (ChatIdOf(sender) is not { } id) return;
        string file = System.IO.Path.Combine(AppPaths.Chats, id + ".json");
        if (System.IO.File.Exists(file)) System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{file}\"")?.Dispose();
    }

    async void OnDeleteChat(object sender, RoutedEventArgs e)
    {
        if (ChatIdOf(sender) is not { } id) return;
        string title = vm.Chat.AllChats.FirstOrDefault(c => c.Id == id)?.Title ?? "чат";
        if (await ConfirmSheet.AskAsync(this, $"Видалити «{title}»?", "Розмову буде видалено з диска назавжди.", "Видалити", destructive: true))
            vm.Chat.Delete(id);
    }

    // ── Перший запуск: де зберігати дані ──

    async Task AskStorageAsync()
    {
        if (DataLocation.MissingFolder is { } missing)
            vm.Error = $"Папку даних «{missing}» не знайдено — можливо, диск відключено. Поки працюю в папці за замовчуванням.";
        else if (!DataLocation.IsChosen)
        {
            await Sheets.Show(new StorageSheet(firstRun: true, vm), 560);
            // Перший запуск і Ollama ще немає — одразу пропонуємо встановити.
            if (!Core.Ollama.OllamaService.Installed) await ShowInstallOllamaAsync();
        }
    }

    async Task ShowInstallOllamaAsync()
    {
        if (Sheets.IsSheetOpen) return;
        if (await Sheets.Show(new OllamaInstallSheet(), 560) is true)
            await vm.AfterOllamaInstalledAsync();
    }

    // ── Навігація ──

    void OnNavSelected(object sender, SelectionChangedEventArgs e)
    {
        if (syncingNav || sender is not ListBox list || list.SelectedItem is not ListBoxItem { Tag: Page page }) return;
        vm.Page = page;
    }

    void SyncNav(Page page)
    {
        syncingNav = true;
        try
        {
            foreach (var list in navLists)
                list.SelectedItem = list.Items.OfType<ListBoxItem>().FirstOrDefault(i => i.Tag is Page p && p == page);
        }
        finally { syncingNav = false; }
    }

    void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ShellViewModel.Page):
                SyncNav(vm.Page);
                ShowPage(vm.Page);
                break;
            case nameof(ShellViewModel.ProjectFolder):
                ShowPage(vm.Page);
                break;
            case nameof(ShellViewModel.SidebarOpen):
                Slide(Sidebar, vm.SidebarOpen ? SidebarWidth : 0);
                break;
            case nameof(ShellViewModel.InspectorShown):
                Slide(Inspector, vm.InspectorShown ? InspectorWidth : 0);
                break;
        }
    }

    // Панелі виїжджають плавно (без перельоту: «пружина» ширини змушувала б текст стрибати).
    static void Slide(FrameworkElement panel, double to) =>
        Motion.To(panel, WidthProperty, to, Motion.Or(Motion.Normal), Motion.Smooth);

    /// <summary>У вузькому вікні бічне меню ховається саме, а коли вікно знову широке — повертається.</summary>
    void AdaptToWidth()
    {
        if (!IsLoaded) return;
        bool narrow = ActualWidth < NarrowSidebar;
        if (narrow && vm.SidebarOpen && !autoCollapsed)
        {
            autoCollapsed = true;
            vm.SetSidebarAuto(false);
        }
        else if (!narrow && autoCollapsed)
        {
            autoCollapsed = false;
            if (!SettingsStore.Current.SidebarCollapsed) vm.SetSidebarAuto(true);
        }
        // Права панель не повинна стискати розділ вужче за MinContent — тоді вона закривається.
        double content = ActualWidth - (vm.SidebarOpen ? SidebarWidth : 0) - InspectorWidth;
        if (vm.InspectorShown && content < MinContent) vm.InspectorOpen = false;
    }

    // ── Меню профілю (як у Claude): налаштування, інструменти, тема ──

    void OnProfileMenu(object sender, RoutedEventArgs e)
    {
        var mode = SettingsStore.Current.Theme;
        ThemeAuto.IsChecked = mode == ThemeMode.Auto;
        ThemeLight.IsChecked = mode == ThemeMode.Light;
        ThemeDark.IsChecked = mode == ThemeMode.Dark;
        if (ProfileButton.ContextMenu is not { } menu) return;
        menu.DataContext = vm;
        menu.PlacementTarget = ProfileButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        menu.MinWidth = ProfileButton.ActualWidth;
        menu.IsOpen = true;
    }

    void OnThemePicked(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: ThemeMode mode }) vm.SetThemeCommand.Execute(mode);
    }

    // ── Сесії «Коду» в бічному меню ──

    void OnRevealSession(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is string folder && System.IO.Directory.Exists(folder)) OpenForge.App.Launcher.Open(folder);
    }

    async void OnDeleteSession(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not string id) return;
        if (!await ConfirmSheet.AskAsync(this, "Видалити сесію?",
                "Стрічка кроків і пам'ять цієї сесії зникнуть. Файли в папці проєкту залишаться.", "Видалити", destructive: true)) return;
        vm.DeleteCodeSessionCommand.Execute(id);
    }

    // ── Меню Ollama (тема — у «Налаштуваннях» і в меню профілю) ──

    void OnOllamaMenu(object sender, RoutedEventArgs e) => OpenMenu(OllamaButton);

    void OpenMenu(Button owner)
    {
        if (owner.ContextMenu is not { } menu) return;
        menu.DataContext = vm;
        menu.PlacementTarget = owner;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.HorizontalOffset = 0;
        menu.VerticalOffset = 4;
        menu.IsOpen = true;
    }

    // ── Гарячі клавіші ──

    void InstallShortcuts()
    {
        void Bind(Key key, ModifierKeys mods, Action action) =>
            InputBindings.Add(new KeyBinding(new RelayCommand(action), key, mods));

        Bind(Key.K, ModifierKeys.Control, () => _ = ShowPaletteAsync());
        Bind(Key.N, ModifierKeys.Control, () => vm.NewItemCommand.Execute(null));
        Bind(Key.B, ModifierKeys.Control, () => { autoCollapsed = false; vm.SidebarOpen = !vm.SidebarOpen; });
        Bind(Key.I, ModifierKeys.Control, () => vm.InspectorOpen = !vm.InspectorOpen);
        Bind(Key.OemComma, ModifierKeys.Control, () => vm.Page = Page.Settings);
        // Esc у «Налаштуваннях» чи каталозі моделей — вийти туди, звідки прийшли.
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || Sheets.IsSheetOpen || vm.Page is not (Page.Settings or Page.Models)) return;
            e.Handled = true;
            vm.LeaveCommand.Execute(null);
        };
        Bind(Key.Left, ModifierKeys.Alt, () => vm.GoBackCommand.Execute(null));
        Bind(Key.Right, ModifierKeys.Alt, () => vm.GoForwardCommand.Execute(null));
        Bind(Key.D1, ModifierKeys.Control, () => vm.ModeIndex = 0);
        Bind(Key.D2, ModifierKeys.Control, () => vm.ModeIndex = 1);
        Bind(Key.F, ModifierKeys.Control, () =>
        {
            // Пошук у чатах — на сторінці «Чати», як у Claude.
            vm.Page = Page.Chats;
            chatsPage?.FocusSearch();
        });
    }

    // ── Палітра команд ──

    async Task ShowPaletteAsync()
    {
        if (Sheets.IsSheetOpen) return;
        var result = await Sheets.Show(new CommandPalette(BuildCommands()), 560);
        if (result is PaletteCommand command) command.Run();
    }

    List<PaletteCommand> BuildCommands()
    {
        var list = new List<PaletteCommand>
        {
            new(vm.NewItemLabel, "Дія", "SquarePen", Tone.Accent, "Ctrl+N", "новий чат проєкт створити", () => vm.NewItemCommand.Execute(null)),
            new("Перейти в режим «Чат»", "Режим", "MessageSquare", Tone.Accent, "Ctrl+1", "чат розмова режим", () => vm.ModeIndex = 0),
            new("Перейти в режим «Код»", "Режим", "SquareTerminal", Tone.Teal, "Ctrl+2", "код агент режим програмування", () => vm.ModeIndex = 1),
            new("Обрати папку проєкту", "Код", "FolderOpen", Tone.Teal, "", "папка проєкт агент", () => vm.PickProjectCommand.Execute(null)),
        };

        foreach (var info in Pages.All.Values.Where(i => vm.ExtraTools || !Pages.Extra.Contains(i.Page)))
            list.Add(new(info.Title, "Розділ", info.Icon, Enum.Parse<Tone>(info.Tone),
                info.Page == Page.Settings ? "Ctrl+," : "", info.EmptyTitle, () => vm.Page = info.Page));

        list.Add(new("Бічне меню", "Вигляд", "PanelLeft", Tone.Neutral, "Ctrl+B", "сховати показати меню", () => vm.SidebarOpen = !vm.SidebarOpen));
        list.Add(new("Права панель", "Вигляд", "PanelRight", Tone.Neutral, "Ctrl+I", "середовище пам'ять прогрес результати",
            () => vm.InspectorOpen = !vm.InspectorOpen));
        list.Add(new("Світла тема", "Вигляд", "Sun", Tone.Warning, "", "тема світла день", () => vm.SetThemeCommand.Execute(ThemeMode.Light)));
        list.Add(new("Темна тема", "Вигляд", "Moon", Tone.Purple, "", "тема темна ніч", () => vm.SetThemeCommand.Execute(ThemeMode.Dark)));
        list.Add(new("Тема як у Windows", "Вигляд", "SunMoon", Tone.Neutral, "", "тема авто система", () => vm.SetThemeCommand.Execute(ThemeMode.Auto)));

        if (vm.CanStartOllama)
            list.Add(new("Запустити Ollama", "Ollama", "Play", Tone.Success, "", "ollama старт сервер", () => vm.StartOllamaCommand.Execute(null)));
        if (vm.OllamaRunning)
        {
            list.Add(new("Перезапустити Ollama", "Ollama", "RefreshCw", Tone.Warning, "", "ollama рестарт", () => vm.RestartOllamaCommand.Execute(null)));
            list.Add(new("Зупинити Ollama", "Ollama", "Square", Tone.Danger, "", "ollama стоп звільнити пам'ять", () => vm.StopOllamaCommand.Execute(null)));
        }
        if (!vm.OllamaInstalled)
            list.Add(new("Встановити Ollama", "Ollama", "Download", Tone.Success, "", "ollama встановити завантажити", () => vm.InstallOllamaCommand.Execute(null)));

        list.Add(new("Відкрити папку даних", "Файли", "Folder", Tone.Neutral, "", "дані налаштування журнал", () => Launcher.Open(AppPaths.Data)));
        return list;
    }

    // ── Показ з другої копії програми ──

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
        Topmost = true;    // Windows не дає просто так вихопити фокус — короткий трюк з Topmost
        Topmost = false;
        Focus();
    }

    /// <summary>Видалення запустили з Windows, поки програма відкрита, — показати вікно видалення тут.</summary>
    public void ShowUninstall()
    {
        BringToFront();
        _ = UninstallSheet.ShowAsync(Sheets);
    }

    // ── Розмір і положення ──

    void RestorePlacement()
    {
        var s = SettingsStore.Current;
        if (s.WindowWidth < MinWidth || s.WindowHeight < MinHeight) return;
        var saved = new Rect(s.WindowLeft, s.WindowTop, s.WindowWidth, s.WindowHeight);
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
            SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        // Монітор могли відключити — тоді лишаємо вікно по центру.
        var visible = Rect.Intersect(saved, screen);
        if (visible.IsEmpty || visible.Width < 200 || visible.Height < 120) return;

        // Не більше за робочу область екрана (без панелі завдань), щоб низ вікна не ховався.
        var work = SystemParameters.WorkArea;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = Math.Min(saved.Width, work.Width);
        Height = Math.Min(saved.Height, work.Height);
        Left = saved.Left;
        Top = saved.Top;
        if (Top + Height > screen.Bottom) Top = Math.Max(screen.Top, work.Bottom - Height);
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    void SavePlacement()
    {
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (r.IsEmpty) return;
        SettingsStore.Update(s =>
        {
            s.WindowLeft = r.Left;
            s.WindowTop = r.Top;
            s.WindowWidth = r.Width;
            s.WindowHeight = r.Height;
            s.WindowMaximized = WindowState == WindowState.Maximized;
        });
    }
}
