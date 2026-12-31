// Open Forge — де лежать файли програми. Усе — у папці користувача, права адміністратора не потрібні.
// Папку для даних (моделі, чати, навички, знання, налаштування) користувач обирає один раз;
// де вона — записано в маленькому файлі %LOCALAPPDATA%\OpenForge\location.json.
namespace OpenForge.Core.Storage;

public static class AppPaths
{
    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>Постійне місце програми — %LOCALAPPDATA%\OpenForge. Тут лише вказівник на папку даних.</summary>
    /// Змінна OPENFORGE_HOME (для розробки й знімків) підміняє її окремою папкою — справжні чати й налаштування не чіпаються.
    public static string Home { get; } = Environment.GetEnvironmentVariable("OPENFORGE_HOME") is { Length: > 0 } dev
        ? dev
        : Path.Combine(Local, "OpenForge");

    /// <summary>Папка з усіма даними (обрана користувачем; за замовчуванням — Home).</summary>
    public static string Data => DataLocation.Current;

    /// <summary>Куди ставиться сама програма — %LOCALAPPDATA%\Programs\OpenForge.</summary>
    public static string Install { get; } = Path.Combine(Local, "Programs", "OpenForge");

    /// <summary>Дані версій 1.x–2.x (WinForms) — %APPDATA%\OpenForge. Їх переносимо один раз.</summary>
    public static string Legacy { get; } = Environment.GetEnvironmentVariable("OPENFORGE_HOME") is { Length: > 0 } dev
        ? Path.Combine(dev, "legacy")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenForge");

    public static string Settings => Path.Combine(Data, "settings.json");
    public static string Chats => Dir("chats");
    public static string Skills => Dir("skills");
    public static string Knowledge => Dir("knowledge");
    public static string Prompts => Dir("prompts");
    public static string Logs => Dir("logs");
    public static string Agent => Dir("agent");

    /// <summary>Моделі Ollama (Ollama дізнається про цю папку зі змінної OLLAMA_MODELS).</summary>
    public static string Models => Dir("models");

    /// <summary>Підпапка в даних програми; створюється, якщо її ще немає.</summary>
    public static string Dir(string name)
    {
        string path = Path.Combine(Data, name);
        Directory.CreateDirectory(path);
        return path;
    }
}
