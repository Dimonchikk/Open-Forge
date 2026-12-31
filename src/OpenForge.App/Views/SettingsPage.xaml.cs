// Open Forge — сторінка «Налаштування»: категорії ліворуч (Загальні, Модель, Пам'ять і навички, Сховище, Про програму),
// вміст праворуч. При кожному відкритті перераховує, скільки місця що займає.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OpenForge.App.Controls;
using OpenForge.App.Services;
using OpenForge.App.Shell;
using OpenForge.Core.Chat;
using OpenForge.Core.Hardware;
using OpenForge.Core.Ollama;
using OpenForge.Core.Storage;

namespace OpenForge.App.Views;

public partial class SettingsPage : UserControl
{
    sealed record Category(string Key, string Title, string Icon, Tone Tone);

    static readonly Category[] All =
    [
        new("general", "Загальні", "Settings", Tone.Purple),
        new("model", "Модель", "Sparkles", Tone.Accent),
        new("memory", "Пам'ять і навички", "Brain", Tone.Warning),
        new("templates", "Шаблони", "Library", Tone.Accent),
        new("storage", "Сховище", "HardDrive", Tone.Teal),
        new("about", "Про програму", "Info", Tone.Neutral),
    ];

    readonly StackPanel modelSection = new() { Tag = "model" };
    readonly StackPanel memorySection = new() { Tag = "memory" };
    readonly StackPanel aboutSection = new() { Tag = "about" };
    readonly StackPanel templatesSection = new() { Tag = "templates" };
    string current = "general";

    public SettingsPage()
    {
        InitializeComponent();
        foreach (var c in All)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            // Як у Claude: проста лінійна іконка без кольорової плитки.
            var ic = new Icon { Kind = c.Icon, Size = 16, Margin = new Thickness(2, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            ic.SetResourceReference(Icon.ForegroundProperty, "Brush.TextSecondary");
            row.Children.Add(ic);
            row.Children.Add(new TextBlock { Text = c.Title, VerticalAlignment = VerticalAlignment.Center });
            Categories.Items.Add(new ListBoxItem { Content = row, Tag = c.Key });
        }
        // Порядок у Body: заголовок, «Загальні» (XAML), «Модель», «Пам'ять», «Сховище» (XAML), «Про програму» + «Видалення» (XAML).
        Body.Children.Insert(Body.Children.IndexOf(StorageSection), memorySection);
        Body.Children.Insert(Body.Children.IndexOf(memorySection), modelSection);
        Body.Children.Insert(Body.Children.IndexOf(StorageSection), templatesSection);
        Body.Children.Insert(Body.Children.IndexOf(DeleteSection), aboutSection);

        // «Загальні»: сповіщення Windows.
        var notify = new ToggleSwitch { IsChecked = SettingsStore.Current.Notifications, VerticalAlignment = VerticalAlignment.Center };
        notify.Checked += (_, _) => SettingsStore.Update(x => x.Notifications = true);
        notify.Unchecked += (_, _) => SettingsStore.Update(x => x.Notifications = false);
        LookSection.Children.Add(Gap(Kit.Section("Сповіщення", Tone.Danger, "Bell")));
        LookSection.Children.Add(Kit.Card(Kit.Row("Сповіщати, коли все готово",
            "Якщо вікно згорнуте чи ти в іншій програмі — Windows покаже сповіщення, коли модель відповіла чи агент закінчив роботу.",
            null, notify)));

        // Профіль, як у Claude: як звертатися в привітанні й унизу бічного меню.
        var nameBox = new TextBox { Width = 220, Text = SettingsStore.Current.DisplayName ?? "", VerticalAlignment = VerticalAlignment.Center };
        Field.SetPlaceholder(nameBox, ShellViewModel.DisplayName());
        nameBox.TextChanged += (_, _) =>
        {
            SettingsStore.Update(x => x.DisplayName = nameBox.Text.Trim().Length > 0 ? nameBox.Text.Trim() : null);
            Vm?.RefreshUserName();
        };
        LookSection.Children.Insert(0, Kit.Card(Kit.Row("Як до тебе звертатися",
            "Ім'я для привітання на новому чаті й унизу бічного меню.", null, nameBox)));
        LookSection.Children.Insert(0, Gap(Kit.Section("Профіль", Tone.Accent, "Star")));

        BuildModel();
        BuildMemory();
        BuildAbout();
        Library.Changed += () => Dispatcher.BeginInvoke(BuildMemory);
        Categories.SelectedIndex = 0;

        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is not true) return;
            if (DataContext is ShellViewModel vm) vm.RefreshStorage();
            BuildMemory();
        };
    }

    ShellViewModel? Vm => DataContext as ShellViewModel;

    /// <summary>Відкрити певну категорію (наприклад, «memory» з підказки в чаті).</summary>
    public void Show(string key)
    {
        for (int i = 0; i < Categories.Items.Count; i++)
            if (Categories.Items[i] is ListBoxItem { Tag: string k } && k == key) Categories.SelectedIndex = i;
    }

    void OnCategory(object sender, SelectionChangedEventArgs e)
    {
        if (Categories.SelectedItem is not ListBoxItem { Tag: string key }) return;
        current = key;
        // Шаблони будуються, коли їх уперше відкривають (потрібна модель оболонки для вставки в чат).
        if (key == "templates" && templatesSection.Children.Count == 0 && Vm is { } shell)
            templatesSection.Children.Add(new PromptsPage(shell, embedded: true));
        SectionTitle.Text = All.First(c => c.Key == key).Title;
        foreach (var child in Body.Children.OfType<FrameworkElement>())
            if (child.Tag is string tag) child.Visibility = tag == key ? Visibility.Visible : Visibility.Collapsed;
        Scroller.ScrollToTop();
    }

    // ═════════════ Модель ═════════════

    void BuildModel()
    {
        var s = SettingsStore.Current;
        modelSection.Children.Clear();

        // Рушії: Ollama (основний) і Magnitude (для великих MoE-моделей).
        modelSection.Children.Add(Gap(Kit.Section("Рушії", Tone.Teal, "Cpu")));
        var engines = new StackPanel();
        engines.Children.Add(Kit.Row("Ollama", "Основний рушій: каталог «Моделі», завантаження й усі розділи програми.",
            new ToneTile { Tone = Tone.Success, Icon = "Package", Size = 32 }));
        engines.Children.Add(Kit.Divider());
        var magStatus = Kit.Text("Перевіряю…", "Text.Secondary");
        var magToggle = new ToggleSwitch { IsChecked = s.UseMagnitude, VerticalAlignment = VerticalAlignment.Top, ToolTip = "Показувати моделі Magnitude у виборі моделі" };
        magToggle.Checked += (_, _) => { SettingsStore.Update(x => x.UseMagnitude = true); _ = Vm?.Chat.RefreshModelsAsync(); };
        magToggle.Unchecked += (_, _) => { SettingsStore.Update(x => x.UseMagnitude = false); _ = Vm?.Chat.RefreshModelsAsync(); };
        var magAction = Kit.Button("Встановити", "Download", click: () => { });
        var magMove = Kit.Button("Моделі — до Open Forge", "HardDrive", click: () => { });
        magMove.Margin = new Thickness(8, 0, 0, 0);
        var magModels = Kit.Text("", "Text.Caption", wrap: false);
        magModels.Margin = new Thickness(0, 8, 0, 0);
        var magButtons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        magButtons.Children.Add(magAction);
        magButtons.Children.Add(magMove);

        var magRow = new DockPanel { Margin = new Thickness(16, 14, 16, 14) };
        DockPanel.SetDock(magToggle, Dock.Right);
        magRow.Children.Add(magToggle);
        var magTile = new ToneTile { Tone = Tone.Purple, Icon = "Zap", Size = 32, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(magTile, Dock.Left);
        magRow.Children.Add(magTile);
        var magTitles = new StackPanel { Margin = new Thickness(0, 0, 16, 0) };
        magTitles.Children.Add(Kit.Text("Magnitude", "Text.Headline"));
        magTitles.Children.Add(Kit.Text("Для великих моделей (наприклад, 35B-A3B): розкладає їх між відеокартою, оперативною пам'яттю й SSD. " +
                                        "Моделі завантажуються в самому Magnitude й з'являються тут з позначкою «magnitude/».", "Text.Secondary"));
        magStatus.Margin = new Thickness(0, 8, 0, 0);
        magTitles.Children.Add(magStatus);
        magTitles.Children.Add(magButtons);
        magTitles.Children.Add(magModels);
        magRow.Children.Add(magTitles);
        engines.Children.Add(magRow);
        modelSection.Children.Add(Kit.Card(engines));
        _ = RefreshMagnitudeAsync(magStatus, magAction, magModels, magMove);

        // Інструкція
        modelSection.Children.Add(Gap(Kit.Section("Інструкція для моделі", Tone.Accent, "SquarePen")));
        var prompt = Kit.Area(s.SystemPrompt, 130);
        Field.SetPlaceholder(prompt, "Наприклад: «Відповідай українською, коротко й по суті».");
        prompt.LostFocus += (_, _) => SettingsStore.Update(x => x.SystemPrompt = prompt.Text.Trim());
        var reset = Kit.Button("Як було спочатку", "RotateCcw", "Button.Ghost", () =>
        {
            prompt.Text = new AppSettings().SystemPrompt;
            SettingsStore.Update(x => x.SystemPrompt = prompt.Text);
        });
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        reset.Margin = new Thickness(4, -4, 0, 0);
        var promptBox = new StackPanel { Margin = new Thickness(16, 12, 16, 12) };
        promptBox.Children.Add(Kit.Text("Модель читає її перед кожною розмовою — у чаті, порівнянні й агенті.", "Text.Secondary"));
        prompt.Margin = new Thickness(0, 8, 0, 0);
        promptBox.Children.Add(prompt);
        modelSection.Children.Add(Kit.Card(promptBox));
        modelSection.Children.Add(reset);

        // Пам'ять розмови
        modelSection.Children.Add(Gap(Kit.Section("Пам'ять розмови", Tone.Purple, "MemoryStick")));
        int[] sizes = [4096, 8192, 16384, 32768];
        var ctx = new SegmentedControl { VerticalAlignment = VerticalAlignment.Center };
        foreach (int z in sizes) ctx.Items.Add(new SegmentedItem { Content = $"{z / 1024}K" });
        ctx.SelectedIndex = Math.Max(0, Array.IndexOf(sizes, sizes.OrderBy(z => Math.Abs(z - s.ContextSize)).First()));
        ctx.SelectionChanged += (_, _) =>
        {
            if (ctx.SelectedIndex < 0) return;
            int value = sizes[ctx.SelectedIndex];
            SettingsStore.Update(x => x.ContextSize = value);
            if (Vm is { } vm) vm.Memory.Limit = value;
        };
        modelSection.Children.Add(Kit.Card(Kit.Stacked("Скільки модель пам'ятає",
            "Більше — модель пам'ятає довшу розмову й більші файли, але потребує більше пам'яті й повільніше відповідає. " + ContextAdvice(),
            ctx)));

        // Температура
        modelSection.Children.Add(Gap(Kit.Section("Стиль відповідей", Tone.Warning, "WandSparkles")));
        var label = Kit.Text("", "Text.Numeric", wrap: false);
        label.VerticalAlignment = VerticalAlignment.Center;
        label.Width = 170;
        label.TextAlignment = TextAlignment.Right;
        var slider = new Slider { Minimum = 0, Maximum = 1.5, TickFrequency = 0.1, IsSnapToTickEnabled = true, Width = 200, Value = s.Temperature, VerticalAlignment = VerticalAlignment.Center };
        void Label() => label.Text = $"{slider.Value:0.0} · " + (slider.Value < 0.35 ? "точно" : slider.Value < 0.9 ? "збалансовано" : "творчо");
        Label();
        slider.ValueChanged += (_, _) =>
        {
            Label();
            double v = Math.Round(slider.Value, 1);
            SettingsStore.Update(x => x.Temperature = v);
        };
        var tempRight = new StackPanel { Orientation = Orientation.Horizontal };
        tempRight.Children.Add(slider);
        tempRight.Children.Add(label);
        var styleCard = new StackPanel();
        label.TextAlignment = TextAlignment.Left;
        label.Margin = new Thickness(14, 0, 0, 0);
        slider.Width = 240;
        styleCard.Children.Add(Kit.Stacked("Температура", "Менше — точніші й передбачуваніші відповіді (код, факти), більше — різноманітніші (ідеї, тексти).", tempRight));
        styleCard.Children.Add(Kit.Divider());

        // «Думати»
        string[] keys = ["off", "auto", "on"];
        var think = new SegmentedControl { VerticalAlignment = VerticalAlignment.Center };
        foreach (string t in new[] { "Не думати", "Авто", "Думати" }) think.Items.Add(new SegmentedItem { Content = t });
        think.SelectedIndex = s.ThinkMode switch { "off" => 0, "auto" => 1, _ => 2 };
        think.SelectionChanged += (_, _) =>
        {
            if (think.SelectedIndex >= 0) SettingsStore.Update(x => x.ThinkMode = keys[think.SelectedIndex]);
        };
        styleCard.Children.Add(Kit.Stacked("Думки моделі",
            "Для моделей, що вміють міркувати (Qwen 3, DeepSeek R1, GPT-OSS…): «Думати» — розумніше, але довше. Можна змінити й у самому чаті.",
            think));
        styleCard.Children.Add(Kit.Divider());

        var skills = new ToggleSwitch { IsChecked = s.SkillProposals, VerticalAlignment = VerticalAlignment.Center };
        skills.Checked += (_, _) => SettingsStore.Update(x => x.SkillProposals = true);
        skills.Unchecked += (_, _) => SettingsStore.Update(x => x.SkillProposals = false);
        styleCard.Children.Add(Kit.Row("Пропонувати навички й запам'ятовувати",
            "Модель може запропонувати зберегти корисний спосіб роботи як навичку чи запам'ятати факт про тебе — ти погоджуєшся кнопкою.",
            null, skills));
        modelSection.Children.Add(Kit.Card(styleCard));
    }

    async Task RefreshMagnitudeAsync(TextBlock status, Button action, TextBlock modelsLine, Button move)
    {
        // Де лежать (і куди завантажуватимуться) моделі Magnitude.
        bool ours = Magnitude.UsesOurFolder;
        modelsLine.Text = "Папка моделей: " + Magnitude.ModelsDir;
        modelsLine.ToolTip = Magnitude.ModelsDir;
        move.Visibility = ours ? Visibility.Collapsed : Visibility.Visible;
        move.ToolTip = "Перенести моделі Magnitude в " + Magnitude.OurModelsDir + " — поруч з моделями Ollama";
        move.Click += async (_, _) =>
        {
            if (await Magnitude.RunningAsync())
            {
                if (Vm is { } v) v.Error = "Спершу закрий Magnitude (значок біля годинника → Quit), щоб перенести його моделі.";
                return;
            }
            move.IsEnabled = false;
            var progress = new Progress<MoveProgress>(p => move.Content = $"Переношу… {p.Percent:0} %");
            try
            {
                await Task.Run(() => Magnitude.UseOurFolderAsync(progress, CancellationToken.None));
                Vm?.ShowNotice("Готово: Magnitude тепер зберігає моделі в " + Magnitude.OurModelsDir);
            }
            catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or ArgumentException)
            {
                if (Vm is { } v) v.Error = "Не вдалося перенести моделі Magnitude: " + e.Message;
            }
            BuildModel();
        };

        bool running = await Magnitude.RunningAsync();
        bool installed = running || Magnitude.Installed;
        var models = running ? await Magnitude.ModelsAsync() : null;
        status.Text = running
            ? $"Працює · моделей: {models?.Count ?? 0}" + (models is { Count: 0 } ? " — завантаж модель у програмі Magnitude" : "")
            : installed ? "Встановлено, але не запущено"
            : "Не встановлено · безкоштовно, відкритий код. Його моделі зберігатимуться поруч з моделями Ollama, у папці Open Forge.";
        action.Content = running ? "Оновити" : installed ? "Запустити" : "Встановити";
        action.Click += async (_, _) =>
        {
            if (!installed)
            {
                // Ще до першого запуску кажемо Magnitude зберігати моделі поруч з усім Open Forge (наприклад, на D:).
                try { await Task.Run(() => Magnitude.UseOurFolderAsync(null, CancellationToken.None)); }
                catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or ArgumentException) { }
                Launcher.Open(Magnitude.Site);
                BuildModel();
                return;
            }
            if (!running && Magnitude.AppPath is { } app) Launcher.Open(app);
            await Task.Delay(running ? 0 : 4000);
            if (Vm is { } vm) await vm.Chat.RefreshModelsAsync();
            status.Text = "Перевіряю…";
            BuildModel();
        };
    }

    static string ContextAdvice()
    {
        if (HardwareInfo.SpecsIfReady is not { } s) return "";
        string advice = s.VramGb >= 16 ? "32K" : s.VramGb >= 10 ? "16K" : s.VramGb >= 6 || s.RamGb >= 32 ? "8K" : "4K";
        return $"Для твого ПК раджу {advice}.";
    }

    // ═════════════ Пам'ять і навички ═════════════

    void BuildMemory()
    {
        memorySection.Children.Clear();

        // Про тебе
        var add = Kit.Button("Додати", "Plus", click: () => _ = AddFactAsync());
        memorySection.Children.Add(Gap(Kit.Section("Що модель знає про тебе", Tone.Warning, "Brain", add)));
        var facts = Library.Memory();
        if (facts.Count == 0)
            memorySection.Children.Add(Kit.Card(Kit.Row("Поки нічого",
                "Коли модель запропонує щось запам'ятати і ти погодишся, факт з'явиться тут. Його додаватимуть до кожної розмови.")));
        else
        {
            var list = new StackPanel();
            for (int i = 0; i < facts.Count; i++)
            {
                int index = i;
                if (i > 0) list.Children.Add(Kit.Divider());
                list.Children.Add(Kit.Row(facts[i], "", null,
                    Kit.IconButton("Pencil", "Змінити", () => _ = EditFactAsync(index)),
                    Kit.IconButton("Trash2", "Забути", () =>
                    {
                        var all = Library.Memory();
                        if (index < all.Count) all.RemoveAt(index);
                        Library.SaveMemory(all);
                        BuildMemory();
                    })));
            }
            memorySection.Children.Add(Kit.Card(list));
        }

        // Навички
        var newSkill = Kit.Button("Нова навичка", "Plus", click: () => _ = EditSkillAsync(null));
        memorySection.Children.Add(Gap(Kit.Section("Навички", Tone.Purple, "WandSparkles", newSkill)));
        var skills = Library.Skills();
        if (skills.Count == 0)
            memorySection.Children.Add(Kit.Card(Kit.Row("Навичок ще немає",
                "Навичка — інструкція, як робити певну роботу (наприклад, «Як я пишу листи»). Модель застосовує її сама, коли завдання підходить.")));
        else
        {
            var list = new StackPanel();
            for (int i = 0; i < skills.Count; i++)
            {
                var sk = skills[i];
                if (i > 0) list.Children.Add(Kit.Divider());
                var on = new ToggleSwitch { IsChecked = sk.Enabled, VerticalAlignment = VerticalAlignment.Center, ToolTip = "Увімкнена" };
                on.Checked += (_, _) => Library.SetSkillEnabled(sk, true);
                on.Unchecked += (_, _) => Library.SetSkillEnabled(sk, false);
                list.Children.Add(Kit.Row(sk.Name, sk.Description, null, on,
                    Kit.IconButton("Pencil", "Змінити", () => _ = EditSkillAsync(sk)),
                    Kit.IconButton("Trash2", "Видалити", () => _ = DeleteSkillAsync(sk))));
            }
            memorySection.Children.Add(Kit.Card(list));
        }
    }

    async Task AddFactAsync()
    {
        if (await InputSheet.AskAsync(this, "Запам'ятати про тебе", "Наприклад: «Я студент-будівельник, пишу українською».", "", "Запам'ятати") is { Length: > 0 } fact)
        {
            Library.Remember(fact.Trim());
            BuildMemory();
        }
    }

    async Task EditFactAsync(int index)
    {
        var all = Library.Memory();
        if (index >= all.Count) return;
        if (await InputSheet.AskAsync(this, "Змінити факт", "", all[index]) is { Length: > 0 } fact)
        {
            all[index] = fact.Trim();
            Library.SaveMemory(all);
            BuildMemory();
        }
    }

    async Task EditSkillAsync(Skill? skill)
    {
        if (SheetHost.For(this) is not { } sheets) return;
        var sheet = new SkillSheet(skill?.Name ?? "", skill?.Description ?? "", skill?.Body ?? "", skill == null ? "Нова навичка" : "Навичка");
        if (await sheets.Show(sheet, 620) is not true || sheet.SkillName.Length == 0) return;
        try { Library.SaveSkill(sheet.SkillName, sheet.SkillDescription, sheet.SkillBody, skill?.Folder); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            if (Vm is { } vm) vm.Error = "Не вдалося зберегти навичку: " + e.Message;
        }
        BuildMemory();
    }

    async Task DeleteSkillAsync(Skill skill)
    {
        if (!await ConfirmSheet.AskAsync(this, $"Видалити навичку «{skill.Name}»?", "Модель більше не застосовуватиме її.", "Видалити", destructive: true)) return;
        Library.DeleteSkill(skill);
        BuildMemory();
    }

    // ═════════════ Про програму ═════════════

    readonly TextBlock updateText = Kit.Text("", "Text.Secondary");
    Button? updateButton;
    UpdateInfo? update;

    void BuildAbout()
    {
        aboutSection.Children.Clear();
        aboutSection.Children.Add(Gap(Kit.Section("Open Forge", Tone.Accent, "Info")));
        var card = new StackPanel();
        updateButton = Kit.Button("Перевірити оновлення", "RefreshCw", click: () => _ = UpdateAsync());
        updateText.Text = "Нейромережі на твоєму ПК. Нові версії виходять на GitHub.";
        var info = new StackPanel { Margin = new Thickness(16, 12, 12, 12) };
        var head = new DockPanel();
        DockPanel.SetDock(updateButton, Dock.Right);
        head.Children.Add(updateButton);
        var titles = new StackPanel();
        titles.Children.Add(Kit.Text("Версія " + Setup.Version, "Text.Headline"));
        titles.Children.Add(updateText);
        head.Children.Add(titles);
        info.Children.Add(head);
        card.Children.Add(info);
        card.Children.Add(Kit.Divider());
        card.Children.Add(Kit.Row("Сайт і код", "dimonchikk.github.io/Open-Forge · github.com/Dimonchikk/Open-Forge", null,
            Kit.IconButton("Globe", "Сайт", () => Launcher.Open("https://dimonchikk.github.io/Open-Forge/")),
            Kit.IconButton("ExternalLink", "GitHub", () => Launcher.Open("https://github.com/Dimonchikk/Open-Forge"))));
        card.Children.Add(Kit.Divider());
        card.Children.Add(Kit.Row("Що нового", "Список змін кожної версії.", null,
            Kit.IconButton("ExternalLink", "Відкрити", () => Launcher.Open("https://github.com/Dimonchikk/Open-Forge/blob/v3-apple/CHANGES.md"))));
        card.Children.Add(Kit.Divider());
        card.Children.Add(Kit.Row("Журнал помилок", "Якщо щось пішло не так — тут подробиці для розробника.", null,
            Kit.IconButton("FolderOpen", "Відкрити папку", () => Launcher.Open(AppPaths.Logs))));
        aboutSection.Children.Add(Kit.Card(card));
    }

    async Task UpdateAsync()
    {
        if (updateButton == null) return;
        if (update != null)
        {
            // Друге натискання — завантажити й встановити.
            updateButton.IsEnabled = false;
            var progress = new Progress<double>(p => updateButton.Content = $"Завантажую… {p:0} %");
            try
            {
                await Updates.DownloadAndRunAsync(update, progress, CancellationToken.None);
                Application.Current.Shutdown();
            }
            catch (Exception e) when (e is System.IO.IOException or System.Net.Http.HttpRequestException or TaskCanceledException
                                          or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            {
                updateText.Text = "Не вдалося завантажити: " + e.Message + ". Можна завантажити вручну на GitHub.";
                updateButton.Content = "Відкрити GitHub";
                updateButton.IsEnabled = true;
                update = null;
                updateButton.Click += (_, _) => Launcher.Open(Updates.ReleasesPage);
            }
            return;
        }
        updateButton.IsEnabled = false;
        updateButton.Content = "Перевіряю…";
        var latest = await Updates.LatestAsync();
        updateButton.IsEnabled = true;
        if (latest == null)
        {
            updateText.Text = "Не вдалося зв'язатися з GitHub — перевір інтернет.";
            updateButton.Content = "Перевірити ще раз";
        }
        else if (Updates.IsNewer(latest.Version, Setup.Version) && latest.SetupUrl != null)
        {
            update = latest;
            updateText.Text = $"Вийшла версія {latest.Version}. Інсталятор оновить програму — моделі й чати залишаться.";
            updateButton.Content = $"Оновити до {latest.Version}";
            updateButton.Style = (Style)FindResource("Button.Primary");
        }
        else
        {
            updateText.Text = $"У тебе остання версія ({Setup.Version}).";
            updateButton.Content = "Перевірити оновлення";
        }
    }

    static FrameworkElement Gap(FrameworkElement header)
    {
        header.Margin = new Thickness(0, 24, 0, 8);
        return header;
    }

    // ═════════════ Сховище, видалення (з XAML) ═════════════

    async void OnMove(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || SheetHost.For(this) is not { } sheets) return;
        await sheets.Show(new StorageSheet(firstRun: false, vm), 560);
    }

    async void OnUninstall(object sender, RoutedEventArgs e) => await UninstallSheet.ShowAsync(this);

    async void OnAdopt(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || sender is not Button button) return;
        button.IsEnabled = false;
        button.Content = "Переношу…";
        // Файли моделей зайняті, поки Ollama працює (зокрема значок у треї, запущений ще з Windows) — зупиняємо завжди.
        bool restart = vm.OllamaRunning || System.Diagnostics.Process.GetProcessesByName("ollama app").Length > 0;
        var progress = new Progress<MoveProgress>(p => button.Content = $"Переношу… {p.Percent:0} %");
        try
        {
            await vm.StopOllamaCommand.ExecuteAsync(null);
            await Task.Run(OllamaService.Stop);
            await Task.Run(() => DataLocation.AdoptOllamaModelsAsync(progress, CancellationToken.None));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException)
        {
            vm.Error = "Не вдалося перенести моделі: " + ex.Message;
        }
        finally
        {
            button.IsEnabled = true;
            // Підпис кнопки знову береться з налаштувань (під час перенесення ми писали в нього відсотки).
            button.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding(nameof(ShellViewModel.OllamaAdoptLabel)));
            if (restart) _ = vm.StartOllamaCommand.ExecuteAsync(null);
            vm.RefreshStorage();
        }
    }
}
