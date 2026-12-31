// Open Forge — чат: розмова з локальною моделлю наживо, історія в папці даних, вкладення (фото й документи),
// пошук у «Знаннях», навички й пам'ять про користувача, гілки розмови, стискання довгої розмови.
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenForge.Core.Chat;
using OpenForge.Core.Knowledge;
using OpenForge.Core.Ollama;
using OpenForge.Core.Storage;

namespace OpenForge.App.Chat;

/// <summary>Вкладення, ще не надіслане: картинка (base64) або текст файлу.</summary>
/// <summary>Пункт перемикача «Думати»: ключ для Ollama і підпис.</summary>
public sealed record ThinkOption(string Key, string Label)
{
    public override string ToString() => Label;
}

public sealed record PendingAttachment(string Name, bool IsImage, string Data, BitmapImage? Thumb, int Chars);

public sealed partial class ChatViewModel : ObservableObject
{
    const int MaxImageBytes = 15 << 20;
    const int MaxFileChars = 120_000;

    Conversation? conversation;
    CancellationTokenSource? work;

    public ChatViewModel()
    {
        ChatStore.Changed += () => Application.Current?.Dispatcher.BeginInvoke(RefreshList);
        Messages.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(IsEmpty));
            for (int i = 0; i < Messages.Count; i++) Messages[i].IsLast = i == Messages.Count - 1;
        };
        Attachments.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasAttachments));
            SendCommand.NotifyCanExecuteChanged();
        };
        RefreshList();
    }

    /// <summary>Повідомлення для смуги внизу вікна (текст, чи це помилка).</summary>
    public event Action<string, bool>? Notify;

    /// <summary>Розбивка пам'яті розмови: інструкція, повідомлення, файли й знання.</summary>
    public event Action<int, int, int>? MemoryChanged;

    /// <summary>Чат хоче, щоб відкрили сторінку чату (наприклад, після відкриття з бічного меню).</summary>
    public event Action? ShowRequested;

    // ═════════════ Список чатів ═════════════

    public ObservableCollection<ChatSummary> Pinned { get; } = [];
    public ObservableCollection<ChatSummary> Recent { get; } = [];

    [ObservableProperty] string search = "";
    partial void OnSearchChanged(string value) => RefreshList();

    const int MaxRecent = 300;

    /// <summary>Підказка під списком, коли чатів більше, ніж показано.</summary>
    [ObservableProperty] string moreChatsText = "";

    public bool HasPinned => Pinned.Count > 0;
    public bool HasRecent => Recent.Count > 0;

    public void RefreshList()
    {
        var all = ChatStore.Search(Search);
        Sync(Pinned, all.Where(c => c.Pinned).ToList());
        SyncFolders(all.Where(c => !c.Pinned && c.Folder != null).ToList());
        var recent = all.Where(c => !c.Pinned && c.Folder == null).ToList();
        Sync(Recent, recent.Take(MaxRecent).ToList());
        MoreChatsText = recent.Count > MaxRecent
            ? $"Ще {recent.Count - MaxRecent} старіших чатів — знайди їх пошуком угорі."
            : "";
        OnPropertyChanged(nameof(HasPinned));
        OnPropertyChanged(nameof(HasRecent));
        OnPropertyChanged(nameof(CurrentId));
    }

    // ═════════════ Папки й мітки ═════════════

    /// <summary>Папки з чатами в бічному меню (розгорнуті запам'ятовуються, поки програма відкрита).</summary>
    public ObservableCollection<ChatFolder> Folders { get; } = [];

    public bool HasFolders => Folders.Count > 0;

    void SyncFolders(List<ChatSummary> chats)
    {
        var groups = chats.GroupBy(c => c.Folder!, StringComparer.CurrentCultureIgnoreCase)
                          .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase).ToList();
        for (int i = Folders.Count - 1; i >= 0; i--)
            if (!groups.Any(g => string.Equals(g.Key, Folders[i].Name, StringComparison.CurrentCultureIgnoreCase))) Folders.RemoveAt(i);
        for (int i = 0; i < groups.Count; i++)
        {
            var folder = Folders.FirstOrDefault(f => string.Equals(f.Name, groups[i].Key, StringComparison.CurrentCultureIgnoreCase));
            if (folder == null)
            {
                // Нова папка розгорнута, якщо в ній відкритий чат або щойно туди перенесли.
                folder = new ChatFolder(groups[i].Key) { IsExpanded = groups[i].Any(c => c.Id == conversation?.Id) || Search.Length > 0 };
                Folders.Insert(Math.Min(i, Folders.Count), folder);
            }
            else if (Folders.IndexOf(folder) != i) Folders.Move(Folders.IndexOf(folder), Math.Min(i, Folders.Count - 1));
            Sync(folder.Chats, groups[i].ToList());
            folder.Count = groups[i].Count();
            if (Search.Length > 0) folder.IsExpanded = true;
        }
        OnPropertyChanged(nameof(HasFolders));
    }

    public void SetFolder(string id, string? folder)
    {
        if (conversation?.Id == id)
        {
            conversation.Folder = string.IsNullOrWhiteSpace(folder) ? null : folder.Trim();
            ChatStore.Save(conversation, touch: false);
        }
        else ChatStore.SetFolder(id, folder);
        if (Folders.FirstOrDefault(f => string.Equals(f.Name, folder, StringComparison.CurrentCultureIgnoreCase)) is { } open) open.IsExpanded = true;
    }

    /// <summary>«Додати в проєкт» (як у Claude): інструкція й файли проєкту діятимуть у цьому чаті.</summary>
    public void SetProject(string id, string? project)
    {
        if (conversation?.Id == id)
        {
            conversation.Project = project;
            ChatStore.Save(conversation, touch: false);
            OnPropertyChanged(nameof(ProjectName));
        }
        else ChatStore.SetProject(id, project);
    }

    public void SetColor(string id, string? color)
    {
        if (conversation?.Id == id)
        {
            conversation.Color = color;
            ChatStore.Save(conversation, touch: false);
        }
        else ChatStore.SetColor(id, color);
    }

    /// <summary>Перейменувати папку (усі її чати переходять у нову назву).</summary>
    public void RenameFolder(string oldName, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return;
        foreach (var c in ChatStore.All().Where(c => string.Equals(c.Folder, oldName, StringComparison.CurrentCultureIgnoreCase)).ToList())
            SetFolder(c.Id, newName.Trim());
    }

    /// <summary>Прибрати папку: її чати повертаються в «Недавні» (не видаляються).</summary>
    public void RemoveFolder(string name)
    {
        foreach (var c in ChatStore.All().Where(c => string.Equals(c.Folder, name, StringComparison.CurrentCultureIgnoreCase)).ToList())
            SetFolder(c.Id, null);
    }

    static void Sync(ObservableCollection<ChatSummary> target, List<ChatSummary> items)
    {
        if (target.SequenceEqual(items)) return;
        target.Clear();
        foreach (var i in items) target.Add(i);
    }

    /// <summary>Відкритий чат (для підсвічування в бічному меню).</summary>
    public string? CurrentId
    {
        get => conversation?.Id;
        set
        {
            if (value == null || value == conversation?.Id) return;
            Open(value);
        }
    }

    public string Title => conversation?.Title ?? "Новий чат";

    /// <summary>Проєкт для нового чату, ще не збереженого (після «Новий чат у проєкті»).</summary>
    string? pendingProject;

    /// <summary>Назва проєкту відкритого чату (null — без проєкту).</summary>
    public string? ProjectName => ProjectStore.Get(conversation?.Project ?? pendingProject)?.Name;

    /// <summary>Новий чат усередині проєкту: інструкція й файли проєкту підуть у модель.</summary>
    public void NewChatInProject(string projectId)
    {
        NewChat();
        pendingProject = projectId;
        OnPropertyChanged(nameof(ProjectName));
    }

    [RelayCommand]
    public void NewChat()
    {
        if (Busy) Stop();
        Speech.Stop();
        pendingProject = null;
        conversation = null;
        Temporary = false;
        Messages.Clear();
        Input = "";
        Attachments.Clear();
        OnPropertyChanged(nameof(CurrentId));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ProjectName));
        UpdateMemory(0, 0);
        ShowRequested?.Invoke();
    }

    public void Open(string id)
    {
        if (Busy) Stop();
        Speech.Stop();
        if (ChatStore.Open(id) is not { } c)
        {
            Notify?.Invoke("Цей чат не вдалося відкрити — файл зник або пошкоджений.", true);
            RefreshList();
            return;
        }
        pendingProject = null;
        conversation = c;
        Messages.Clear();
        foreach (var m in c.Messages) Messages.Add(new MessageItem(m));
        if (c.Model != null && Models.Contains(c.Model)) Model = c.Model;
        OnPropertyChanged(nameof(CurrentId));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ProjectName));
        EstimateMemory();
        ShowRequested?.Invoke();
    }

    public void Delete(string id)
    {
        if (conversation?.Id == id) NewChat();
        ChatStore.Delete(id);
    }

    public void TogglePin(string id)
    {
        var c = conversation?.Id == id ? conversation : ChatStore.Open(id);
        if (c == null) return;
        c.Pinned = !c.Pinned;
        ChatStore.Save(c, touch: false);
    }

    public void Rename(string id, string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return;
        if (conversation?.Id == id)
        {
            conversation.Title = title.Trim();
            ChatStore.Save(conversation, touch: false);
            OnPropertyChanged(nameof(Title));
        }
        else ChatStore.Rename(id, title);
    }

    /// <summary>Відкрити чат за номером у списку (для палітри команд).</summary>
    public IReadOnlyList<ChatSummary> AllChats => ChatStore.All();

    // ═════════════ Моделі ═════════════

    public ObservableCollection<string> Models { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasModel))]
    string? model;

    public bool HasModel => !string.IsNullOrEmpty(Model);

    partial void OnModelChanged(string? value)
    {
        if (value == null) return;
        SettingsStore.Update(s => s.ChatModel = value);
        if (conversation != null && conversation.Model != value)
        {
            conversation.Model = value;
            if (conversation.Messages.Count > 0) ChatStore.Save(conversation, touch: false);
        }
        SendCommand.NotifyCanExecuteChanged();
        LoadPreset(value);
        _ = LoadAbilitiesAsync(value);
    }

    [ObservableProperty] bool modelSeesImages;
    /// <summary>Тимчасовий чат: вмикається привидом на новому чаті, нічого не зберігає.</summary>
    [ObservableProperty] bool temporary;

    [RelayCommand]
    void ToggleTemporary()
    {
        if (!IsEmpty) return;
        Temporary = !Temporary;
    }
    [ObservableProperty] bool modelThinks;

    async Task LoadAbilitiesAsync(string name)
    {
        var a = await OllamaChat.AbilitiesAsync(name);
        if (Model != name) return;
        ModelSeesImages = a.Vision;
        ModelThinks = a.Thinking;
        if (a.Thinking) FillThinkOptions(a.ThinkLevels);
        if (a.ContextLength > 0 && SettingsStore.Current.ContextSize > a.ContextLength)
            Notify?.Invoke($"Модель «{name}» пам'ятає до {a.ContextLength / 1024}K токенів — більше налаштувати не вийде.", false);
    }

    /// <summary>Оновити список встановлених моделей (після запуску Ollama чи завантаження моделі).</summary>
    public async Task RefreshModelsAsync()
    {
        var listTask = OllamaClient.ModelsAsync();
        var magnitudeTask = Magnitude.ModelsAsync();
        var list = await listTask;
        var magnitude = await magnitudeTask;
        if (list == null && magnitude == null) return;
        var names = (list ?? []).Where(m => !m.Name.Contains("embed", StringComparison.OrdinalIgnoreCase)).Select(m => m.Name).ToList();
        // Моделі Magnitude (другого рушія) — у тому ж списку, з префіксом «magnitude/».
        if (magnitude != null) names.AddRange(magnitude.Where(m => !m.Contains("embed", StringComparison.OrdinalIgnoreCase)));
        if (Models.SequenceEqual(names)) return;
        string? keep = Model ?? SettingsStore.Current.ChatModel;
        Models.Clear();
        foreach (var n in names) Models.Add(n);
        Model = keep != null && names.Contains(keep) ? keep : names.FirstOrDefault();
        OnPropertyChanged(nameof(NoModels));
    }

    public bool NoModels => Models.Count == 0;

    /// <summary>Відкрити каталог моделей (вікно переходить на сторінку «Моделі»).</summary>
    public event Action? OpenCatalogRequested;

    [RelayCommand]
    void OpenCatalog() => OpenCatalogRequested?.Invoke();

    // ═════════════ Повідомлення ═════════════

    public ObservableCollection<MessageItem> Messages { get; } = [];
    public bool IsEmpty => Messages.Count == 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    string input = "";

    public ObservableCollection<PendingAttachment> Attachments { get; } = [];
    public bool HasAttachments => Attachments.Count > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand), nameof(RegenerateCommand), nameof(CompactConversationCommand))]
    bool busy;

    /// <summary>Під час відповіді: «Модель читає розмову…» до першого слова.</summary>
    [ObservableProperty] string status = "";

    bool CanSend() => !Busy && HasModel && (!string.IsNullOrWhiteSpace(Input) || Attachments.Count > 0);

    [RelayCommand(CanExecute = nameof(CanSend))]
    async Task SendAsync()
    {
        string text = Input.Trim();
        var images = Attachments.Where(a => a.IsImage).ToList();
        if (images.Count > 0 && !ModelSeesImages)
        {
            Notify?.Invoke($"Модель «{Model}» не бачить картинок. Обери модель з позначкою «Бачить картинки» (наприклад, Gemma 3 чи Qwen 2.5 VL).", true);
            return;
        }

        conversation ??= new Conversation { Model = Model, Project = pendingProject, Temporary = Temporary };
        var user = new StoredMessage
        {
            Role = "user",
            Content = text,
            Images = images.Count > 0 ? images.Select(a => a.Data).ToList() : null,
            Files = Attachments.Where(a => !a.IsImage).Select(a => new AttachedFile { Name = a.Name, Text = a.Data, Chars = a.Chars }).ToList() is { Count: > 0 } f ? f : null,
        };
        if (conversation.Messages.Count == 0)
            conversation.Title = ChatStore.TitleFrom(text.Length > 0 ? text : Attachments.First().Name);
        conversation.Messages.Add(user);
        Messages.Add(new MessageItem(user));
        Input = "";
        Attachments.Clear();
        ChatStore.Save(conversation);
        OnPropertyChanged(nameof(CurrentId));
        OnPropertyChanged(nameof(Title));
        await AnswerAsync();
    }

    [RelayCommand]
    public void Stop() => work?.Cancel();

    async Task AnswerAsync()
    {
        if (conversation == null || Model == null) return;
        string model = Model;
        // Розмова, якій належить відповідь: поки модель пише, можна відкрити інший чат —
        // відповідь має потрапити саме сюди, а не в той, що відкритий у кінці.
        var conv = conversation;
        var stored = new StoredMessage { Role = "assistant", Model = model };
        var item = new MessageItem(stored) { Streaming = true };
        Messages.Add(item);
        Busy = true;
        Status = "Модель читає розмову…";
        work = new CancellationTokenSource();
        var ct = work.Token;

        var (turns, sources, instructionTokens, fileTokens) = BuildTurns(conv.Messages);
        foreach (var s in sources) item.Sources.Add(s);
        var options = new ChatOptions
        {
            ContextSize = SettingsStore.Current.ContextSize,
            Temperature = Preset(SettingsStore.Current.ModelPresets.GetValueOrDefault(model, "default")).Temperature
                          ?? SettingsStore.Current.Temperature,
            Think = await ThinkValueAsync(model),
        };

        var content = new StringBuilder();
        var thinking = new StringBuilder();
        var clock = Stopwatch.StartNew();
        double thinkStart = -1, thinkEnd = -1;
        bool dirty = false;
        var flush = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(70) };
        flush.Tick += (_, _) =>
        {
            if (!dirty) return;
            dirty = false;
            // Довгу відповідь перемальовуємо рідше — інакше стрічка гальмує.
            int length = content.Length + thinking.Length;
            flush.Interval = TimeSpan.FromMilliseconds(length < 3000 ? 70 : length < 10000 ? 200 : 450);
            item.Thinking = thinking.ToString();
            item.Text = Library.ExtractProposals(content.ToString()).Text;
            if (thinkStart >= 0) item.ThinkSeconds = (thinkEnd >= 0 ? thinkEnd : clock.Elapsed.TotalSeconds) - thinkStart;
        };
        flush.Start();

        int promptTokens = 0, answerTokens = 0;
        try
        {
            await foreach (var chunk in OllamaChat.StreamAsync(model, turns, options, null, ct))
            {
                if (!string.IsNullOrEmpty(chunk.Thinking))
                {
                    if (thinkStart < 0) thinkStart = clock.Elapsed.TotalSeconds;
                    thinking.Append(chunk.Thinking);
                    Status = "Модель думає…";
                }
                if (!string.IsNullOrEmpty(chunk.Content))
                {
                    if (thinkStart >= 0 && thinkEnd < 0) thinkEnd = clock.Elapsed.TotalSeconds;
                    content.Append(chunk.Content);
                    Status = "";
                }
                dirty = true;
                if (chunk.Looped)
                {
                    // Модель зациклилась — прибрати повтори й чесно сказати про це.
                    string cleaned = RepetitionGuard.TrimLoop(content.ToString());
                    content.Clear().Append(cleaned);
                    string cleanedThinking = RepetitionGuard.TrimLoop(thinking.ToString());
                    thinking.Clear().Append(cleanedThinking);
                    item.Error = "Модель почала повторювати одне й те саме — відповідь зупинено. Натисни «Відповісти ще раз» або обери сильнішу модель.";
                    item.Stats = $"{model} · зупинено через повтори";
                }
                if (chunk.Done && !chunk.Looped)
                {
                    promptTokens = chunk.PromptTokens;
                    answerTokens = chunk.AnswerTokens;
                    item.Stats = $"{model} · {chunk.TokensPerSecond:0} ток/с · {clock.Elapsed.TotalSeconds:0.0} с";
                    if (chunk.TokensPerSecond > 0)
                        SettingsStore.Update(s => s.MeasuredSpeed[model] = Math.Round(chunk.TokensPerSecond, 1));
                }
            }
        }
        catch (OperationCanceledException)
        {
            item.Stats = $"{model} · зупинено";
        }
        catch (FriendlyException e)
        {
            item.Error = e.Message;
        }
        catch (Exception e) when (e is IOException or System.Net.Http.HttpRequestException)
        {
            item.Error = "Зв'язок з Ollama обірвався: " + e.Message;
        }
        finally
        {
            flush.Stop();
            work.Dispose();
            work = null;
            Busy = false;
            Status = "";
        }

        var (clean, skill, memory) = Library.ExtractProposals(content.ToString());
        item.Thinking = thinking.ToString();
        item.Text = clean;
        if (thinkStart >= 0) item.ThinkSeconds = (thinkEnd >= 0 ? thinkEnd : clock.Elapsed.TotalSeconds) - thinkStart;
        item.Streaming = false;
        if (skill is { } s1) item.Proposals.Add(new Proposal(true, s1.Name, s1.Description, s1.Body));
        if (memory is { Length: > 0 } fact) item.Proposals.Add(new Proposal(false, fact, "", fact));

        // Чат видалили, поки модель писала, — відповідь нікуди не зберігаємо (інакше він «воскрес» би).
        bool deleted = !ChatStore.Exists(conv.Id);
        if ((clean.Length > 0 || thinking.Length > 0) && !deleted)
        {
            item.Commit();
            conv.Messages.Add(stored);
            ChatStore.Save(conv);
        }
        RegenerateCommand.NotifyCanExecuteChanged();
        CompactConversationCommand.NotifyCanExecuteChanged();
        if (clean.Length > 0 && !deleted && clock.Elapsed.TotalSeconds > 3)
            Services.Notifier.Done("Відповідь готова — " + conv.Title, clean);
        if (!ReferenceEquals(conv, conversation)) return;   // на екрані вже інший чат

        if (promptTokens > 0)
            UpdateMemory(instructionTokens, Math.Max(0, promptTokens - instructionTokens - fileTokens) + answerTokens, fileTokens);
        else EstimateMemory();
    }

    async Task<object?> ThinkValueAsync(string model)
    {
        string mode = SettingsStore.Current.ThinkMode;
        if (mode == "auto") return null;
        var a = await OllamaChat.AbilitiesAsync(model);
        if (!a.Thinking) return null;   // модель не міркує — нічого не надсилаємо (інакше Ollama відмовить)
        if (mode == "off") return false;
        if (a.ThinkLevels.Count > 0)
            return a.ThinkLevels.Contains(mode) ? mode
                : mode == "on" ? (a.ThinkLevels.Contains("medium") ? "medium" : a.ThinkLevels.First())
                : null;
        return true;   // «on» або рівень, якого ця модель не знає
    }

    /// <summary>Зібрати запит: інструкція (+ навички, пам'ять, уривки зі «Знань») і стільки історії, скільки влазить у пам'ять.</summary>
    (List<ChatTurn> Turns, List<string> Sources, int Instruction, int Files) BuildTurns(IReadOnlyList<StoredMessage> history)
    {
        var settings = SettingsStore.Current;
        var system = new StringBuilder(settings.SystemPrompt.Trim());
        system.Append(Library.SystemAddon(settings.SkillProposals));
        if (Model != null) system.Append(Preset(settings.ModelPresets.GetValueOrDefault(Model, "default")).Instruction);
        system.Append("\n\nСьогодні ").Append(DateTime.Now.ToString("d MMMM yyyy, dddd", new System.Globalization.CultureInfo("uk-UA"))).Append('.');
        // Проєкт (як у Claude): його інструкція й файли — у кожному чаті проєкту. Файлам — до ~40 % пам'яті моделі.
        if (ProjectStore.Get(conversation?.Project ?? pendingProject) is { } project)
            system.Append(ProjectStore.SystemText(project, (int)(settings.ContextSize * 0.4 * 3)));

        var sources = new List<string>();
        int fileTokens = 0;
        string lastUser = history.LastOrDefault(m => m.Role == "user")?.Content ?? "";
        if (settings.ExtraTools && settings.UseKnowledge && lastUser.Length > 0 && KnowledgeIndex.HasDocuments)
        {
            var hits = KnowledgeIndex.Search(lastUser, 4);
            if (hits.Count > 0)
            {
                var k = new StringBuilder("\n\nУривки з документів користувача. Якщо відповідаєш за ними — вкажи назву файлу в дужках. " +
                                          "Якщо уривки не стосуються питання — ігноруй їх.\n");
                for (int i = 0; i < hits.Count; i++)
                    k.Append($"\n[{i + 1}] «{hits[i].Name}»:\n{hits[i].Text}\n");
                system.Append(k);
                fileTokens += Tokens(k.ToString());
                sources.AddRange(hits.Select(h => h.File).Distinct(StringComparer.OrdinalIgnoreCase));
            }
        }

        var systemText = system.ToString();
        int instruction = Tokens(systemText) - fileTokens;
        int budget = (int)(settings.ContextSize * 0.8) - instruction - fileTokens;

        // Зі старих повідомлень беремо стільки, скільки влазить (останнє — завжди).
        var picked = new List<ChatTurn>();
        for (int i = history.Count - 1; i >= 0; i--)
        {
            var m = history[i];
            ChatTurn turn = m.Role switch
            {
                "summary" => new ChatTurn("system", "Короткий переказ попередньої частини розмови:\n" + m.Content),
                "user" => new ChatTurn("user", WithFiles(m)) { Images = m.Images },
                _ => new ChatTurn("assistant", m.Content),
            };
            int cost = Tokens(turn.Content) + (m.Images?.Count ?? 0) * 600;
            if (picked.Count > 0 && cost > budget) break;
            if (m.Files != null) fileTokens += m.Files.Sum(f => Tokens(f.Text));
            budget -= cost;
            picked.Insert(0, turn);
        }
        picked.Insert(0, new ChatTurn("system", systemText));
        return (picked, sources, instruction, fileTokens);
    }

    static string WithFiles(StoredMessage m)
    {
        if (m.Files is not { Count: > 0 }) return m.Content;
        var sb = new StringBuilder(m.Content);
        foreach (var f in m.Files)
            sb.Append("\n\n--- Файл «").Append(f.Name).Append("» ---\n").Append(f.Text).Append("\n--- кінець файлу ---");
        return sb.ToString();
    }

    /// <summary>Грубо: ≈ 3,5 символу на токен (для української — трохи менше, але як оцінка годиться).</summary>
    public static int Tokens(string? text) => string.IsNullOrEmpty(text) ? 0 : (int)Math.Ceiling(text.Length / 3.3);

    void EstimateMemory()
    {
        if (conversation == null || conversation.Messages.Count == 0)
        {
            UpdateMemory(0, 0);
            return;
        }
        var (turns, _, instruction, files) = BuildTurns(conversation.Messages);
        int messages = turns.Skip(1).Sum(t => Tokens(t.Content)) - files;
        UpdateMemory(instruction, Math.Max(0, messages), files);
    }

    void UpdateMemory(int instruction, int messages, int files = 0) => MemoryChanged?.Invoke(instruction, messages, files);

    // ═════════════ Дії з повідомленнями ═════════════

    bool CanRegenerate() => !Busy && Messages.LastOrDefault()?.IsAssistant == true;

    [RelayCommand(CanExecute = nameof(CanRegenerate))]
    async Task RegenerateAsync()
    {
        if (conversation == null || Messages.LastOrDefault() is not { IsAssistant: true } last) return;
        Messages.Remove(last);
        conversation.Messages.Remove(last.Stored);
        await AnswerAsync();
    }

    [RelayCommand]
    static void Copy(MessageItem item)
    {
        try { Clipboard.SetText(item.Text); }
        catch (System.Runtime.InteropServices.COMException) { /* буфер зайнятий іншою програмою */ }
    }

    /// <summary>Змінити своє повідомлення: текст повертається в поле вводу, а все після нього прибирається.</summary>
    [RelayCommand]
    void Edit(MessageItem item)
    {
        if (Busy || conversation == null || !item.IsUser) return;
        int index = Messages.IndexOf(item);
        if (index < 0) return;
        Input = item.Text;
        // Вкладені фото й файли повертаються в поле вводу разом з текстом.
        Attachments.Clear();
        foreach (string img in item.Stored.Images ?? [])
            Attachments.Add(new PendingAttachment($"Фото {Attachments.Count + 1}.png", true, img, MessageItem.Thumbnail(img), 0));
        foreach (var f in item.Stored.Files ?? [])
            Attachments.Add(new PendingAttachment(f.Name, false, f.Text, null, f.Chars));
        while (Messages.Count > index) Messages.RemoveAt(Messages.Count - 1);
        conversation.Messages.RemoveRange(index, conversation.Messages.Count - index);
        if (conversation.Messages.Count > 0) ChatStore.Save(conversation);
        else ChatStore.Delete(conversation.Id);
        EstimateMemory();
    }

    /// <summary>Видалити повідомлення. Своє — разом із відповіддю моделі на нього.</summary>
    [RelayCommand]
    void DeleteMessage(MessageItem item)
    {
        if (Busy || conversation == null) return;
        int index = Messages.IndexOf(item);
        if (index < 0) return;
        int count = item.IsUser && index + 1 < Messages.Count && Messages[index + 1].IsAssistant ? 2 : 1;
        for (int i = 0; i < count; i++)
        {
            conversation.Messages.Remove(Messages[index].Stored);
            Messages.RemoveAt(index);
        }
        if (conversation.Messages.Count > 0) ChatStore.Save(conversation, touch: false);
        else
        {
            ChatStore.Delete(conversation.Id);
            conversation = null;
            OnPropertyChanged(nameof(CurrentId));
            OnPropertyChanged(nameof(Title));
        }
        RegenerateCommand.NotifyCanExecuteChanged();
        EstimateMemory();
    }

    /// <summary>Гілка: новий чат з усім до цього повідомлення включно — можна спробувати інший напрям, не втрачаючи цей.</summary>
    [RelayCommand]
    void Branch(MessageItem item)
    {
        if (Busy || conversation == null) return;
        int index = Messages.IndexOf(item);
        if (index < 0) return;
        var branch = ChatStore.Branch(conversation, Math.Min(index, conversation.Messages.Count - 1));
        Open(branch.Id);
        Notify?.Invoke("Створено гілку розмови — попередній чат залишився як був.", false);
    }

    [RelayCommand]
    void ToggleThinking(MessageItem item) => item.ThinkingOpen = !item.ThinkingOpen;

    // ═════════════ Навички й пам'ять ═════════════

    [RelayCommand]
    void AcceptProposal(Proposal p)
    {
        try
        {
            if (p.IsSkill)
            {
                Library.SaveSkill(p.Title, p.Description, p.Body);
                p.Outcome = "Навичку збережено — модель використовуватиме її в усіх чатах.";
            }
            else
            {
                Library.Remember(p.Body);
                p.Outcome = "Запам'ятала. Змінити чи видалити — «Налаштування» → «Пам'ять і навички».";
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Notify?.Invoke("Не вдалося зберегти: " + e.Message, true);
        }
    }

    [RelayCommand]
    static void RejectProposal(Proposal p) => p.Outcome = "Не зберігаю.";

    // ═════════════ Вкладення ═════════════

    public void AddFiles(IEnumerable<string> paths)
    {
        foreach (string path in paths)
        {
            try
            {
                if (Directory.Exists(path)) continue;
                var info = new FileInfo(path);
                if (TextExtractor.IsImage(path))
                {
                    if (info.Length > MaxImageBytes)
                    {
                        Notify?.Invoke($"«{info.Name}» завелике (понад 15 МБ).", true);
                        continue;
                    }
                    string data = Convert.ToBase64String(File.ReadAllBytes(path));
                    Attachments.Add(new PendingAttachment(info.Name, true, data, MessageItem.Thumbnail(data), 0));
                }
                else if (TextExtractor.CanRead(path))
                {
                    string? text = TextExtractor.Read(path, MaxFileChars);
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        Notify?.Invoke($"З «{info.Name}» не вдалося взяти текст (можливо, це скан без тексту).", true);
                        continue;
                    }
                    Attachments.Add(new PendingAttachment(info.Name, false, text, null, text.Length));
                }
                else Notify?.Invoke($"«{info.Name}»: такий формат поки не підтримується. Можна текст, код, Word, PDF і картинки.", true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Notify?.Invoke("Не вдалося прочитати файл: " + e.Message, true);
            }
        }
    }

    /// <summary>Картинка з буфера обміну (Ctrl+V).</summary>
    public void AddImage(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        string data = Convert.ToBase64String(ms.ToArray());
        Attachments.Add(new PendingAttachment($"Знімок {Attachments.Count + 1}.png", true, data, MessageItem.Thumbnail(data), 0));
    }

    [RelayCommand]
    void RemoveAttachment(PendingAttachment a) => Attachments.Remove(a);

    [RelayCommand]
    void Attach()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Вкласти файли або фото",
            Multiselect = true,
            Filter = "Підтримувані|*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.txt;*.md;*.pdf;*.docx;*.csv;*.json;*.xml;*.html;*.cs;*.py;*.js;*.ts;*.java;*.cpp;*.c;*.h;*.go;*.rs;*.sql;*.yaml;*.yml;*.log|Усі файли|*.*",
        };
        if (dialog.ShowDialog() == true) AddFiles(dialog.FileNames);
    }

    // ═════════════ Стискання розмови ═════════════

    bool CanCompact() => !Busy && conversation != null && conversation.Messages.Count > 4;

    /// <summary>Модель коротко переказує старі повідомлення; вони замінюються одним переказом, останні 4 — без змін.</summary>
    [RelayCommand(CanExecute = nameof(CanCompact))]
    public async Task CompactConversationAsync()
    {
        if (conversation == null || Model == null) return;
        if (conversation.Messages.Count <= 4)
        {
            Notify?.Invoke("Розмова ще коротка — стискати нічого. Останні 4 повідомлення завжди лишаються як є.", false);
            return;
        }
        var old = conversation.Messages.Take(conversation.Messages.Count - 4).ToList();
        var transcript = new StringBuilder();
        foreach (var m in old)
            transcript.Append(m.Role switch { "user" => "Користувач", "summary" => "Попередній переказ", _ => "Асистент" })
                .Append(": ").Append(WithFiles(m)).Append("\n\n");

        var conv = conversation;
        Busy = true;
        Status = "Стискаю розмову…";
        work = new CancellationTokenSource();
        var ct = work.Token;
        try
        {
            string summary = await OllamaChat.CompleteAsync(Model,
            [
                new ChatTurn("system", "Ти стискаєш розмову, щоб звільнити пам'ять. Перекажи її стисло, але збережи все важливе: " +
                                       "факти, рішення, імена, числа, код (коротко), домовленості й відкриті питання. Пиши українською, списком."),
                new ChatTurn("user", transcript.ToString()),
            ], new ChatOptions { ContextSize = SettingsStore.Current.ContextSize, Temperature = 0.2 }, ct);
            if (summary.Length == 0) throw new FriendlyException("Модель повернула порожній переказ.");
            if (!ReferenceEquals(conv, conversation)) return;   // поки стискали, відкрили інший чат

            conversation.Messages.RemoveRange(0, old.Count);
            conversation.Messages.Insert(0, new StoredMessage { Role = "summary", Content = summary, Model = Model });
            ChatStore.Save(conversation);
            Messages.Clear();
            foreach (var m in conversation.Messages) Messages.Add(new MessageItem(m));
            EstimateMemory();
            Notify?.Invoke($"Розмову стиснуто: {old.Count} повідомлень замінено коротким переказом.", false);
        }
        catch (FriendlyException e)
        {
            Notify?.Invoke("Не вдалося стиснути: " + e.Message, true);
        }
        catch (OperationCanceledException)
        {
            Notify?.Invoke("Стискання зупинено — розмова лишилась як була.", false);
        }
        catch (Exception e) when (e is IOException or System.Net.Http.HttpRequestException)
        {
            Notify?.Invoke("Не вдалося стиснути: зв'язок з Ollama обірвався.", true);
        }
        finally
        {
            work?.Dispose();
            work = null;
            Busy = false;
            Status = "";
        }
    }

    // ═════════════ Набори налаштувань для моделі ═════════════

    public static IReadOnlyList<ThinkOption> PresetOptions { get; } =
    [
        new("default", "Звичайний"),
        new("precise", "Точний"),
        new("creative", "Творчий"),
        new("code", "Код"),
    ];

    /// <summary>Набір для поточної моделі: запам'ятовується окремо для кожної.</summary>
    [ObservableProperty] ThinkOption? presetChoice;

    /// <summary>Назва стилю біля кнопки «Стиль» (для звичайного — порожньо, як у Claude).</summary>
    public string StyleLabel => PresetChoice is { Key: not "default" } p ? p.Label : "";

    partial void OnPresetChoiceChanged(ThinkOption? value)
    {
        OnPropertyChanged(nameof(StyleLabel));
        if (value == null || Model == null || fillingPreset) return;
        string model = Model;
        SettingsStore.Update(s =>
        {
            if (value.Key == "default") s.ModelPresets.Remove(model);
            else s.ModelPresets[model] = value.Key;
        });
    }

    bool fillingPreset;

    void LoadPreset(string model)
    {
        fillingPreset = true;
        string key = SettingsStore.Current.ModelPresets.GetValueOrDefault(model, "default");
        PresetChoice = PresetOptions.FirstOrDefault(p => p.Key == key) ?? PresetOptions[0];
        fillingPreset = false;
    }

    /// <summary>Температура й доповнення до інструкції для набору.</summary>
    static (double? Temperature, string Instruction) Preset(string key) => key switch
    {
        "precise" => (0.2, "\n\nВідповідай точно й по суті. Не вигадуй фактів; якщо не впевнений — так і скажи."),
        "creative" => (1.0, "\n\nБудь творчим: пропонуй кілька незвичних ідей і варіантів, пиши живо."),
        "code" => (0.15, "\n\nТи досвідчений програміст. Давай повний робочий код без пропусків і «...», " +
                         "коротко пояснюй рішення й попереджай про можливі помилки."),
        _ => (null, ""),
    };

    // ═════════════ «Думати» ═════════════

    /// <summary>Варіанти перемикача «Думати» для поточної моделі (у GPT-OSS — рівні).</summary>
    public ObservableCollection<ThinkOption> ThinkOptions { get; } = [];

    [ObservableProperty] ThinkOption? thinkChoice;

    partial void OnThinkChoiceChanged(ThinkOption? value)
    {
        if (value != null && !fillingThink) SettingsStore.Update(s => s.ThinkMode = value.Key);
    }

    bool fillingThink;

    void FillThinkOptions(IReadOnlyCollection<string> levels)
    {
        fillingThink = true;
        try
        {
            ThinkOptions.Clear();
            ThinkOptions.Add(new ThinkOption("off", "Не думати"));
            ThinkOptions.Add(new ThinkOption("auto", "Думати: авто"));
            if (levels.Count > 0)
                foreach (string l in levels)
                    ThinkOptions.Add(new ThinkOption(l, l switch { "low" => "Думати: мало", "medium" => "Думати: середньо", "high" => "Думати: довго", _ => "Думати: " + l }));
            else ThinkOptions.Add(new ThinkOption("on", "Думати"));
            string mode = SettingsStore.Current.ThinkMode;
            ThinkChoice = ThinkOptions.FirstOrDefault(o => o.Key == mode)
                          ?? (mode is "low" or "medium" or "high" ? ThinkOptions.FirstOrDefault(o => o.Key == "on") : null)
                          ?? ThinkOptions[1];
        }
        finally { fillingThink = false; }
    }

    // ═════════════ «Слухати» ═════════════

    [ObservableProperty] MessageItem? speaking;

    [RelayCommand]
    void Speak(MessageItem item)
    {
        bool same = ReferenceEquals(Speaking, item);
        Speech.Stop();
        Speaking = null;
        if (same || string.IsNullOrWhiteSpace(item.Text)) return;
        Speaking = item;
        item.IsSpeaking = true;
        Speech.Say(item.Text, () => Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            item.IsSpeaking = false;
            if (ReferenceEquals(Speaking, item)) Speaking = null;
        }), error => Notify?.Invoke(error, true));
    }

    partial void OnSpeakingChanged(MessageItem? oldValue, MessageItem? newValue)
    {
        if (oldValue != null) oldValue.IsSpeaking = false;
    }

    /// <summary>Вставити шаблон промту в поле вводу (зі значеннями змінних).</summary>
    public void InsertPrompt(string text) => Input = string.IsNullOrWhiteSpace(Input) ? text : Input.TrimEnd() + "\n\n" + text;
}

/// <summary>Папка чатів у бічному меню.</summary>
public sealed partial class ChatFolder(string name) : ObservableObject
{
    public string Name { get; } = name;
    public ObservableCollection<ChatSummary> Chats { get; } = [];

    [ObservableProperty] bool isExpanded;
    [ObservableProperty] int count;

    [RelayCommand] void Toggle() => IsExpanded = !IsExpanded;
}
