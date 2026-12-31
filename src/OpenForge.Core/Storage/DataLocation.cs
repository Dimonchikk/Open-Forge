// Open Forge — одна папка для всіх даних: вибір при першому запуску, перевірка, перенесення з прогресом
// і підключення папки моделей до Ollama (змінна середовища OLLAMA_MODELS для користувача, без прав адміністратора).
using System.Text.Json;

namespace OpenForge.Core.Storage;

/// <summary>Що лежить у папці даних — для таблички «скільки займає».</summary>
public sealed record DataPart(string Name, string Folder, string Icon, long Bytes);

/// <summary>Прогрес перенесення: скопійовано байтів з усіх і поточний файл.</summary>
public readonly record struct MoveProgress(long Done, long Total, string File)
{
    public double Percent => Total <= 0 ? 100 : Math.Min(100, Done * 100.0 / Total);
}

public static class DataLocation
{
    const string PointerName = "location.json";
    const string FolderName = "Open Forge";

    static string Pointer => Path.Combine(AppPaths.Home, PointerName);
    static string? current;

    sealed record PointerFile(string DataFolder);

    /// <summary>Поточна папка даних.</summary>
    public static string Current => current ??= ReadPointer() ?? AppPaths.Home;

    /// <summary>Чи користувач уже обирав папку (інакше при першому запуску показуємо вибір).</summary>
    public static bool IsChosen => File.Exists(Pointer);

    /// <summary>Папка за замовчуванням — %LOCALAPPDATA%\OpenForge.</summary>
    public static string Default => AppPaths.Home;

    static string? ReadPointer()
    {
        try
        {
            if (!File.Exists(Pointer)) return null;
            var p = JsonSerializer.Deserialize<PointerFile>(File.ReadAllText(Pointer), SettingsStore.Json);
            // Флешку чи диск могли відключити — тоді тимчасово працюємо в папці за замовчуванням.
            return p?.DataFolder is { Length: > 0 } dir && Directory.Exists(dir) ? dir : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Чи вказівник є, але папки немає (відключений диск) — щоб попередити користувача.</summary>
    public static string? MissingFolder
    {
        get
        {
            try
            {
                if (!File.Exists(Pointer)) return null;
                var p = JsonSerializer.Deserialize<PointerFile>(File.ReadAllText(Pointer), SettingsStore.Json);
                return p?.DataFolder is { Length: > 0 } dir && !Directory.Exists(dir) ? dir : null;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                return null;
            }
        }
    }

    static void WritePointer(string folder)
    {
        Directory.CreateDirectory(AppPaths.Home);
        string tmp = Pointer + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new PointerFile(folder), SettingsStore.Json));
        File.Move(tmp, Pointer, true);
        current = folder;
    }

    /// <summary>
    /// Яку папку реально використаємо, якщо користувач обрав <paramref name="picked"/>:
    /// порожня папка або папка з даними Open Forge — як є, інакше всередині створюємо «Open Forge».
    /// </summary>
    public static string Resolve(string picked)
    {
        string full = Path.GetFullPath(picked).TrimEnd('\\', '/');
        if (full.Length == 2 && full[1] == ':') full += "\\";
        if (!Directory.Exists(full)) return full;
        bool empty = !Directory.EnumerateFileSystemEntries(full).Any();
        bool ours = File.Exists(Path.Combine(full, "settings.json")) || Directory.Exists(Path.Combine(full, "chats"));
        string name = Path.GetFileName(full);
        bool named = name.Equals(FolderName, StringComparison.OrdinalIgnoreCase) || name.Equals("OpenForge", StringComparison.OrdinalIgnoreCase);
        return empty || ours || named ? full : Path.Combine(full, FolderName);
    }

    /// <summary>Перевірити папку. Повертає пояснення людською мовою, чому не підходить, або null.</summary>
    public static string? Validate(string folder)
    {
        string full;
        try { full = Path.GetFullPath(folder); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return "Шлях до папки написано неправильно.";
        }

        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (var system in new[] { win,
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
            if (system.Length > 0 && IsInside(full, system))
                return "Системні папки Windows не підходять — обери, наприклад, папку на диску D: або в «Документах».";

        if (IsInside(full, AppPaths.Install))
            return "Це папка самої програми — при оновленні вона перезаписується. Обери іншу.";

        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(full)!);
            if (!drive.IsReady) return "Диск недоступний. Підключи його або обери іншу папку.";
            if (drive.DriveType == DriveType.Network)
                return "Мережеві диски надто повільні для моделей. Обери папку на диску цього ПК.";
        }
        catch (ArgumentException)
        {
            return "Такого диска немає.";
        }

        try
        {
            Directory.CreateDirectory(full);
            string probe = Path.Combine(full, ".openforge-write-test");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "У цю папку не можна записувати. Обери іншу (наприклад, у «Документах»).";
        }
        return null;
    }

    /// <summary>Вільне місце на диску папки, байти (−1 — невідомо).</summary>
    public static long FreeSpace(string folder)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(folder))!).AvailableFreeSpace; }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return -1; }
    }

    static bool IsInside(string path, string parent)
    {
        string a = Path.GetFullPath(path).TrimEnd('\\') + "\\";
        string b = Path.GetFullPath(parent).TrimEnd('\\') + "\\";
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
    }

    public static bool Same(string a, string b)
    {
        // Порожній шлях (наприклад, змінна OLLAMA_MODELS не задана) ні з чим не збігається.
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    // ── Моделі Ollama ──

    // Значення OLLAMA_MODELS, з яким запустилась програма (до того, як ми його змінили).
    static readonly string? startupModelsEnv = Environment.GetEnvironmentVariable("OLLAMA_MODELS");
    static string PreviousFile => Path.Combine(AppPaths.Home, "ollama-models-previous.txt");

    static string? Env(EnvironmentVariableTarget target)
    {
        try { return Environment.GetEnvironmentVariable("OLLAMA_MODELS", target) is { Length: > 0 } v ? v.Trim().Trim('"') : null; }
        catch (System.Security.SecurityException) { return null; }
    }

    static string DefaultOllamaModels =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ollama", "models");

    /// <summary>
    /// Де Ollama тримає моделі: OLLAMA_MODELS користувача, а якщо її немає — системна OLLAMA_MODELS
    /// (раніше системну не враховували, і моделі з неї «губилися»), інакше %USERPROFILE%\.ollama\models.
    /// </summary>
    public static string OllamaModelsFolder => Env(EnvironmentVariableTarget.User) ?? Env(EnvironmentVariableTarget.Machine) ?? DefaultOllamaModels;

    public static string DataModels => Path.Combine(Current, "models");

    /// <summary>Чи в папці є завантажені моделі Ollama (папка manifests з файлами).</summary>
    static bool HasModels(string folder)
    {
        try
        {
            string manifests = Path.Combine(folder, "manifests");
            return Directory.Exists(manifests) &&
                   Directory.EnumerateFiles(manifests, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Any();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    /// <summary>
    /// Папки поза папкою даних, де лежать завантажені моделі Ollama: попередня OLLAMA_MODELS (наша, користувача й системна),
    /// стандартна %USERPROFILE%\.ollama\models і типові місця на дисках (наприклад D:\AI\ollama-models).
    /// </summary>
    public static IReadOnlyList<string> ForeignModelFolders()
    {
        var candidates = new List<string?>
        {
            ReadPrevious(), Env(EnvironmentVariableTarget.User), Env(EnvironmentVariableTarget.Machine), startupModelsEnv, DefaultOllamaModels,
        };
        candidates.AddRange(ModelFinder.Remembered());   // знайдене пошуком на дисках
        try
        {
            foreach (var d in DriveInfo.GetDrives())
                if (d.DriveType == DriveType.Fixed && d.IsReady)
                    foreach (string rel in new[] { @"AI\ollama-models", "ollama-models", @"Ollama\models", @"AI\Ollama\models", @"AI\models" })
                        candidates.Add(Path.Combine(d.RootDirectory.FullName, rel));
        }
        catch (IOException) { }

        string here = DataModels;
        var found = new List<string>();
        foreach (string? c in candidates)
        {
            if (string.IsNullOrWhiteSpace(c)) continue;
            string full;
            try { full = Path.GetFullPath(c).TrimEnd('\\'); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (Same(full, here) || IsInside(full, here) || IsInside(here, full)) continue;
            if (found.Any(f => Same(f, full))) continue;
            if (HasModels(full)) found.Add(full);
        }
        return found;
    }

    static string? ReadPrevious()
    {
        try { return File.Exists(PreviousFile) ? File.ReadAllText(PreviousFile).Trim() : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// Чи всі моделі Ollama вже в папці даних Open Forge: Ollama дивиться сюди, і ніде поза нею завантажених моделей не лишилось.
    /// </summary>
    public static bool OllamaUsesDataFolder => Same(OllamaModelsFolder, DataModels) && ForeignModelFolders().Count == 0;

    /// <summary>
    /// Сказати Ollama зберігати моделі в папці даних: змінна OLLAMA_MODELS для поточного користувача
    /// (так радить сама Ollama; права адміністратора не потрібні). Діє після перезапуску Ollama.
    /// </summary>
    public static void PointOllamaHere()
    {
        string models = AppPaths.Models;
        Directory.CreateDirectory(models);
        string before = OllamaModelsFolder;
        if (!Same(before, models))
        {
            // Запам'ятати, звідки Ollama брала моделі раніше, — щоб знайти їх, навіть якщо змінну вже змінено.
            try { Directory.CreateDirectory(AppPaths.Home); File.WriteAllText(PreviousFile, before); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        Environment.SetEnvironmentVariable("OLLAMA_MODELS", models, EnvironmentVariableTarget.Process);
        if (Env(EnvironmentVariableTarget.User) is not { } user || !Same(user, models))
            Environment.SetEnvironmentVariable("OLLAMA_MODELS", models, EnvironmentVariableTarget.User);
    }

    // ── Розміри ──

    /// <summary>Скільки займає кожна частина даних (рахується у фоні — для великих папок моделей це секунди).</summary>
    public static IReadOnlyList<DataPart> Measure(string? root = null)
    {
        root ??= Current;
        string models = Path.Combine(root, "models");
        return
        [
            new DataPart("Моделі", models, "Package", SizeOf(models)),
            new DataPart("Чати", Path.Combine(root, "chats"), "MessageSquare", SizeOf(Path.Combine(root, "chats"))),
            new DataPart("Навички", Path.Combine(root, "skills"), "WandSparkles", SizeOf(Path.Combine(root, "skills"))),
            new DataPart("Знання", Path.Combine(root, "knowledge"), "BookOpen", SizeOf(Path.Combine(root, "knowledge"))),
            new DataPart("Шаблони", Path.Combine(root, "prompts"), "Library", SizeOf(Path.Combine(root, "prompts"))),
        ];
    }

    public static long SizeOf(string folder)
    {
        if (!Directory.Exists(folder)) return 0;
        long sum = 0;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var f in new DirectoryInfo(folder).EnumerateFiles("*", options))
            sum += f.Length;
        return sum;
    }

    // ── Вибір і перенесення ──

    /// <summary>Перший запуск: запам'ятати папку (дані ще ніде не лежать, крім можливих налаштувань у Home).</summary>
    public static async Task ChooseAsync(string folder, bool moveOllamaModels, IProgress<MoveProgress>? progress, CancellationToken ct)
    {
        folder = Path.GetFullPath(folder);
        Directory.CreateDirectory(folder);
        if (!Same(folder, AppPaths.Home))
            await MoveTreeAsync(AppPaths.Home, folder, [PointerName], progress, ct).ConfigureAwait(false);
        WritePointer(folder);
        if (moveOllamaModels) await AdoptOllamaModelsAsync(progress, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Перенести всі дані в нову папку. Ollama на час перенесення моделей треба зупинити (робить виклик зверху).
    /// Якщо щось піде не так — старі файли залишаються на місці, вказівник не змінюється.
    /// </summary>
    public static async Task MoveAsync(string target, IProgress<MoveProgress>? progress, CancellationToken ct)
    {
        target = Path.GetFullPath(target);
        string source = Current;
        if (Same(source, target)) return;
        if (IsInside(target, source) || IsInside(source, target))
            throw new IOException("Нова папка не може бути всередині старої (і навпаки).");

        bool ollamaHere = OllamaUsesDataFolder;
        Directory.CreateDirectory(target);
        await MoveTreeAsync(source, target, [PointerName], progress, ct).ConfigureAwait(false);
        WritePointer(target);
        if (ollamaHere) PointOllamaHere();
    }

    /// <summary>
    /// Перенести вже завантажені моделі Ollama з усіх знайдених папок (див. <see cref="ForeignModelFolders"/>) у папку даних
    /// і перемкнути Ollama на неї. Ollama на цей час має бути зупинена (робить виклик зверху).
    /// </summary>
    public static async Task AdoptOllamaModelsAsync(IProgress<MoveProgress>? progress, CancellationToken ct)
    {
        string to = DataModels;
        foreach (string from in ForeignModelFolders())
            await MoveTreeAsync(from, to, [], progress, ct).ConfigureAwait(false);
        PointOllamaHere();
    }

    /// <summary>Скільки займають моделі поза папкою даних і де найбільша з таких папок (для підказки в «Налаштуваннях»).</summary>
    public static (string? Folder, long Bytes) ForeignModelsSize()
    {
        var folders = ForeignModelFolders();
        return (folders.Count == 0 ? null : folders.OrderByDescending(SizeOf).First(), folders.Sum(SizeOf));
    }

    /// <summary>
    /// Перенести вміст папки. На тому самому диску — миттєве перейменування; на інший диск — копіювання з прогресом
    /// і видалення старого лише після того, як усе скопійовано.
    /// </summary>
    internal static async Task MoveTreeAsync(string from, string to, string[] skip, IProgress<MoveProgress>? progress, CancellationToken ct)
    {
        if (!Directory.Exists(from)) return;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var files = new DirectoryInfo(from).EnumerateFiles("*", options)
            .Where(f => !skip.Contains(Path.GetRelativePath(from, f.FullName), StringComparer.OrdinalIgnoreCase))
            .ToList();
        long total = files.Sum(f => f.Length), done = 0;
        bool sameVolume = string.Equals(Path.GetPathRoot(from), Path.GetPathRoot(to), StringComparison.OrdinalIgnoreCase);

        var buffer = new byte[1 << 20];
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            string rel = Path.GetRelativePath(from, file.FullName);
            string dest = Path.Combine(to, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            progress?.Report(new MoveProgress(done, total, rel));

            if (sameVolume)
            {
                File.Move(file.FullName, dest, true);
                done += file.Length;
                continue;
            }

            string part = dest + ".part";
            await using (var src = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, true))
            await using (var dst = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true))
            {
                int read;
                while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    done += read;
                    progress?.Report(new MoveProgress(done, total, rel));
                }
            }
            File.Move(part, dest, true);
        }
        progress?.Report(new MoveProgress(total, total, ""));

        // Усе на новому місці — прибираємо старе (крім пропущених файлів, як-от вказівника).
        foreach (var file in files)
        {
            try { if (File.Exists(file.FullName)) File.Delete(file.FullName); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
        {
            try { if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>«4,7 ГБ», «820 МБ», «12 КБ».</summary>
    public static string FormatSize(long bytes) => bytes switch
    {
        < 0 => "—",
        < 1024 => $"{bytes} Б",
        < 1024L * 1024 => $"{bytes / 1024.0:0} КБ",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0} МБ",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.0} ГБ",
    };
}
