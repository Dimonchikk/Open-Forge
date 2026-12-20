// Open Forge — збереження розмов агента: для кожної папки проєкту окремий файл у «agent» папки даних
// (стрічка кроків, тексти моделі, скріншоти як PNG поруч і коротка пам'ять розмови для «продовжуй»).
// Після перезапуску програми відкриваєш проєкт — і бачиш усе, що агент робив.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
    public string Folder { get; set; } = "";
    public DateTime Updated { get; set; }
    public List<AgentHistoryTurn> History { get; set; } = [];
    public List<AgentFeedEntry> Feed { get; set; } = [];
    public List<string> Files { get; set; } = [];
}

public static class AgentSessions
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    static string Id(string folder)
    {
        string key = Path.GetFullPath(folder).TrimEnd('\\', '/').ToLowerInvariant();
        return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key)))[..16].ToLowerInvariant();
    }

    static string FileOf(string folder) => Path.Combine(AppPaths.Agent, Id(folder) + ".json");

    static string ImagesOf(string folder) => Path.Combine(AppPaths.Agent, Id(folder));

    public static AgentSessionData? Load(string folder)
    {
        try
        {
            string file = FileOf(folder);
            return File.Exists(file) ? JsonSerializer.Deserialize<AgentSessionData>(File.ReadAllText(file), Json) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static void Save(AgentSessionData data)
    {
        try
        {
            data.Updated = DateTime.Now;
            // Дуже довгу стрічку обрізаємо зі старого кінця, щоб файл не розростався без меж.
            if (data.Feed.Count > 600) data.Feed.RemoveRange(0, data.Feed.Count - 600);
            Directory.CreateDirectory(AppPaths.Agent);
            string file = FileOf(data.Folder);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(data, Json));
            File.Move(file + ".tmp", file, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Зберегти скріншот кроку як PNG і повернути шлях до нього.</summary>
    public static string? SaveImage(string folder, string base64)
    {
        try
        {
            string dir = ImagesOf(folder);
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".png");
            File.WriteAllBytes(file, Convert.FromBase64String(base64));
            return file;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException) { return null; }
    }

    /// <summary>Почати з чистого аркуша: стрічка, пам'ять і скріншоти цього проєкту видаляються.</summary>
    public static void Delete(string folder)
    {
        try
        {
            if (File.Exists(FileOf(folder))) File.Delete(FileOf(folder));
            if (Directory.Exists(ImagesOf(folder))) Directory.Delete(ImagesOf(folder), recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
