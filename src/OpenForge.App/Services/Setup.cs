// Open Forge — встановлення: завантажений OpenForge.exe (чи OpenForge-setup.exe) при першому запуску відкриває
// вікно встановлення. Користувач обирає ОДНУ папку — у ній житимуть і програма, і моделі, і чати, і все інше:
//   D:\Open Forge\OpenForge.exe, …\models, …\chats, …\skills, …\knowledge, …\prompts, settings.json
// Далі: копіюємо себе туди, переносимо дані (і за бажанням вже завантажені моделі Ollama), робимо ярлики
// й запис у «Програми та компоненти» Windows. Права адміністратора не потрібні — усе в межах користувача.
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using Microsoft.Win32;
using OpenForge.Core.Ollama;
using OpenForge.Core.Storage;

namespace OpenForge.App.Services;

public static class Setup
{
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\OpenForge";
    public const string ExeName = "OpenForge.exe";

    /// <summary>Версія цього файлу, наприклад «2.13».</summary>
    public static string Version
    {
        get
        {
            string? v = Environment.ProcessPath is { } p ? FileVersionInfo.GetVersionInfo(p).ProductVersion : null;
            v ??= typeof(Setup).Assembly.GetName().Version?.ToString(2);
            int plus = v?.IndexOf('+') ?? -1;
            return plus > 0 ? v![..plus] : v ?? "";
        }
    }

    /// <summary>Куди Open Forge 2.13+ уже встановлено (з реєстру), або null. Стара 2.x у Programs\OpenForge не рахується.</summary>
    public static string? InstalledFolder
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
                if (key?.GetValue("InstallLocation") is not string dir || dir.Length == 0) return null;
                if (Same(dir, AppPaths.Install)) return null;   // це стара версія 2.x — її місце не пропонуємо
                return File.Exists(Path.Combine(dir, ExeName)) ? dir : null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
        }
    }

    /// <summary>Чи цей файл — уже встановлена програма (тоді вікно встановлення не показуємо).</summary>
    public static bool IsInstalledCopy
    {
        get
        {
            if (Environment.ProcessPath is not { } exe || Path.GetDirectoryName(exe) is not { } dir) return false;
            if (InstalledFolder is { } installed && Same(dir, installed)) return true;
            // Реєстр могли почистити — але програма лежить у своїй папці даних: вважаємо встановленою.
            return DataLocation.IsChosen && Same(dir, DataLocation.Current);
        }
    }

    /// <summary>Папка, яку пропонуємо: де вже встановлено → де вже лежать дані → диск з найбільшим запасом місця.</summary>
    public static string SuggestFolder()
    {
        if (InstalledFolder is { } installed) return installed;
        if (DataLocation.IsChosen) return DataLocation.Current;
        try
        {
            string systemRoot = Path.GetPathRoot(Environment.SystemDirectory)!;
            long systemFree = DataLocation.FreeSpace(systemRoot);
            var best = DriveInfo.GetDrives()
                .Where(d => d.DriveType == DriveType.Fixed && d.IsReady && !d.Name.Equals(systemRoot, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(d => d.AvailableFreeSpace)
                .FirstOrDefault();
            if (best != null && best.AvailableFreeSpace > Math.Max(systemFree * 3 / 2, 40L << 30))
                return Path.Combine(best.RootDirectory.FullName, "Open Forge");
        }
        catch (IOException) { }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Open Forge");
    }

    /// <summary>Чи це оновлення (програма вже стоїть у цій папці).</summary>
    public static bool IsUpdate(string folder) => File.Exists(Path.Combine(folder, ExeName));

    /// <summary>
    /// Встановити (або оновити) у <paramref name="folder"/>. Повертає шлях до встановленого OpenForge.exe.
    /// Ollama на час перенесення моделей зупиняється й потім запускається знову.
    /// </summary>
    public static async Task<string> InstallAsync(string folder, bool adoptModels, bool desktopShortcut,
        IProgress<(string Status, double Percent)> progress, CancellationToken ct)
    {
        folder = Path.GetFullPath(folder).TrimEnd('\\');
        string self = Environment.ProcessPath ?? throw new IOException("Не вдалося визначити, звідки запущено програму.");
        string target = Path.Combine(folder, ExeName);
        Directory.CreateDirectory(folder);

        // 1. Закрити вже відкриту Open Forge (оновлення) — інакше її файл зайнятий.
        progress.Report(("Закриваю відкриту Open Forge…", 0));
        await Task.Run(CloseOtherCopies, ct);

        // 2. Дані: перенести туди, де вони лежали раніше, у нову папку (або запам'ятати нову папку).
        bool modelsInData = DataLocation.IsChosen && Same(DataLocation.OllamaModelsFolder, Path.Combine(DataLocation.Current, "models"));
        bool moveData = DataLocation.IsChosen && !Same(DataLocation.Current, folder);
        bool touchesModels = adoptModels || (moveData && modelsInData);
        bool ollamaWasRunning = Process.GetProcessesByName("ollama app").Length + Process.GetProcessesByName("ollama").Length > 0;
        if (touchesModels)
        {
            progress.Report(("Зупиняю Ollama на час перенесення моделей…", 0));
            await Task.Run(OllamaService.Stop, ct);
        }

        var move = new Progress<MoveProgress>(p => progress.Report((
            p.File.Length > 0 ? "Переношу: " + p.File : "Переношу файли…", p.Percent)));
        await Task.Run(async () =>
        {
            if (!DataLocation.IsChosen)
                await DataLocation.ChooseAsync(folder, adoptModels, move, ct);
            else
            {
                if (moveData) await DataLocation.MoveAsync(folder, move, ct);
                if (adoptModels) await DataLocation.AdoptOllamaModelsAsync(move, ct);
            }
        }, ct);

        // 3. Сама програма.
        if (!Same(self, target))
        {
            progress.Report(("Копіюю програму…", 100));
            await CopyWithRetryAsync(self, target, ct);
        }

        // 4. Ярлики й запис у «Програми та компоненти».
        progress.Report(("Створюю ярлики…", 100));
        CreateShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Open Forge.lnk"), target, folder);
        string desktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Open Forge.lnk");
        if (desktopShortcut) CreateShortcut(desktop, target, folder);
        else if (File.Exists(desktop)) File.Delete(desktop);
        Register(folder, target);

        if (touchesModels && ollamaWasRunning) OllamaService.Start();
        progress.Report(("Готово", 100));
        return target;
    }

    static void CloseOtherCopies()
    {
        int me = Environment.ProcessId;
        foreach (var p in Process.GetProcessesByName("OpenForge"))
            using (p)
            {
                if (p.Id == me) continue;
                try
                {
                    p.CloseMainWindow();
                    if (!p.WaitForExit(5000)) { p.Kill(); p.WaitForExit(3000); }
                }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
    }

    static async Task CopyWithRetryAsync(string from, string to, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                string part = to + ".new";
                File.Copy(from, part, true);
                File.Move(part, to, true);
                return;
            }
            catch (IOException) when (attempt < 20)
            {
                await Task.Delay(500, ct);   // старий файл ще відпускає щойно закрита програма
            }
        }
    }

    static void Register(string folder, string exe)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "Open Forge");
        key.SetValue("DisplayIcon", exe);
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", "Дмитро Бричнік");
        key.SetValue("InstallLocation", folder);
        key.SetValue("UninstallString", "\"" + exe + "\" /uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
    }

    static bool Same(string a, string b)
    {
        try
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    // ── Ярлик .lnk через IShellLink (без сторонніх бібліотек) ──

    static void CreateShortcut(string lnk, string exe, string workDir)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(lnk)!);
            var link = (IShellLinkW)new ShellLink();
            link.SetPath(exe);
            link.SetWorkingDirectory(workDir);
            link.SetDescription("Open Forge — нейромережі на твоєму ПК");
            link.SetIconLocation(exe, 0);
            ((IPersistFile)link).Save(lnk, false);
            Marshal.ReleaseComObject(link);
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or InvalidCastException)
        {
            // Без ярлика програма все одно працює — не зупиняємо встановлення.
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLink { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, int fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, int dwReserved);
        void Resolve(IntPtr hwnd, int fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }
}
