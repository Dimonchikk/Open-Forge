// Open Forge — запуск, зупинка й перезапуск Ollama (кнопка Ollama на панелі інструментів) і стеження за її станом.
using System.Diagnostics;

namespace OpenForge.Core.Ollama;

/// <summary>Стан Ollama для кнопки й крапки статусу.</summary>
public enum OllamaState
{
    /// <summary>Ще не перевіряли.</summary>
    Unknown,
    /// <summary>Сервер відповідає.</summary>
    Running,
    /// <summary>Запускаємо — чекаємо відповіді.</summary>
    Starting,
    /// <summary>Встановлена, але не запущена.</summary>
    Stopped,
    /// <summary>Не встановлена на цьому ПК.</summary>
    NotInstalled,
}

public static class OllamaService
{
    public const string DownloadUrl = "https://ollama.com/download/windows";   // сторінка для ручного встановлення

    /// <summary>
    /// Знайти Ollama: «ollama app.exe» (значок біля годинника, сам запускає сервер) або ollama.exe.
    /// null — Ollama не встановлена.
    /// </summary>
    public static string? FindApp(out bool tray)
    {
        tray = false;
        var dirs = new List<string>
        {
            OllamaInstaller.TargetDir, // куди Open Forge ставить Ollama (обрана папка або папка даних)
            OllamaInstaller.DataDir,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama"),
            Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files", "Ollama"),
        };
        // PATH процесу міг застаріти (Ollama щойно встановили) — дивимось і свіжий PATH користувача з реєстру.
        string pathVar = (Environment.GetEnvironmentVariable("PATH") ?? "") + Path.PathSeparator +
                      (Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? "");
        dirs.AddRange(pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(Environment.ExpandEnvironmentVariables));
        foreach (string file in new[] { "ollama app.exe", "ollama.exe" })
            foreach (string d in dirs)
            {
                string path;
                try { path = Path.Combine(d, file); }
                catch (ArgumentException) { continue; }   // кривий запис у PATH
                if (File.Exists(path))
                {
                    tray = file == "ollama app.exe";
                    return path;
                }
            }
        return null;
    }

    public static bool Installed => FindApp(out _) != null;

    /// <summary>Запустити Ollama. Повертає текст помилки або null.</summary>
    public static string? Start()
    {
        string? app = FindApp(out bool tray);
        if (app == null) return "Ollama не встановлена.";
        try
        {
            var psi = tray
                ? new ProcessStartInfo(app) { UseShellExecute = true }
                : new ProcessStartInfo(app, "serve") { UseShellExecute = false, CreateNoWindow = true };
            psi.WorkingDirectory = Path.GetDirectoryName(app)!;
            Process.Start(psi)?.Dispose();
            return null;
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return ex.Message;
        }
    }

    /// <summary>Зупинити: спершу значок у треї (інакше він одразу підніме сервер знову), потім сервер і моделі.</summary>
    public static void Stop()
    {
        foreach (string name in new[] { "ollama app", "ollama", "ollama_llama_server" })
            foreach (var p in Process.GetProcessesByName(name))
                using (p)
                {
                    try
                    {
                        p.Kill(entireProcessTree: true);
                        p.WaitForExit(3000);
                    }
                    catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
                    {
                        // Процес уже завершився або належить іншому користувачу — пропускаємо.
                    }
                }
    }

    /// <summary>Дочекатися, поки сервер почне відповідати (після запуску). Повертає версію або null.</summary>
    public static async Task<string?> WaitUntilUpAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        var until = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < until && !ct.IsCancellationRequested)
        {
            string? v = await OllamaClient.VersionAsync(ct).ConfigureAwait(false);
            if (v != null) return v;
            try { await Task.Delay(700, ct).ConfigureAwait(false); }
            catch (TaskCanceledException) { break; }
        }
        return null;
    }
}
