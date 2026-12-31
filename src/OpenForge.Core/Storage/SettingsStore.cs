// Open Forge — налаштування програми у %LOCALAPPDATA%\OpenForge\settings.json.
// Зберігаються атомарно (через тимчасовий файл), тож обрив живлення не зіпсує файл.
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenForge.Core.Storage;

/// <summary>Тема інтерфейсу: за Windows, завжди світла або завжди темна.</summary>
public enum ThemeMode { Auto, Light, Dark }

public sealed class AppSettings
{
    public ThemeMode Theme { get; set; } = ThemeMode.Auto;

    /// <summary>Як звертатися до користувача (привітання, профіль). Порожньо — ім'я користувача Windows.</summary>
    public string? DisplayName { get; set; }

    /// <summary>Ширина бічного меню (px) і чи воно згорнуте.</summary>
    public double SidebarWidth { get; set; } = 260;
    public bool SidebarCollapsed { get; set; }

    /// <summary>Чи згорнуто групу «Закріплені» в бічному меню.</summary>
    public bool PinnedCollapsed { get; set; }
    public bool RecentCollapsed { get; set; }

    /// <summary>Показувати додаткові інструменти: Знання, Порівняння, Пристрої. Без них лишаються «Чат», «Код» і моделі.</summary>
    public bool ExtraTools { get; set; }

    /// <summary>Положення й розмір головного вікна (0 — за замовчуванням).</summary>
    public double WindowLeft { get; set; }
    public double WindowTop { get; set; }
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    /// <summary>Справжня швидкість моделей на цьому ПК (токенів/с) з тесту швидкості — уточнює шкалу «Твій ПК».</summary>
    public Dictionary<string, double> MeasuredSpeed { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // ── Чат ──

    /// <summary>Модель для нових чатів (остання обрана).</summary>
    public string? ChatModel { get; set; }

    /// <summary>Модель для агента в режимі «Код».</summary>
    public string? AgentModel { get; set; }

    /// <summary>Інструкція для моделі (system prompt).</summary>
    public string SystemPrompt { get; set; } =
        "Ти — корисний помічник. Відповідай українською, якщо тебе не просять іншою мовою. " +
        "Пиши по суті, структуровано, код — у блоках ```мова.";

    /// <summary>Пам'ять розмови (вікно контексту) в токенах.</summary>
    public int ContextSize { get; set; } = 8192;

    /// <summary>Творчість відповіді (temperature): 0 — точно, 1 — вигадливо.</summary>
    public double Temperature { get; set; } = 0.7;

    /// <summary>Міркування: auto, on, off, low, medium, high.</summary>
    public string ThinkMode { get; set; } = "auto";

    /// <summary>Набір налаштувань для кожної моделі: default, precise, creative, code.</summary>
    public Dictionary<string, string> ModelPresets { get; set; } = [];

    /// <summary>Папка, куди Open Forge встановив Ollama (null — у папці даних поруч з моделями).</summary>
    public string? OllamaDir { get; set; }

    /// <summary>Показувати моделі Magnitude (другого рушія) поруч з моделями Ollama.</summary>
    public bool UseMagnitude { get; set; } = true;

    /// <summary>Сповіщення Windows, коли відповідь чи робота агента готова, а вікно згорнуте.</summary>
    public bool Notifications { get; set; } = true;

    /// <summary>Коли востаннє перевіряли оновлення програми.</summary>
    public DateTime LastUpdateCheck { get; set; }

    /// <summary>Модель може пропонувати навички й факти про користувача.</summary>
    public bool SkillProposals { get; set; } = true;

    /// <summary>Вимкнені навички (назви їхніх папок).</summary>
    public List<string> DisabledSkills { get; set; } = [];

    /// <summary>Папки, підключені до «Знань».</summary>
    public List<string> KnowledgeFolders { get; set; } = [];

    /// <summary>Шукати в «Знаннях» під час чату.</summary>
    public bool UseKnowledge { get; set; } = true;

    /// <summary>Останні папки проєктів агента.</summary>
    public List<string> RecentProjects { get; set; } = [];

    /// <summary>Агент може запускати команди без підтвердження (лише безпечні: читання, збірка, тести).</summary>
    public bool AgentAutoRun { get; set; }

    /// <summary>Значення, яких ця версія не знає (з новіших версій), — не губимо їх при збереженні.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

public static class SettingsStore
{
    static readonly object Sync = new();
    static AppSettings? current;

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Поточні налаштування (читаються з диска при першому зверненні).</summary>
    public static AppSettings Current
    {
        get
        {
            lock (Sync)
                return current ??= Load();
        }
    }

    /// <summary>Після видалення програми нічого не записуємо.</summary>
    public static bool Frozen { get; set; }

    static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.Settings))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.Settings), Json) ?? new AppSettings();
        }
        catch (Exception)
        {
            // Пошкоджений файл не має ламати запуск: зберігаємо копію й починаємо з чистих налаштувань.
            try { File.Copy(AppPaths.Settings, AppPaths.Settings + ".broken", true); } catch (IOException) { }
        }
        return new AppSettings();
    }

    /// <summary>Записати налаштування на диск.</summary>
    public static void Save()
    {
        if (Frozen) return;
        lock (Sync)
        {
            if (current == null) return;
            Directory.CreateDirectory(AppPaths.Data);
            string tmp = AppPaths.Settings + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(current, Json));
            File.Move(tmp, AppPaths.Settings, true);
        }
    }

    /// <summary>Змінити налаштування й одразу зберегти.</summary>
    public static void Update(Action<AppSettings> change)
    {
        change(Current);
        Save();
    }
}
