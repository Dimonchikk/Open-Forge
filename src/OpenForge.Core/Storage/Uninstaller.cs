// Open Forge — повне видалення: програма й усі її дані, моделі Ollama і сама Ollama.
// Видаляти файли запущеної програми не можна, тому все робить маленький скрипт PowerShell у %TEMP%:
// він чекає, поки Open Forge закриється, зупиняє Ollama, запускає офіційний деінсталятор Ollama,
// видаляє папки, ярлики, записи в реєстрі й змінну OLLAMA_MODELS, а потім видаляє сам себе.
using System.Diagnostics;
using System.Text;
using OpenForge.Core.Ollama;

namespace OpenForge.Core.Storage;

/// <summary>Що саме видаляти й скільки це займає.</summary>
public sealed class UninstallPlan
{
    /// <summary>Програма, чати, налаштування, навички, знання, промти, ярлики.</summary>
    public List<string> AppFolders { get; } = [];
    public List<string> AppFiles { get; } = [];
    public long AppBytes { get; set; }

    /// <summary>Усі папки з моделями Ollama (у папці даних і поза нею).</summary>
    public List<string> ModelFolders { get; } = [];
    public long ModelBytes { get; set; }

    /// <summary>Папки Ollama (програма, налаштування, журнали) і її деінсталятор, якщо є.</summary>
    public List<string> OllamaFolders { get; } = [];
    public string? OllamaUninstaller { get; set; }
    public long OllamaBytes { get; set; }
}

public static class Uninstaller
{
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenForge";

    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string Profile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>Зібрати план (рахує розміри — викликати у фоні).</summary>
    public static UninstallPlan Plan()
    {
        var plan = new UninstallPlan();

        // ── Програма й дані ──
        foreach (string dir in new[] { DataLocation.Current, AppPaths.Home, AppPaths.Legacy, AppPaths.Install })
            AddUnique(plan.AppFolders, dir);
        string? exe = Environment.ProcessPath;
        if (exe != null && !plan.AppFolders.Any(f => IsInside(exe, f))) plan.AppFiles.Add(exe);
        foreach (string link in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Open Forge.lnk"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Open Forge.lnk"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Open Forge.lnk"),
                 })
            if (File.Exists(link)) plan.AppFiles.Add(link);

        // ── Моделі ──
        AddUnique(plan.ModelFolders, Path.Combine(DataLocation.Current, "models"));
        foreach (string f in DataLocation.ForeignModelFolders()) AddUnique(plan.ModelFolders, f);
        AddUnique(plan.ModelFolders, DataLocation.OllamaModelsFolder);

        // ── Ollama ──
        string? app = OllamaService.FindApp(out _);
        if (app != null && Path.GetDirectoryName(app) is { } appDir && !IsSystemFolder(appDir))
        {
            AddUnique(plan.OllamaFolders, appDir);
            string unins = Path.Combine(appDir, "unins000.exe");
            if (File.Exists(unins)) plan.OllamaUninstaller = unins;
        }
        foreach (string dir in new[]
                 {
                     OllamaInstaller.DataDir,
                     Path.Combine(Local, "Programs", "Ollama"),
                     Path.Combine(Local, "Ollama"),          // журнали й налаштування значка в треї
                     Path.Combine(Profile, ".ollama"),       // ключі й історія (і моделі за замовчуванням)
                 })
            AddUnique(plan.OllamaFolders, dir);

        plan.AppFolders.RemoveAll(f => !Directory.Exists(f));
        plan.ModelFolders.RemoveAll(f => !Directory.Exists(f));
        plan.OllamaFolders.RemoveAll(f => !Directory.Exists(f));

        // Розміри: папка моделей усередині папки даних не рахується двічі.
        plan.ModelBytes = plan.ModelFolders.Sum(DataLocation.SizeOf);
        plan.OllamaBytes = plan.OllamaFolders.Sum(f => SizeWithout(f, plan.ModelFolders));
        plan.AppBytes = plan.AppFolders.Sum(f => SizeWithout(f, plan.ModelFolders.Concat(plan.OllamaFolders)))
                        + plan.AppFiles.Sum(f => new FileInfo(f).Length);
        return plan;
    }

    static long SizeWithout(string folder, IEnumerable<string> inner) =>
        DataLocation.SizeOf(folder) - inner.Where(i => IsInside(i, folder) && !Same(i, folder)).Sum(DataLocation.SizeOf);

    /// <summary>
    /// Запустити видалення. Після виклику програму треба одразу закрити: скрипт чекає, поки вона завершиться.
    /// Повертає текст помилки або null.
    /// </summary>
    public static string? Start(UninstallPlan plan, bool app, bool models, bool ollama)
    {
        var remove = new List<string>();    // папки цілком
        var keep = new List<string>();      // що лишити всередині папок, які видаляються
        var files = new List<string>();

        if (models) remove.AddRange(plan.ModelFolders); else keep.AddRange(plan.ModelFolders);
        if (ollama) remove.AddRange(plan.OllamaFolders); else keep.AddRange(plan.OllamaFolders);
        if (app) { remove.AddRange(plan.AppFolders); files.AddRange(plan.AppFiles); }

        // Ніколи не видаляємо корінь диска, папку користувача, Windows чи Program Files.
        remove = remove.Where(f => !IsSystemFolder(f)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (remove.Count == 0 && files.Count == 0) return "Нічого не обрано.";

        var ps = new StringBuilder();
        ps.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
        ps.AppendLine($"Wait-Process -Id {Environment.ProcessId} -Timeout 60");
        ps.AppendLine("Get-Process -Name 'ollama app','ollama','ollama_llama_server' | Stop-Process -Force");
        ps.AppendLine("Start-Sleep -Seconds 1");
        if (ollama && plan.OllamaUninstaller != null)
            ps.AppendLine($"Start-Process -FilePath {Q(plan.OllamaUninstaller)} -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -Wait");

        // Що лишити: перелік, щоб функція видалення його обходила.
        ps.AppendLine("$keep = @(" + string.Join(",", keep.Select(Q)) + ")");
        ps.AppendLine("""
            function Remove-Tree([string]$dir) {
                if (-not (Test-Path -LiteralPath $dir)) { return }
                $inner = $keep | Where-Object { $_.StartsWith($dir.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) }
                if (-not $inner) { Remove-Item -LiteralPath $dir -Recurse -Force; return }
                foreach ($item in Get-ChildItem -LiteralPath $dir -Force) {
                    $path = $item.FullName
                    $isKept = $keep | Where-Object { $_ -ieq $path }
                    $holdsKept = $keep | Where-Object { $_.StartsWith($path.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) }
                    if ($isKept) { continue }
                    if ($holdsKept) { Remove-Tree $path } else { Remove-Item -LiteralPath $path -Recurse -Force }
                }
            }
            """);
        foreach (string dir in remove) ps.AppendLine($"Remove-Tree {Q(dir)}");
        foreach (string file in files) ps.AppendLine($"Remove-Item -LiteralPath {Q(file)} -Force");

        // Реєстр і змінні середовища.
        if (app)
            ps.AppendLine($"Remove-Item -LiteralPath {Q(@"HKCU:\" + UninstallKey)} -Recurse -Force");
        if (models || ollama)
            ps.AppendLine("[Environment]::SetEnvironmentVariable('OLLAMA_MODELS', $null, 'User')");
        if (ollama)
        {
            ps.AppendLine($"Remove-Item -LiteralPath {Q(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Ollama.lnk"))} -Force");
            // Прибрати з PATH користувача шляхи до видаленої Ollama.
            ps.AppendLine("$gone = @(" + string.Join(",", plan.OllamaFolders.Select(Q)) + ")");
            ps.AppendLine("""
                $path = [Environment]::GetEnvironmentVariable('Path', 'User')
                if ($path) {
                    $left = $path.Split(';') | Where-Object { $p = $_.TrimEnd('\'); $_ -and -not ($gone | Where-Object { $p -ieq $_.TrimEnd('\') }) }
                    [Environment]::SetEnvironmentVariable('Path', ($left -join ';'), 'User')
                }
                """);
        }
        ps.AppendLine("Remove-Item -LiteralPath $PSCommandPath -Force");

        try
        {
            string script = Path.Combine(Path.GetTempPath(), $"openforge-uninstall-{Environment.ProcessId}.ps1");
            File.WriteAllText(script, ps.ToString(), new UTF8Encoding(true));   // BOM — щоб PowerShell 5 правильно читав кирилицю
            var psi = new ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetTempPath(),   // не в папці, яку видаляємо
            };
            Process.Start(psi)?.Dispose();
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return e.Message;
        }
    }

    /// <summary>Рядок для PowerShell в одинарних лапках (лапки всередині подвоюються).</summary>
    static string Q(string s) => "'" + s.Replace("'", "''") + "'";

    static void AddUnique(List<string> list, string path)
    {
        string full;
        try { full = Path.GetFullPath(path).TrimEnd('\\'); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return; }
        if (!list.Any(p => Same(p, full))) list.Add(full);
    }

    static bool Same(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    static bool IsInside(string path, string parent) =>
        (Path.GetFullPath(path).TrimEnd('\\') + "\\").StartsWith(Path.GetFullPath(parent).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Корінь диска, папка користувача, Windows, Program Files, Документи, Робочий стіл тощо — не чіпаємо.</summary>
    static bool IsSystemFolder(string folder)
    {
        string full;
        try { full = Path.GetFullPath(folder).TrimEnd('\\'); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return true; }
        if (full.Length <= 3) return true;   // «D:» чи «D:\»
        foreach (var special in new[]
                 {
                     Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.Windows, Environment.SpecialFolder.ProgramFiles,
                     Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData,
                     Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.DesktopDirectory,
                     Environment.SpecialFolder.Programs, Environment.SpecialFolder.Startup,
                 })
        {
            string s = Environment.GetFolderPath(special);
            if (s.Length > 0 && Same(full, s)) return true;
        }
        string programs = Path.Combine(Local, "Programs");
        return Same(full, programs) || Same(full, Path.GetTempPath());
    }
}
