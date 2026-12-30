// Open Forge — сесії агента «Код», як у Claude Code: у кожної сесії своя папка проєкту, стрічка кроків,
// тексти моделі, скріншоти (PNG поруч) і коротка пам'ять розмови для «продовжуй». В одній папці може бути
// кілька сесій. Кожна сесія — файл «agent\<id>.json» у папці даних.
// Сесії старих версій (одна на папку, файл названо хешем шляху) читаються так само — їхній id і є хеш.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenForge.Core.Storage;

namespace OpenForge.Core.Agent;

public sealed class AgentHistoryTurn
{
    public string Role { get; set; } = "";
    public string Content { get; set; } = "";
}

/// <summary>Запис стрічки агента: user — завдання, text — текст моделі, step — крок, notice — примітка.</summary>
public sealed class AgentFeedEntry
{
    public string Kind { get; set; } = "text";
    public string Text { get; set; } = "";
    public bool? Ok { get; set; }
    public string Summary { get; set; } = "";
    public string Detail { get; set; } = "";
    public string? Image { get; set; }
    public bool Warn { get; set; }
}

public sealed class AgentSessionData
{
    /// <summary>Назва файлу сесії. Порожня — сесія ще не збережена (Save призначить).</summary>
    [JsonIgnore] public string Id { get; set; } = "";
    public string Folder { get; set; } = "";
    public DateTime Updated { get; set; }
    public List<AgentHistoryTurn> History { get; set; } = [];
    public List<AgentFeedEntry> Feed { get; set; } = [];
    public List<string> Files { get; set; } = [];

    /// <summary>Назва сесії — перше завдання (як у Claude Code), інакше «Нова сесія».</summary>
    [JsonIgnore]
    public string Title
    {
        get
        {
            string t = Feed.FirstOrDefault(f => f.Kind == "user")?.Text ?? "";
            t = string.Join(' ', t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (t.Length > 60) t = t[..57].TrimEnd() + "…";
            return t.Length > 0 ? t : "Нова сесія";
        }
    }

    /// <summary>Назва папки проєкту (останній сегмент шляху).</summary>
    [JsonIgnore]
    public string FolderName => Folder.Length == 0 ? "Папку не обрано" : Path.GetFileName(Folder.TrimEnd('\\', '/')) is { Length: > 0 } n ? n : Folder;
}

/// <summary>Рядок списку сесій у бічному меню.</summary>
public sealed record AgentSessionSummary(string Id, string Title, string Folder, string FolderName, DateTime Updated);

public static class AgentSessions
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    /// <summary>Змінився список сесій (збереження, видалення).</summary>
    public static event Action? Changed;

    /// <summary>Id сесії старих версій: хеш шляху до папки.</summary>
    public static string LegacyId(string folder)
    {
        string key = Path.GetFullPath(folder).TrimEnd('\\', '/').ToLowerInvariant();
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..16].ToLowerInvariant();
    }

    public static string NewId() => "s" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");

    static string FileOf(string id) => Path.Combine(AppPaths.Agent, id + ".json");

    static string ImagesOf(string id) => Path.Combine(AppPaths.Agent, id);

    /// <summary>Нова порожня сесія в папці (ще не на диску — з'явиться після першого завдання).</summary>
    public static AgentSessionData Create(string folder) => new() { Id = NewId(), Folder = folder, Updated = DateTime.Now };

    public static AgentSessionData? Load(string id)
    {
        try
        {
            string file = FileOf(id);
            if (!File.Exists(file)) return null;
            var data = JsonSerializer.Deserialize<AgentSessionData>(File.ReadAllText(file), Json);
            if (data != null) data.Id = id;
            return data;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>Усі збережені сесії, найновіші першими.</summary>
    public static List<AgentSessionSummary> All()
    {
        var list = new List<AgentSessionSummary>();
        try
        {
            foreach (string file in Directory.EnumerateFiles(AppPaths.Agent, "*.json"))
                if (Load(Path.GetFileNameWithoutExtension(file)) is { } d && d.Feed.Count > 0)
                    list.Add(new AgentSessionSummary(d.Id, d.Title, d.Folder, d.FolderName, d.Updated));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return list.OrderByDescending(s => s.Updated).ToList();
    }

    /// <summary>Остання сесія цієї папки (або null).</summary>
    public static AgentSessionData? LatestFor(string folder) =>
        All().FirstOrDefault(s => SameFolder(s.Folder, folder)) is { } s ? Load(s.Id) : null;

    /// <summary>Чи це та сама папка (без різниці в регістрі й кінцевій косій).</summary>
    public static bool SameFolder(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return a.Length == b.Length;
        try { return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    public static void Save(AgentSessionData data)
    {
        try
        {
            if (data.Id.Length == 0) data.Id = NewId();
            data.Updated = DateTime.Now;
            // Дуже довгу стрічку обрізаємо зі старого кінця, щоб файл не розростався без меж.
            if (data.Feed.Count > 600) data.Feed.RemoveRange(0, data.Feed.Count - 600);
            Directory.CreateDirectory(AppPaths.Agent);
            string file = FileOf(data.Id);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(data, Json));
            File.Move(file + ".tmp", file, overwrite: true);
            Changed?.Invoke();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Зберегти скріншот кроку як PNG і повернути шлях до нього.</summary>
    public static string? SaveImage(AgentSessionData data, string base64)
    {
        try
        {
            if (data.Id.Length == 0) data.Id = NewId();
            string dir = ImagesOf(data.Id);
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".png");
            File.WriteAllBytes(file, Convert.FromBase64String(base64));
            return file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { return null; }
    }

    /// <summary>Видалити сесію: стрічку, пам'ять і скріншоти. Файли в папці проєкту не чіпаються.</summary>
    public static void Delete(string id)
    {
        try
        {
            if (File.Exists(FileOf(id))) File.Delete(FileOf(id));
            if (Directory.Exists(ImagesOf(id))) Directory.Delete(ImagesOf(id), recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Changed?.Invoke();
    }
}
