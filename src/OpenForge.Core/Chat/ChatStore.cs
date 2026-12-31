// Open Forge — історія чатів: кожен чат — окремий файл JSON у папці даних (…\chats\<id>.json).
// Формат сумісний зі старими версіями (title, updated, messages: role/content/model/images/files/think_sec),
// тож чати з Open Forge 2.x переносяться простим копіюванням. Нічого не йде в інтернет.
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenForge.Core.Storage;

namespace OpenForge.Core.Chat;

/// <summary>Вкладений текстовий файл (вміст іде в модель разом із повідомленням).</summary>
public sealed class AttachedFile
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("chars")] public int Chars { get; set; }
}

/// <summary>Збережене повідомлення.</summary>
public sealed class StoredMessage
{
    /// <summary>user, assistant або summary (переказ стиснутої частини розмови).</summary>
    [JsonPropertyName("role")] public string Role { get; set; } = "user";
    [JsonPropertyName("content")] public string Content { get; set; } = "";
    [JsonPropertyName("thinking")] public string? Thinking { get; set; }
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("stats")] public string? Stats { get; set; }
    [JsonPropertyName("images")] public List<string>? Images { get; set; }
    [JsonPropertyName("files")] public List<AttachedFile>? Files { get; set; }
    [JsonPropertyName("think_sec")] public double ThinkSec { get; set; }
    [JsonPropertyName("time")] public DateTime Time { get; set; } = DateTime.Now;
}

/// <summary>Чат цілком.</summary>
public sealed class Conversation
{
    [JsonIgnore] public string Id { get; set; } = ChatStore.NewId();
    /// <summary>Тимчасовий чат (привид, як у Claude): не зберігається на диск і не з'являється в історії.</summary>
    [JsonIgnore] public bool Temporary { get; set; }
    [JsonPropertyName("title")] public string Title { get; set; } = "Новий чат";
    [JsonPropertyName("updated")] public DateTime Updated { get; set; } = DateTime.Now;
    [JsonPropertyName("model")] public string? Model { get; set; }
    [JsonPropertyName("pinned")] public bool Pinned { get; set; }

    /// <summary>Папка чату в бічному меню (null — без папки).</summary>
    [JsonPropertyName("folder")] public string? Folder { get; set; }

    /// <summary>Кольорова мітка: Accent, Success, Warning, Danger, Purple, Teal (null — без мітки).</summary>
    [JsonPropertyName("color")] public string? Color { get; set; }

    /// <summary>Проєкт, до якого належить чат (null — без проєкту). Інструкції й файли проєкту йдуть у модель.</summary>
    [JsonPropertyName("project")] public string? Project { get; set; }

    /// <summary>Чат, від якого цей відгалужено (гілка розмови).</summary>
    [JsonPropertyName("branch_of")] public string? BranchOf { get; set; }
    [JsonPropertyName("messages")] public List<StoredMessage> Messages { get; set; } = [];
}

/// <summary>Рядок списку чатів (без повідомлень).</summary>
public sealed record ChatSummary(string Id, string Title, DateTime Updated, bool Pinned, string SearchText,
                                 string? Folder = null, string? Color = null, string? Project = null)
{
    public bool HasColor => Color != null;
}

public static class ChatStore
{
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    static readonly object Sync = new();
    static Dictionary<string, ChatSummary>? cache;
    static string? cacheDir;

    static string Dir => AppPaths.Chats;
    static string FileOf(string id) => Path.Combine(Dir, id + ".json");

    /// <summary>Змінився список (збереження, видалення) — бічне меню оновлюється.</summary>
    public static event Action? Changed;

    public static string NewId() => DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);

    /// <summary>Назва з першого повідомлення: один рядок, до 60 символів.</summary>
    public static string TitleFrom(string text)
    {
        string t = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (t.Length > 60) t = t[..57].TrimEnd() + "…";
        return t.Length > 0 ? t : "Новий чат";
    }

    /// <summary>Усі чати: спершу закріплені, далі найновіші.</summary>
    public static List<ChatSummary> All()
    {
        lock (Sync)
        {
            if (cache == null || cacheDir != Dir) Load();
            return cache!.Values.OrderByDescending(c => c.Pinned).ThenByDescending(c => c.Updated).ToList();
        }
    }

    /// <summary>Чати, у назві чи тексті яких є запит.</summary>
    public static List<ChatSummary> Search(string? query)
    {
        query = query?.Trim();
        if (string.IsNullOrEmpty(query)) return All();
        return All().Where(c => c.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
                                c.SearchText.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
    }

    static void Load()
    {
        cacheDir = Dir;
        cache = new Dictionary<string, ChatSummary>(StringComparer.OrdinalIgnoreCase);
        ImportLegacy();
        foreach (string file in Directory.EnumerateFiles(Dir, "*.json"))
            if (Read(file) is { } c)
                cache[c.Id] = Summary(c);
    }

    /// <summary>Чати Open Forge 2.x (%APPDATA%\OpenForge\chats) копіюємо один раз.</summary>
    static void ImportLegacy()
    {
        string old = Path.Combine(AppPaths.Legacy, "chats");
        string mark = Path.Combine(Dir, ".imported");
        if (!Directory.Exists(old) || File.Exists(mark)) return;
        try
        {
            foreach (string file in Directory.EnumerateFiles(old, "*.json"))
            {
                string target = Path.Combine(Dir, Path.GetFileName(file));
                if (!File.Exists(target)) File.Copy(file, target);
            }
            File.WriteAllText(mark, DateTime.Now.ToString("o", CultureInfo.InvariantCulture));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Не вдалося — спробуємо наступного запуску.
        }
    }

    static Conversation? Read(string file)
    {
        try
        {
            var c = JsonSerializer.Deserialize<Conversation>(File.ReadAllText(file, Encoding.UTF8), Json);
            if (c == null) return null;
            c.Id = Path.GetFileNameWithoutExtension(file);
            c.Messages ??= [];
            return c;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    static ChatSummary Summary(Conversation c)
    {
        var sb = new StringBuilder();
        foreach (var m in c.Messages)
        {
            if (sb.Length > 20000) break;
            sb.Append(m.Content).Append('\n');
        }
        return new ChatSummary(c.Id, c.Title, c.Updated, c.Pinned, sb.ToString(), c.Folder, c.Color, c.Project);
    }

    /// <summary>Чи є такий чат на диску (його могли видалити, поки модель відповідала).</summary>
    public static bool Exists(string id) => File.Exists(FileOf(id));

    public static Conversation? Open(string id) => File.Exists(FileOf(id)) ? Read(FileOf(id)) : null;

    /// <summary>Зберегти (атомарно). Порожній чат не зберігається.</summary>
    public static void Save(Conversation c, bool touch = true)
    {
        if (c.Messages.Count == 0 || c.Temporary) return;
        if (touch) c.Updated = DateTime.Now;
        string path = FileOf(c.Id), tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(c, Json), new UTF8Encoding(false));
        File.Move(tmp, path, true);
        lock (Sync)
            if (cache != null && cacheDir == Dir) cache[c.Id] = Summary(c);
        Changed?.Invoke();
    }

    public static void Delete(string id)
    {
        try { File.Delete(FileOf(id)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        lock (Sync) cache?.Remove(id);
        Changed?.Invoke();
    }

    public static void SetPinned(string id, bool pinned)
    {
        if (Open(id) is not { } c) return;
        c.Pinned = pinned;
        Save(c, touch: false);
    }

    public static void SetFolder(string id, string? folder)
    {
        if (Open(id) is not { } c) return;
        c.Folder = string.IsNullOrWhiteSpace(folder) ? null : folder.Trim();
        Save(c, touch: false);
    }

    /// <summary>Перенести чат у проєкт (null — вийняти з проєкту).</summary>
    public static void SetProject(string id, string? project)
    {
        if (Open(id) is not { } c) return;
        c.Project = string.IsNullOrWhiteSpace(project) ? null : project;
        Save(c, touch: false);
    }

    public static void SetColor(string id, string? color)
    {
        if (Open(id) is not { } c) return;
        c.Color = string.IsNullOrWhiteSpace(color) ? null : color;
        Save(c, touch: false);
    }

    /// <summary>Назви всіх папок, у яких є чати.</summary>
    public static List<string> Folders() =>
        All().Where(c => c.Folder != null).Select(c => c.Folder!).Distinct(StringComparer.CurrentCultureIgnoreCase)
             .OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToList();

    public static void Rename(string id, string title)
    {
        if (Open(id) is not { } c || string.IsNullOrWhiteSpace(title)) return;
        c.Title = title.Trim();
        Save(c, touch: false);
    }

    /// <summary>Гілка: новий чат з повідомленнями до вказаного (включно). Оригінал не змінюється.</summary>
    public static Conversation Branch(Conversation source, int lastIndex)
    {
        var copy = JsonSerializer.Deserialize<List<StoredMessage>>(JsonSerializer.Serialize(source.Messages.Take(lastIndex + 1).ToList(), Json), Json) ?? [];
        var branch = new Conversation
        {
            Title = "↳ " + source.Title.TrimStart('↳', ' '),
            Model = source.Model,
            BranchOf = source.Id,
            Project = source.Project,   // гілка лишається в тому ж проєкті
            Messages = copy,
        };
        Save(branch);
        return branch;
    }

    /// <summary>Скинути кеш (після перенесення папки даних).</summary>
    public static void Reset()
    {
        lock (Sync) cache = null;
        Changed?.Invoke();
    }
}
