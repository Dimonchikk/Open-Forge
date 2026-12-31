// Open Forge — агент: модель працює з файлами в ОДНІЙ обраній папці через інструменти Ollama (tool calling).
// Інструменти: створити/змінити файл, прочитати, список, видалити, виконати команду, запустити програму,
// скріншот сторінки чи вікна, дії у вікні (натиснути кнопку, ввести текст, клавіші).
// Дозволи: Manual — кожну дію підтверджуєш ти; Auto — файли сам, а команди, запуск і видалення — з дозволу;
// Full — без підтверджень. Усі шляхи перевіряються: вийти за межі папки проєкту агент не може.
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OpenForge.Core.Chat;
using OpenForge.Core.Devices;
using OpenForge.Core.Storage;

namespace OpenForge.Core.Agent;

public enum AgentPermission { Manual, Auto, Full }

/// <summary>Один крок агента (виклик інструмента), як його бачить користувач.</summary>
public sealed class AgentStep
{
    public AgentStep(string tool, string title)
    {
        Tool = tool;
        Title = title;
    }

    public string Tool { get; }
    public string Title { get; }

    /// <summary>null — ще виконується.</summary>
    public bool? Ok { get; set; }

    /// <summary>Коротко: перший рядок результату.</summary>
    public string Summary { get; set; } = "";

    /// <summary>Подробиці для розгортання: команда й вивід, вміст файлу, відповідь інструмента.</summary>
    public string Detail { get; set; } = "";

    /// <summary>Скріншот (PNG base64), якщо крок його зробив.</summary>
    public string? Image { get; set; }
}

public sealed partial class AgentRunner
{
    public const int MaxSteps = 60;

    readonly string root;
    readonly List<ChatTurn> history = [];
    readonly List<Process> started = [];
    volatile bool cancel;
    Process? proc;
    string? pendingShot;

    static readonly List<AgentRunner> Live = [];

    public AgentRunner(string folder)
    {
        root = Path.GetFullPath(folder).TrimEnd('\\', '/');
        lock (Live) Live.Add(this);
    }

    /// <summary>Зупинити все, що запустили агенти (при закритті програми).</summary>
    public static void StopAll()
    {
        List<AgentRunner> all;
        lock (Live) all = [.. Live];
        foreach (var a in all)
        {
            a.cancel = true;
            if (a.proc is { } p) KillTree(p);
            a.StopPrograms();
        }
    }

    /// <summary>Розмова для збереження на диск: лише тексти завдань і підсумків.</summary>
    public List<AgentHistoryTurn> ExportHistory() =>
        history.Select(t => new AgentHistoryTurn { Role = t.Role, Content = t.Content }).ToList();

    /// <summary>Повернути збережену розмову (після перезапуску програми).</summary>
    public void ImportHistory(IEnumerable<AgentHistoryTurn> turns)
    {
        history.Clear();
        foreach (var t in turns)
            if (t.Role is "user" or "assistant") history.Add(new ChatTurn(t.Role, t.Content));
        TrimHistory();
    }

    public string Folder => root;
    public string Model { get; set; } = "";
    public AgentPermission Permission { get; set; } = AgentPermission.Auto;
    public bool ModelSeesImages { get; set; } = true;
    public bool HasHistory => history.Count > 0;

    /// <summary>Підтвердження дії: (інструмент, опис) → дозволено?</summary>
    public Func<string, string, Task<bool>> Confirm { get; set; } = (_, _) => Task.FromResult(false);

    // Події йдуть з фонового потоку — інтерфейс сам переносить їх у свій.
    /// <summary>Скільки токенів зайнято: інструкція, інструменти, розмова (після кожного кроку).</summary>
    public event Action<int, int, int>? MemoryUsed;

    /// <summary>Текст поточної відповіді замінено цілком (після обрізання повторів).</summary>
    public event Action<string>? TextReset;

    public event Action<string>? TextReceived;
    public event Action<bool>? ThinkingChanged;
    public event Action<AgentStep>? StepStarted;
    public event Action<AgentStep>? StepFinished;
    public event Action<string>? Notice;

    /// <summary>Забути розмову (новий початок у тій самій папці).</summary>
    public void Reset() => history.Clear();

    /// <summary>Зупинити програми й сервери, які запустив агент.</summary>
    public void StopPrograms()
    {
        List<Process> list;
        lock (started) { list = [.. started]; started.Clear(); }
        foreach (var p in list) KillTree(p);
    }

    /// <summary>Файли, які агент створив чи змінив (повні шляхи) — для правої панелі.</summary>
    public event Action<string>? FileChanged;

    static void KillTree(Process p)
    {
        try
        {
            if (p.HasExited) return;
            using (var k = Process.Start(new ProcessStartInfo("taskkill", "/T /F /PID " + p.Id) { UseShellExecute = false, CreateNoWindow = true }))
                k?.WaitForExit(5000);
            if (!p.HasExited) p.Kill(true);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
    }

    // ── безпека ──

    bool NeedsConfirm(string tool) => Permission switch
    {
        AgentPermission.Full => false,
        AgentPermission.Manual => true,
        _ => tool is "run_command" or "delete_file" or "start_program",
    };

    string SafePath(string rel)
    {
        if (string.IsNullOrWhiteSpace(rel)) throw new ArgumentException("не вказано шлях");
        string full = Path.GetFullPath(Path.Combine(root, rel.Trim().TrimStart('\\', '/')));
        // З роздільником у кінці: інакше «Project2» пройшов би як усередині «Project».
        if (!full.Equals(root, StringComparison.OrdinalIgnoreCase) &&
            !full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new UnauthorizedAccessException("шлях «" + rel + "» виходить за межі папки проєкту");
        return full;
    }

    // ── інструменти ──

    static JsonObject Str(string? desc)
    {
        var o = new JsonObject { ["type"] = "string" };
        if (desc != null) o["description"] = desc;
        return o;
    }

    static JsonObject Int(string desc) => new() { ["type"] = "integer", ["description"] = desc };

    static JsonObject Tool(string name, string desc, JsonObject props, params string[] required) => new()
    {
        ["type"] = "function",
        ["function"] = new JsonObject
        {
            ["name"] = name,
            ["description"] = desc,
            ["parameters"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = props,
                ["required"] = new JsonArray(required.Select(r => (JsonNode)JsonValue.Create(r)!).ToArray()),
            },
        },
    };

    static readonly JsonArray Tools = new(
        Tool("create_file", "Create or overwrite a text file in the project folder (folders are created automatically).",
            new JsonObject { ["path"] = Str("Path relative to the project folder."), ["content"] = Str("Full file content.") }, "path", "content"),
        Tool("read_file", "Read a text file from the project folder.", new JsonObject { ["path"] = Str(null) }, "path"),
        Tool("list_files", "List files in the project folder (or a subfolder).", new JsonObject { ["subdir"] = Str("Optional subfolder.") }),
        Tool("run_command", "Run a shell command in the project folder (Windows cmd) and wait for it to finish. Use for installing packages, running scripts, tests. " +
             "Do NOT use it for servers or programs that keep running (python -m http.server, npm run dev, flask run, a GUI app) — use start_program for those.",
            new JsonObject { ["command"] = Str(null) }, "command"),
        Tool("delete_file", "Delete a file from the project folder.", new JsonObject { ["path"] = Str(null) }, "path"),
        Tool("screenshot_page", "Take a screenshot of a web page or local HTML file (rendered in a headless browser) to check how it looks. " +
             "The screenshot is shown to the user and, if you can see images, to you.",
            new JsonObject
            {
                ["target"] = Str("Path to an .html file in the project folder, or an http(s) URL (e.g. http://localhost:5173)."),
                ["width"] = Int("Viewport width in px (default 1280; use 390 for a phone)."),
            }, "target"),
        Tool("start_program", "Start a program or server in the project folder WITHOUT waiting for it to finish (e.g. a GUI app, " +
             "'powershell -ExecutionPolicy Bypass -File app.ps1', 'python app.py' or 'npm run dev'). If the program opens a window, " +
             "you automatically get its title, a screenshot and the list of its buttons and fields.",
            new JsonObject { ["command"] = Str(null) }, "command"),
        Tool("screenshot_window", "Take a screenshot of an open window whose title contains the given text (e.g. a program you started).",
            new JsonObject { ["title"] = Str("Part of the window title.") }, "title"),
        Tool("window_action", "Use a window of a program you started, like a person testing it: click a button / menu item / tab by its text, " +
             "type into a field, press keys or close the window. You get a new screenshot and the element list after every action.",
            new JsonObject
            {
                ["title"] = Str("Part of the window title."),
                ["action"] = new JsonObject
                {
                    ["type"] = "string",
                    ["enum"] = new JsonArray("click", "double_click", "right_click", "type", "key", "close"),
                    ["description"] = "click (default), double_click, right_click, type (text into a field), key (SendKeys syntax: {ENTER}, ^s, %{F4}), close.",
                },
                ["target"] = Str("Visible text of the button, menu item, tab or field (from the element list). For 'type' — the field to click first (optional)."),
                ["x"] = Int("Instead of target: X in pixels on the last screenshot."),
                ["y"] = Int("Instead of target: Y in pixels on the last screenshot."),
                ["text"] = Str("Text to type (for 'type') or keys (for 'key')."),
            }, "title"));

    string Relative(string text)
    {
        string root = Folder.TrimEnd('\\', '/');
        return text.Replace(root + "\\", "", StringComparison.OrdinalIgnoreCase).Replace(root + "/", "", StringComparison.OrdinalIgnoreCase);
    }

    public static string Describe(ToolCall c)
    {
        switch (c.Name)
        {
            case "create_file": return "Створює файл " + c.Arg("path");
            case "read_file": return "Читає " + c.Arg("path");
            case "list_files": return "Дивиться файли" + (c.Arg("subdir").Length > 0 ? " у " + c.Arg("subdir") : " в папці");
            case "run_command": return "Виконує команду: " + c.Arg("command");
            case "delete_file": return "Видаляє " + c.Arg("path");
            case "screenshot_page": return "Робить скріншот " + c.Arg("target");
            case "start_program": return "Запускає програму: " + c.Arg("command");
            case "screenshot_window": return "Фотографує вікно «" + c.Arg("title") + "»";
            case "window_action":
                {
                    string act = c.Arg("action"), t = c.Arg("target"), w = " у вікні «" + c.Arg("title") + "»";
                    if (act == "close") return "Закриває вікно «" + c.Arg("title") + "»";
                    if (act == "key") return "Натискає " + (c.Arg("text").Length > 0 ? c.Arg("text") : t) + w;
                    if (act == "type") return "Вводить «" + c.Arg("text") + "»" + (t.Length > 0 ? " у «" + t + "»" : "") + w;
                    return (act == "double_click" ? "Двічі клікає " : act == "right_click" ? "Клікає правою " : "Натискає ") +
                           (t.Length > 0 ? "«" + t + "»" : "точку " + c.Arg("x") + "," + c.Arg("y")) + w;
                }
        }
        return c.Name;
    }

    bool Execute(ToolCall c, out string result)
    {
        try
        {
            switch (c.Name)
            {
                case "create_file":
                    {
                        string p = SafePath(c.Arg("path"));
                        string? dup = File.Exists(p) ? null : SimilarFile(p);
                        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
                        string content = c.Arg("content");
                        File.WriteAllText(p, content, new UTF8Encoding(false));
                        FileChanged?.Invoke(p);
                        result = "створено (" + Encoding.UTF8.GetByteCount(content) + " байт)" + CheckStubs(c.Arg("path"), content) +
                                 (dup == null ? "" : "\nУВАГА: у проєкті вже є схожий файл «" + dup + "». Не плоди копії (final_, new_, _v2, _fixed): " +
                                  "зміни існуючий файл і видали зайву копію через delete_file, щоб у проєкті лишилась одна версія.");
                        return true;
                    }
                case "read_file":
                    {
                        string text = File.ReadAllText(SafePath(c.Arg("path")));
                        int max = Math.Max(4000, SettingsStore.Current.ContextSize);   // ≈ чверть контексту в токенах
                        result = text.Length > max ? text[..max] + "\n…(обрізано: файл довший за " + max + " символів)" : text;
                        return true;
                    }
                case "list_files":
                    {
                        string sub = c.Arg("subdir");
                        string dir = sub.Length > 0 ? SafePath(sub) : root;
                        var sb = new StringBuilder();
                        int n = 0;
                        foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                        {
                            string rel = f[root.Length..].TrimStart('\\', '/');
                            if (Skip(rel)) continue;
                            sb.AppendLine(rel);
                            if (++n >= 500) { sb.AppendLine("…"); break; }
                        }
                        result = n == 0 ? "(порожньо)" : sb.ToString().TrimEnd();
                        return true;
                    }
                case "run_command": return RunCommand(c.Arg("command"), out result);
                case "screenshot_page": return ShotPage(c.Arg("target"), c.Arg("width"), out result);
                case "screenshot_window": return ShotWindow(c.Arg("title"), out result);
                case "window_action": return WindowAction(c, out result);
                case "start_program":
                    {
                        var psi = new ProcessStartInfo("cmd.exe", "/d /c \"" + c.Arg("command") + "\"")
                        {
                            WorkingDirectory = root,
                            UseShellExecute = false,
                            CreateNoWindow = true,
                        };
                        AddToolsToPath(psi);
                        var before = new HashSet<IntPtr>();
                        foreach (var tw in TopWindows()) before.Add(tw.H);
                        var sp = Process.Start(psi)!;
                        lock (started) started.Add(sp);
                        Thread.Sleep(1500);   // дати програмі відкрити вікно / серверу піднятися
                        bool failed = sp.HasExited && sp.ExitCode != 0;
                        string win = failed ? "" : AutoShotAfterStart(before);
                        result = sp.HasExited ? "програма вже завершилась (код " + sp.ExitCode + ")" + win : "запущено (працює у фоні)" + win;
                        return !failed;
                    }
                case "delete_file":
                    File.Delete(SafePath(c.Arg("path")));
                    result = "видалено";
                    return true;
            }
            result = "невідомий інструмент «" + c.Name + "»";
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                      or InvalidOperationException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException)
        {
            result = "помилка: " + e.Message;
            return false;
        }
    }

    static bool Skip(string rel) =>
        rel.StartsWith(".git", StringComparison.OrdinalIgnoreCase) || rel.Contains("node_modules") || rel.Contains("__pycache__") ||
        rel.StartsWith("bin\\", StringComparison.OrdinalIgnoreCase) || rel.StartsWith("obj\\", StringComparison.OrdinalIgnoreCase) ||
        rel.StartsWith(".venv", StringComparison.OrdinalIgnoreCase);

    static void AddToolsToPath(ProcessStartInfo psi)
    {
        // adb і fastboot доступні в командах агента, якщо встановлені
        if (DeviceScanner.ToolsDir is { } tools) psi.Environment["PATH"] = tools + ";" + Environment.GetEnvironmentVariable("PATH");
        psi.Environment["PYTHONUNBUFFERED"] = "1";
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
    }

    // Схоже, що команда підняла сервер і чекає запитів (тоді вона сама ніколи не завершиться).
    static readonly Regex ServerLike = new(@"Serving HTTP|Running on|[Ll]istening|localhost:\d+|127\.0\.0\.1:\d+|0\.0\.0\.0:\d+|ready in|Local:\s+http|started server|Press CTRL\+C|Ctrl\+C to (quit|stop)",
                                           RegexOptions.Compiled);

    bool RunCommand(string command, out string result)
    {
        var psi = new ProcessStartInfo("cmd.exe", "/d /s /c \"chcp 65001 >nul & " + command + "\"")
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        AddToolsToPath(psi);
        var output = new StringBuilder();
        var outDone = new ManualResetEventSlim(false);
        var errDone = new ManualResetEventSlim(false);
        var p = new Process { StartInfo = psi };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); else outDone.Set(); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); else errDone.Set(); };
        p.Start();
        proc = p;
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        string Text()
        {
            string t;
            lock (output) t = output.ToString().Trim();
            return t.Length > 6000 ? "…" + t[^6000..] : t;
        }
        var sw = Stopwatch.StartNew();
        bool finished = false, server = false;
        while (sw.Elapsed.TotalSeconds < 120)
        {
            if (p.WaitForExit(500)) { finished = true; break; }
            if (cancel) break;
            if (sw.Elapsed.TotalSeconds > 4 && ServerLike.IsMatch(Text())) { server = true; break; }
        }
        proc = null;
        if (server)
        {
            lock (started) started.Add(p);
            result = Text() + "\n[команда працює у фоні як сервер — не чекаю її завершення. Наступного разу для серверів використовуй start_program]";
            return true;
        }
        if (finished)
        {
            outDone.Wait(3000);
            errDone.Wait(1000);
            string o = Text();
            int code = p.ExitCode;
            p.Dispose();
            result = (o.Length > 0 ? o : "(без виводу)") + "\n[код виходу " + code + "]";
            return code == 0;
        }
        KillTree(p);
        p.WaitForExit(2000);
        string ot = Text();
        p.Dispose();
        result = (ot.Length > 0 ? ot + "\n" : "") + (cancel ? "команду зупинено"
            : "команда працювала довше 2 хвилин і була зупинена. Якщо це сервер чи програма, яка не завершується сама, — запускай її через start_program");
        return false;
    }

    // ── скріншоти ──

    void AddShot(string b64) => pendingShot = b64;

    static string? FindBrowser()
    {
        string? env = Environment.GetEnvironmentVariable("OPENFORGE_BROWSER");
        if (!string.IsNullOrEmpty(env) && File.Exists(env)) return env;
        var dirs = new[]
        {
            Environment.GetEnvironmentVariable("ProgramFiles(x86)"), Environment.GetEnvironmentVariable("ProgramFiles"),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        };
        foreach (string rel in new[] { @"Microsoft\Edge\Application\msedge.exe", @"Google\Chrome\Application\chrome.exe" })
            foreach (string? d in dirs)
                if (!string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d, rel))) return Path.Combine(d, rel);
        return null;
    }

    bool ShotPage(string target, string widthArg, out string result)
    {
        string? browser = FindBrowser();
        if (browser == null) { result = "не знайдено Microsoft Edge чи Chrome для скріншота"; return false; }
        string url = target.Trim();
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            string path = SafePath(url);
            if (!File.Exists(path)) { result = "файл не знайдено: " + target; return false; }
            url = new Uri(path).AbsoluteUri;
        }
        if (!int.TryParse(widthArg.Trim('"'), out int width) || width < 320 || width > 2560) width = 1280;
        int height = width <= 500 ? 844 : 800;
        string png = Path.Combine(Path.GetTempPath(), "openforge_shot_" + Guid.NewGuid().ToString("N") + ".png");
        string profile = Path.Combine(Path.GetTempPath(), "openforge_browser");
        var psi = new ProcessStartInfo(browser, "--headless=new --disable-gpu --hide-scrollbars --no-first-run --user-data-dir=\"" + profile +
            "\" --window-size=" + width + "," + height + " --screenshot=\"" + png + "\" \"" + url + "\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        using (var p = Process.Start(psi)!)
        {
            p.ErrorDataReceived += (_, _) => { };
            p.OutputDataReceived += (_, _) => { };
            p.BeginErrorReadLine();
            p.BeginOutputReadLine();
            if (!p.WaitForExit(45000)) KillTree(p);
        }
        string? b64 = File.Exists(png) ? FromFile(png) : null;
        try { File.Delete(png); } catch (IOException) { }
        if (b64 == null) { result = "не вдалося зробити скріншот " + target; return false; }
        AddShot(b64);
        result = "скріншот зроблено (" + width + "×" + height + ") і показано користувачу" + (ModelSeesImages ? "; зображення надіслано тобі наступним повідомленням" : "");
        return true;
    }

    static string? FromFile(string path) => AgentNative.FromFile(path);

    // ── цикл ──

    /// <summary>Виконати завдання. Блокує надовго — викликати з фонового потоку.</summary>
    public async Task RunAsync(string task, IReadOnlyList<string>? images, CancellationToken ct)
    {
        cancel = false;
        using var reg = ct.Register(() =>
        {
            cancel = true;
            if (proc is { } p) KillTree(p);
        });
        ResetChecks();
        Directory.CreateDirectory(root);
        RememberUserWindows();

        var settings = SettingsStore.Current;
        var options = new ChatOptions { ContextSize = settings.ContextSize, Temperature = Math.Min(settings.Temperature, 0.5) };

        string system = "You are a coding agent working on the user's Windows computer inside ONE project folder. " +
            "Use the tools to actually create and edit files and run commands — do not just print code. " +
            "Paths are relative to the project folder. Work step by step, check results, and when the task is finished " +
            "reply with a short summary of what you did, in the user's language (Ukrainian by default).\n" +
            "After you build or change a web page, call screenshot_page to check how it looks" + (ModelSeesImages ? " and fix what looks wrong" : "") + ". " +
            "For a desktop app, use start_program and then screenshot_window.\nProject folder: " + root;
        system += FullProjectRules + ExistingProject();

        var messages = new List<ChatTurn> { new("system", system) };
        messages.AddRange(history);
        messages.Add(new ChatTurn("user", ContinueTask(task)) { Images = images is { Count: > 0 } ? images : null });
        history.Add(new ChatTurn("user", task));

        int loops = 0;
        for (int step = 0; step < MaxSteps; step++)
        {
            ct.ThrowIfCancellationRequested();
            var content = new StringBuilder();
            var calls = new List<ToolCall>();
            bool thinking = false, looped = false;
            await foreach (var chunk in OllamaChat.StreamAsync(Model, messages, options, Tools, ct).ConfigureAwait(false))
            {
                if (chunk.Thinking is { Length: > 0 } && !thinking)
                {
                    thinking = true;
                    ThinkingChanged?.Invoke(true);
                }
                if (chunk.Content is { Length: > 0 } text)
                {
                    if (thinking) { thinking = false; ThinkingChanged?.Invoke(false); }
                    content.Append(text);
                    TextReceived?.Invoke(text);
                }
                if (chunk.ToolCalls is { Count: > 0 } tc) calls.AddRange(tc);
                if (chunk.Done && !chunk.Looped)
                {
                    // Ollama рахує весь запит разом; інструкцію й інструменти оцінюємо за довжиною (≈ 4 символи на токен).
                    int instruction = system.Length / 4, tools = Tools.ToJsonString().Length / 4;
                    MemoryUsed?.Invoke(instruction, tools, Math.Max(0, chunk.PromptTokens + chunk.AnswerTokens - instruction - tools));
                }
                if (chunk.Looped)
                {
                    // Модель зациклилась: обрізати повтори в тексті й на екрані.
                    string cleaned = RepetitionGuard.TrimLoop(content.ToString());
                    content.Clear().Append(cleaned);
                    TextReset?.Invoke(cleaned);
                    looped = true;
                    loops++;
                    Notice?.Invoke(loops >= 2
                        ? "Модель знову почала повторюватися — агента зупинено. Спробуй модель для коду (наприклад, Qwen 2.5 Coder 7B)."
                        : "Модель почала повторювати одне й те саме — зупинив її і прошу продовжити по суті.");
                }
            }
            if (thinking) ThinkingChanged?.Invoke(false);
            if (loops >= 2)
            {
                history.Add(new ChatTurn("assistant", StripThink(content.ToString()).Trim() is { Length: > 0 } t ? t : "(зупинено)"));
                TrimHistory();
                return;
            }

            string said = StripThink(content.ToString()).Trim();
            messages.Add(new ChatTurn("assistant", said) { ToolCalls = calls.Count > 0 ? calls : null });

            if (looped && calls.Count == 0)
            {
                // Після зациклення — одна спроба повернути модель до справи.
                messages.Add(new ChatTurn("user", "Ти почав повторювати один і той самий текст. Не повторюйся. " +
                    "Зроби наступний конкретний крок інструментом або коротко підсумуй, що вже зроблено."));
                continue;
            }

            if (calls.Count == 0)
            {
                // Заглушки замість коду чи неперевірений проєкт — повернути модель до роботи (по одному разу).
                string? more = BeforeFinish(out string? note);
                if (more == null || step >= MaxSteps - 2)
                {
                    history.Add(new ChatTurn("assistant", said.Length > 0 ? said : "(готово)"));
                    TrimHistory();
                    return;
                }
                Notice?.Invoke(note ?? "");
                messages.Add(new ChatTurn("user", more));
                continue;
            }

            foreach (var call in calls)
            {
                ct.ThrowIfCancellationRequested();
                // У назві кроку — шлях відносно проєкту: «hello.py», а не «C:\Users\…\hello.py».
                var shown = new AgentStep(call.Name, Relative(Describe(call)));
                StepStarted?.Invoke(shown);
                bool ok;
                string result;
                if (NeedsConfirm(call.Name) && !await Confirm(call.Name, shown.Title).ConfigureAwait(false))
                {
                    ok = false;
                    result = "користувач не дозволив цю дію";
                }
                else ok = Execute(call, out result);
                ct.ThrowIfCancellationRequested();

                string first = result.Trim();
                int nl = first.IndexOf('\n');
                if (nl >= 0) first = first[..nl];
                if (first.Length > 140) first = first[..140] + "…";
                shown.Ok = ok;
                shown.Summary = first;
                shown.Detail = Cap(!ok ? result : call.Name switch
                {
                    "create_file" => call.Arg("content"),
                    "run_command" or "start_program" => "> " + call.Arg("command") + (result.Trim().Length > 0 ? "\n" + result.Trim() : ""),
                    _ => result,
                }, 8000);
                shown.Image = pendingShot;
                StepFinished?.Invoke(shown);
                NoteTool(call.Name);

                messages.Add(new ChatTurn("tool", result) { ToolName = call.Name });
                if (pendingShot != null && ModelSeesImages)
                    messages.Add(new ChatTurn("user", "Ось скріншот результату (" + shown.Title + "). Перевір, чи все виглядає правильно.") { Images = [pendingShot] });
                pendingShot = null;
            }
        }
        history.Add(new ChatTurn("assistant", "(зупинився на ліміті кроків)"));
        Notice?.Invoke("Зупинився: досягнуто ліміту кроків (" + MaxSteps + "). Зроблене збережено в папці — напиши «продовжуй», і агент продовжить з того місця.");
    }

    void TrimHistory()
    {
        // Лише текст завдань і підсумків — щоб пам'ять розмови не переповнювалась.
        while (history.Count > 20) history.RemoveAt(0);
    }

    static string Cap(string s, int max)
    {
        s = s.Replace("\r\n", "\n").TrimEnd();
        return s.Length > max ? s[..max] + "\n… (обрізано, ще " + (s.Length - max) + " символів)" : s;
    }

    static string StripThink(string s)
    {
        int a;
        while ((a = s.IndexOf("<think>", StringComparison.Ordinal)) >= 0)
        {
            int b = s.IndexOf("</think>", a, StringComparison.Ordinal);
            s = b < 0 ? s[..a] : s[..a] + s[(b + 8)..];
        }
        return s;
    }

    // ── повний проєкт ──

    // Заглушки замість коду: «...», «// ...», «тут ваш код», «rest of the code» тощо.
    static readonly Regex Stub = new(
        @"^[ \t]*(?:(?://|#|--|;|')[ \t]*)?(?:\.\.\.|…)[ \t]*$" +
        @"|^[ \t]*/\*[ \t]*(?:\.\.\.|…)[ \t]*\*/[ \t]*$" +
        @"|^[ \t]*<!--[ \t]*(?:\.\.\.|…)[ \t]*-->[ \t]*$" +
        @"|your code here|rest of (?:the )?(?:code|implementation|file)|(?:same|existing|previous) code|implement (?:this|me|here|the rest)" +
        @"|add (?:your|more|the) (?:code|logic|implementation)|code goes here|remaining (?:code|methods|functions)" +
        @"|тут (?:ваш|твій|буде) код|решта коду|(?:додайте|допишіть|реалізуйте) (?:свій|ваш|тут|самостійно|решту)|аналогічно для|і так далі для" +
        @"|TODO:?\s*(?:implement|реаліз|допис|додати)",
        RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

    readonly Dictionary<string, string> stubFiles = new(StringComparer.OrdinalIgnoreCase);
    int lastWrite = -1, lastCheck = -1, stepNo;
    bool askedCheck, askedStubs;

    void ResetChecks()
    {
        stubFiles.Clear();
        lastWrite = lastCheck = -1;
        stepNo = 0;
        askedCheck = askedStubs = false;
        pendingShot = null;
        shotHwnd = IntPtr.Zero;
    }

    string CheckStubs(string path, string content)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".md" or ".txt" or ".log" or ".csv") { stubFiles.Remove(path); return ""; }
        var lines = new List<string>();
        foreach (Match m in Stub.Matches(content))
        {
            int ln = 1;
            for (int i = 0; i < m.Index; i++) if (content[i] == '\n') ln++;
            string line = m.Value.Trim();
            lines.Add("рядок " + ln + ": «" + (line.Length > 50 ? line[..50] + "…" : line) + "»");
            if (lines.Count >= 5) break;
        }
        if (lines.Count == 0) { stubFiles.Remove(path); return ""; }
        stubFiles[path] = string.Join("; ", lines);
        return "\nУВАГА: у файлі заглушки замість коду (" + stubFiles[path] + "). Користувачу потрібен повністю робочий проєкт — перепиши файл цілком, без пропусків і «...».";
    }

    void NoteTool(string name)
    {
        stepNo++;
        if (name is "create_file" or "delete_file") lastWrite = stepNo;
        else if (name is "run_command" or "start_program" or "screenshot_page" or "screenshot_window" or "window_action") lastCheck = stepNo;
    }

    string? BeforeFinish(out string? note)
    {
        note = null;
        if (stubFiles.Count > 0 && !askedStubs)
        {
            askedStubs = true;
            var sb = new StringBuilder("Ще не готово: у цих файлах заглушки замість коду:");
            foreach (var kv in stubFiles) sb.Append("\n- ").Append(kv.Key).Append(" (").Append(kv.Value).Append(')');
            sb.Append("\nПерепиши кожен з них повністю, з усім кодом, потім перевір, що проєкт запускається, і тоді коротко підсумуй.");
            note = "У файлах лишились заглушки замість коду — агент дописує їх повністю.";
            return sb.ToString();
        }
        if (lastWrite > lastCheck && !askedCheck)
        {
            askedCheck = true;
            note = "Проєкт ще не перевірено — агент запускає його й виправляє помилки.";
            return "Перш ніж завершити: ти ще не перевірив проєкт після останніх змін. Запусти його — run_command для скриптів і тестів, " +
                   "start_program для програми з вікном (потім window_action, щоб натиснути головні кнопки), screenshot_page для сайту. " +
                   "Виправ помилки, які побачиш, і тоді коротко підсумуй, що зроблено й як це запустити.";
        }
        return null;
    }

    string ExistingProject()
    {
        try
        {
            var sb = new StringBuilder();
            int n = 0;
            foreach (string f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                string rel = f[root.Length..].TrimStart('\\', '/');
                if (Skip(rel)) continue;
                long len = new FileInfo(f).Length;
                sb.Append("\n- ").Append(rel).Append(" (").Append(len < 1024 ? len + " B" : (len / 1024) + " KB").Append(')');
                if (++n >= 150) { sb.Append("\n- …"); break; }
            }
            if (n == 0) return "";
            return "\n\nTHE PROJECT FOLDER ALREADY HAS FILES (earlier work on this project):" + sb +
                   "\nContinue THIS project: read the files you need (read_file) and change them in place. Do NOT start over and do NOT create " +
                   "copies like final_app.ps1, new_app.ps1, app_v2.ps1 or app_fixed.ps1 — edit the existing file instead.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return ""; }
    }

    static readonly Regex ContinueWord = new(@"^\s*(продовж\w*|далі|давай далі|ще|continue|go on|keep going|дороби\w*|доробляй)[\s.!]*$", RegexOptions.IgnoreCase);

    static string ContinueTask(string task)
    {
        if (!ContinueWord.IsMatch(task)) return task;
        return task + "\n\n(Продовжуй роботу над цим самим проєктом з того місця, де зупинився минулого разу — дивись історію розмови й файли в папці. " +
               "Спершу коротко перевір, що вже зроблено й чого бракує, потім допиши незавершене в існуючих файлах, запусти й перевір. Нових копій файлів не створюй.)";
    }

    static readonly Regex CopyMark = new(@"^(final|new|fixed|updated|improved|complete|full|working|copy)[_\- ]+|[_\- ]+(final|new|fixed|updated|improved|complete|full|working|copy|v\d+|\d+)$|\s*\(\d+\)$", RegexOptions.IgnoreCase);

    static string BaseName(string name)
    {
        string b = Path.GetFileNameWithoutExtension(name), prev;
        do { prev = b; b = CopyMark.Replace(b, ""); } while (b != prev && b.Length > 0);
        return b.ToLowerInvariant();
    }

    string? SimilarFile(string full)
    {
        try
        {
            string? dir = Path.GetDirectoryName(full);
            string ext = Path.GetExtension(full);
            if (dir == null || !Directory.Exists(dir)) return null;
            string b = BaseName(full);
            if (b.Length == 0) return null;
            foreach (string f in Directory.GetFiles(dir, "*" + ext))
                if (!string.Equals(f, full, StringComparison.OrdinalIgnoreCase) && BaseName(f) == b)
                    return f[root.Length..].TrimStart('\\', '/');
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }

    const string FullProjectRules =
        "\n\nRULES FOR A COMPLETE PROJECT (the user wants a finished, working project, not an example):\n" +
        "- Write EVERY file in full with create_file. Never use placeholders like \"...\", \"// rest of the code\", \"TODO: implement\", " +
        "\"your code here\" or \"similar for the other cases\". If a file is long, still write all of it.\n" +
        "- Implement every feature the user asked for; do not leave buttons, menus or functions that do nothing.\n" +
        "- Create everything needed to run it: dependencies file (requirements.txt / package.json), a README with how to run, sample data if needed.\n" +
        "- Then CHECK it: run scripts and tests with run_command; start programs with a window via start_program (you get a screenshot and " +
        "the list of its buttons), press the main buttons with window_action and look at the result; check web pages with screenshot_page.\n" +
        "- If something fails, fix it and check again. Only then write a short summary: what was made and how to run it.";
}
