// Open Forge — пошук моделей на всіх дисках (C:, D: …): папки Ollama з завантаженими моделями
// (наприклад, якщо модель ставили командою «ollama pull» без програми) і окремі файли .gguf.
// Знайдені папки Ollama запам'ятовуються — їх видно в «Налаштуваннях», і «Перенести сюди» забирає моделі й з них.
using System.Diagnostics;

namespace OpenForge.Core.Storage;

/// <summary>Папка моделей Ollama: де лежить, які моделі, скільки займає.</summary>
public sealed record FoundStore(string Folder, IReadOnlyList<string> Models, long Bytes)
{
    /// <summary>Це папка моделей Open Forge.</summary>
    public bool IsOurs => DataLocation.Same(Folder, DataLocation.DataModels);

    /// <summary>Саме сюди зараз завантажує Ollama.</summary>
    public bool IsOllamaTarget => DataLocation.Same(Folder, DataLocation.OllamaModelsFolder);
}

/// <summary>Окремий файл моделі .gguf (наприклад, завантажений з Hugging Face вручну).</summary>
public sealed record FoundGguf(string File, long Bytes)
{
    /// <summary>Назва для Ollama з імені файлу: «Qwen2.5-Coder-7B-Q4_K_M.gguf» → «qwen2.5-coder-7b-q4_k_m».</summary>
    public string ModelName
    {
        get
        {
            var sb = new System.Text.StringBuilder();
            foreach (char c in Path.GetFileNameWithoutExtension(File).ToLowerInvariant())
                sb.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '-');
            string name = sb.ToString().Trim('-', '.', '_');
            while (name.Contains("--")) name = name.Replace("--", "-");
            return name.Length == 0 ? "gguf-model" : name;
        }
    }
}

public sealed record ModelScan(IReadOnlyList<FoundStore> Stores, IReadOnlyList<FoundGguf> Ggufs);

public static class ModelFinder
{
    const int MaxDepth = 7;
    const long MinGguf = 50L << 20;   // менші .gguf — не моделі (адаптери, токенізатори)

    static string RememberFile => Path.Combine(AppPaths.Home, "ollama-models-found.txt");

    // Системні та службові папки, де моделей не буває, — щоб пошук ішов секунди, а не хвилини.
    static readonly HashSet<string> SkipNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Windows", "$Recycle.Bin", "System Volume Information", "$WinREAgent", "Recovery", "PerfLogs", "Config.Msi",
        "Program Files", "Program Files (x86)", "WindowsApps", "Microsoft", "Packages", "Temp", "INetCache", "node_modules",
        ".git", ".svn", "__pycache__", ".venv", "venv", "site-packages", "obj", ".vs", ".nuget", "Steam", "steamapps",
        "Epic Games", "Riot Games", "Battle.net", "pagefile", "Windows.old", "$SysReset", "$GetCurrent",
    };

    /// <summary>Папки Ollama, знайдені минулим пошуком (для <see cref="DataLocation.ForeignModelFolders"/>).</summary>
    public static IEnumerable<string> Remembered()
    {
        try { return File.Exists(RememberFile) ? File.ReadAllLines(RememberFile).Where(l => l.Trim().Length > 0).Select(l => l.Trim()).ToList() : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    static void Remember(IEnumerable<string> folders)
    {
        try
        {
            var all = Remembered().Concat(folders).Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).ToList();
            Directory.CreateDirectory(AppPaths.Home);
            File.WriteAllLines(RememberFile, all);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Чи це папка моделей Ollama: поруч лежать manifests і blobs.</summary>
    static bool IsStore(string dir) =>
        Directory.Exists(Path.Combine(dir, "manifests")) && Directory.Exists(Path.Combine(dir, "blobs"));

    /// <summary>
    /// Обійти всі локальні диски. Блокує на десятки секунд — викликати з фонового потоку.
    /// <paramref name="progress"/> отримує папку, яку зараз переглядає.
    /// </summary>
    public static ModelScan Scan(IProgress<string>? progress, CancellationToken ct)
    {
        var stores = new List<FoundStore>();
        var ggufs = new List<FoundGguf>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tick = Stopwatch.StartNew();

        void AddStore(string dir)
        {
            string full;
            try { full = Path.GetFullPath(dir).TrimEnd('\\'); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return; }
            if (!seen.Add(full) || !IsStore(full)) return;
            var models = ModelsIn(full);
            if (models.Count > 0) stores.Add(new FoundStore(full, models, DataLocation.SizeOf(Path.Combine(full, "blobs"))));
        }

        // Спершу — місця, які знаємо напевно (навіть якщо вони глибоко або на прихованому шляху).
        AddStore(DataLocation.DataModels);
        AddStore(DataLocation.OllamaModelsFolder);
        AddStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ollama", "models"));
        foreach (string r in Remembered()) AddStore(r);

        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint, RecurseSubdirectories = false };
        DriveInfo[] drives;
        try { drives = DriveInfo.GetDrives(); }
        catch (IOException) { drives = []; }
        foreach (var drive in drives)
        {
            bool ready;
            try { ready = drive.DriveType == DriveType.Fixed && drive.IsReady; }
            catch (IOException) { ready = false; }
            if (!ready) continue;

            var queue = new Queue<(string Dir, int Depth)>();
            queue.Enqueue((drive.RootDirectory.FullName, 0));
            while (queue.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var (dir, depth) = queue.Dequeue();
                if (tick.ElapsedMilliseconds > 120)
                {
                    progress?.Report(dir);
                    tick.Restart();
                }
                if (IsStore(dir))
                {
                    AddStore(dir);
                    continue;   // усередину папки моделей не заходимо
                }
                try
                {
                    foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*.gguf", options))
                        if (f.Length >= MinGguf) ggufs.Add(new FoundGguf(f.FullName, f.Length));
                    if (depth >= MaxDepth) continue;
                    foreach (var d in new DirectoryInfo(dir).EnumerateDirectories("*", options))
                        if (!SkipNames.Contains(d.Name) && !d.Name.StartsWith("$", StringComparison.Ordinal))
                            queue.Enqueue((d.FullName, depth + 1));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            }
        }

        Remember(stores.Where(s => !s.IsOurs).Select(s => s.Folder));
        return new ModelScan(
            stores.OrderByDescending(s => s.IsOurs).ThenByDescending(s => s.Bytes).ToList(),
            ggufs.OrderByDescending(g => g.Bytes).ToList());
    }

    /// <summary>Назви моделей з папки manifests: manifests\registry.ollama.ai\library\qwen3\8b → «qwen3:8b».</summary>
    static List<string> ModelsIn(string store)
    {
        var list = new List<string>();
        string manifests = Path.Combine(store, "manifests");
        try
        {
            foreach (string f in Directory.EnumerateFiles(manifests, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                var parts = Path.GetRelativePath(manifests, f).Split(Path.DirectorySeparatorChar);
                if (parts.Length < 2) continue;
                string tag = parts[^1], model = parts[^2];
                string prefix = string.Join("/", parts[..^2]);
                prefix = prefix switch
                {
                    "registry.ollama.ai/library" => "",
                    _ when prefix.StartsWith("registry.ollama.ai/", StringComparison.OrdinalIgnoreCase) => prefix["registry.ollama.ai/".Length..] + "/",
                    "" => "",
                    _ => prefix + "/",
                };
                list.Add(prefix + model + ":" + tag);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        list.Sort(StringComparer.OrdinalIgnoreCase);
        return list;
    }
}
