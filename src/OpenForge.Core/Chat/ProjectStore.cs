// Open Forge — «Проєкти», як у Claude: набір чатів зі спільною інструкцією й файлами.
// Кожен проєкт — файл JSON у папці даних (…\projects\<id>.json). Інструкція й текст файлів ідуть у модель
// в кожному чаті проєкту. Нічого не йде в інтернет.
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenForge.Core.Storage;

namespace OpenForge.Core.Chat;

public sealed class Project
{
    [JsonIgnore] public string Id { get; set; } = ChatStore.NewId();
    [JsonPropertyName("name")] public string Name { get; set; } = "Новий проєкт";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("instructions")] public string Instructions { get; set; } = "";
    [JsonPropertyName("files")] public List<AttachedFile> Files { get; set; } = [];
    [JsonPropertyName("created")] public DateTime Created { get; set; } = DateTime.Now;
    [JsonPropertyName("updated")] public DateTime Updated { get; set; } = DateTime.Now;

    /// <summary>Скільки символів займають файли проєкту.</summary>
    [JsonIgnore] public int FileChars => Files.Sum(f => f.Text.Length);
}

public static class ProjectStore
{
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    static string Dir => AppPaths.Dir("projects");
    static string FileOf(string id) => Path.Combine(Dir, id + ".json");

    /// <summary>Проєкт створено, змінено чи видалено.</summary>
    public static event Action? Changed;

    /// <summary>Усі проєкти, найновіші першими.</summary>
    public static List<Project> All()
    {
        var list = new List<Project>();
        foreach (string file in Directory.EnumerateFiles(Dir, "*.json"))
            if (Read(file) is { } p) list.Add(p);
        return list.OrderByDescending(p => p.Updated).ToList();
    }

    public static Project? Get(string? id) =>
        string.IsNullOrEmpty(id) || !File.Exists(FileOf(id)) ? null : Read(FileOf(id));

    static Project? Read(string file)
    {
        try
        {
            var p = JsonSerializer.Deserialize<Project>(File.ReadAllText(file), Json);
            if (p == null) return null;
            p.Id = Path.GetFileNameWithoutExtension(file);
            return p;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Зберегти (атомарно).</summary>
    public static void Save(Project p)
    {
        p.Updated = DateTime.Now;
        string path = FileOf(p.Id), tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(p, Json), new UTF8Encoding(false));
        File.Move(tmp, path, true);
        Changed?.Invoke();
    }

    /// <summary>Видалити проєкт. Його чати лишаються — просто без проєкту.</summary>
    public static void Delete(string id)
    {
        foreach (var c in ChatStore.All().Where(c => c.Project == id).ToList())
            if (ChatStore.Open(c.Id) is { } conv)
            {
                conv.Project = null;
                ChatStore.Save(conv, touch: false);
            }
        try { File.Delete(FileOf(id)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        Changed?.Invoke();
    }

    /// <summary>Чати проєкту, найновіші першими.</summary>
    public static List<ChatSummary> Chats(string id) => ChatStore.All().Where(c => c.Project == id).OrderByDescending(c => c.Updated).ToList();

    /// <summary>Текст для інструкції моделі: назва, інструкція проєкту й файли (не більше <paramref name="maxChars"/> символів).</summary>
    public static string SystemText(Project p, int maxChars)
    {
        var sb = new StringBuilder();
        sb.Append("\n\nЦя розмова — частина проєкту «").Append(p.Name).Append("».");
        if (p.Description.Trim().Length > 0) sb.Append(" Опис проєкту: ").Append(p.Description.Trim());
        if (p.Files.Count > 0)
        {
            sb.Append("\n\nФайли проєкту. Спирайся на них, коли питання їх стосується, і називай файл, з якого береш.");
            int left = Math.Max(0, maxChars - sb.Length);
            foreach (var f in p.Files)
            {
                if (left <= 200) { sb.Append("\n\n(Решта файлів не влізла в пам'ять моделі.)"); break; }
                string text = f.Text.Length > left - 100 ? f.Text[..(left - 100)] + "\n…(файл обрізано)" : f.Text;
                sb.Append("\n\n<file name=\"").Append(f.Name).Append("\">\n").Append(text).Append("\n</file>");
                left -= text.Length + f.Name.Length + 30;
            }
        }
        // Інструкцію — наприкінці: моделі (особливо малі) найкраще виконують те, що прочитали останнім.
        if (p.Instructions.Trim().Length > 0)
            sb.Append("\n\nІнструкція проєкту (виконуй її в кожній відповіді):\n").Append(p.Instructions.Trim());
        return sb.ToString();
    }
}
