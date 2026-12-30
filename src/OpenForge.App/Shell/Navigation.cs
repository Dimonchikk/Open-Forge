// Open Forge — розділи програми й два режими, як у Claude: «Чат» (розмови) і «Код» (агент з папкою проєкту).
// Моделі, Пристрої й Налаштування — спільні для обох режимів.
namespace OpenForge.App.Shell;

public enum AppMode { Chat, Code }

public enum Page
{
    Chat,
    Chats,
    Projects,
    Artifacts,
    Code,
    Compare,
    Prompts,
    Knowledge,
    Models,
    Devices,
    Settings,
}

/// <summary>Опис розділу: назва на панелі інструментів, іконка, гаряча клавіша й підказка для порожнього стану.</summary>
public sealed record PageInfo(Page Page, string Title, string Icon, string Tone, string EmptyTitle, string EmptyText, string? Action);

public static class Pages
{
    /// <summary>Додаткові інструменти: сховані з меню, щоб лишалися тільки «Чат», «Код» і моделі (AppSettings.ExtraTools повертає їх).</summary>
    public static readonly IReadOnlySet<Page> Extra = new HashSet<Page> { Page.Knowledge, Page.Compare, Page.Devices, Page.Prompts };

    public static readonly IReadOnlyDictionary<Page, PageInfo> All = new Dictionary<Page, PageInfo>
    {
        [Page.Chat] = new(Page.Chat, "Чат", "MessageSquare", "Accent",
            "Про що поговоримо?", "Пиши питання, вставляй фото чи файли — модель працює на твоєму ПК, без інтернету.", "Новий чат"),
        [Page.Chats] = new(Page.Chats, "Пошук у чатах", "Search", "Accent",
            "Чати", "Уся історія розмов з пошуком.", "Новий чат"),
        [Page.Artifacts] = new(Page.Artifacts, "Артефакти", "Shapes", "Accent",
            "Артефакти", "Сторінки, картинки й код з відповідей моделі.", null),
        [Page.Projects] = new(Page.Projects, "Проєкти", "FolderOpen", "Accent",
            "Проєкти", "Чати зі спільною інструкцією й файлами.", "Новий проєкт"),
        [Page.Code] = new(Page.Code, "Код", "SquareTerminal", "Teal",
            "Обери папку проєкту", "Агент читатиме й створюватиме файли в ній, запускатиме команди й перевірятиме результат — як людина.", "Обрати папку"),
        [Page.Compare] = new(Page.Compare, "Порівняння", "Columns3", "Purple",
            "Одне питання — кілька моделей", "Обери до трьох моделей і побач їхні відповіді поруч разом зі швидкістю кожної.", "Обрати моделі"),
        [Page.Prompts] = new(Page.Prompts, "Шаблони", "Library", "Warning",
            "Бібліотека промтів", "Збережені шаблони зі змінними на кшталт {мова} і {текст}. Викликаються «/» у полі вводу.", "Новий шаблон"),
        [Page.Knowledge] = new(Page.Knowledge, "Знання", "BookOpen", "Success",
            "Відповіді з твоїх документів", "Підключи папку з PDF, Word і нотатками — модель шукатиме в них і показуватиме джерела.", "Підключити папку"),
        [Page.Models] = new(Page.Models, "Моделі", "Package", "Accent",
            "Каталог моделей", "Понад 130 моделей з описом українською й оцінкою, чи потягне їх твій ПК.", null),
        [Page.Devices] = new(Page.Devices, "Пристрої", "Usb", "Neutral",
            "Підключи пристрій", "Телефони Android та iPhone, плати ESP32, Arduino, Raspberry Pi Pico та інші з'являться тут самі.", null),
        [Page.Settings] = new(Page.Settings, "Налаштування", "Settings", "Neutral",
            "Налаштування", "Інструкція для моделі, пам'ять розмови, твій ПК, оновлення.", null),
    };
}
