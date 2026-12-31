// Open Forge — встановлення Ollama однією кнопкою, без прав адміністратора.
// 1) Завантажуємо офіційний OllamaSetup.exe з ollama.com (з продовженням після обриву).
// 2) Перевіряємо цифровий підпис Windows: файл справжній і підписаний Ollama — інакше нічого не запускаємо.
// 3) Запускаємо тихе встановлення (Inno Setup: /VERYSILENT) без прав адміністратора —
//    у папку, яку обрав користувач (за замовчуванням — папка даних Open Forge поруч з моделями; ключ /DIR).
// Якщо Ollama вже стоїть в іншому місці — це «перенесення»: ставимо в нову папку, переводимо PATH і автозапуск,
// а стару папку програми прибираємо (моделі не чіпаємо — вони окремо).
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using OpenForge.Core.Storage;

namespace OpenForge.Core.Ollama;

public static class OllamaInstaller
{
    public const string SetupUrl = "https://ollama.com/download/OllamaSetup.exe";

    /// <summary>Скільки місця потрібно самій Ollama (за документацією — щонайменше 4 ГБ).</summary>
    public const long NeedBytes = 4L << 30;

    static readonly HttpClient Web = new(new SocketsHttpHandler { AllowAutoRedirect = true }) { Timeout = Timeout.InfiniteTimeSpan };

    static OllamaInstaller() => Web.DefaultRequestHeaders.UserAgent.ParseAdd("OpenForge");

    static string DefaultDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama");

    /// <summary>Ollama ставиться в папку даних Open Forge — поруч з моделями: «…\Open Forge\ollama» і «…\Open Forge\models».</summary>
    public static string DataDir => Path.Combine(DataLocation.Current, "ollama");

    /// <summary>Куди поставимо Ollama за замовчуванням: обрана раніше папка або папка даних.</summary>
    public static string TargetDir => SettingsStore.Current.OllamaDir is { Length: > 0 } dir ? dir : DataDir;

    /// <summary>Де Ollama стоїть зараз (папка з ollama.exe), або null.</summary>
    public static string? CurrentDir => OllamaService.FindApp(out _) is { } app ? Path.GetDirectoryName(app) : null;

    /// <summary>Чи Ollama встановлена в папці даних (тоді при перенесенні папки її теж треба зупиняти).</summary>
    public static bool InstalledInDataFolder => File.Exists(Path.Combine(DataDir, "ollama.exe"));

    /// <summary>
    /// Після перенесення папки даних Ollama лежить у новому місці: оновлюємо запис у PATH користувача
    /// й ярлик автозапуску («Ollama.lnk» у папці «Автозавантаження»), які інсталятор зробив на стару папку.
    /// </summary>
    public static void RepointAfterMove(string oldDir) => Repoint(oldDir, DataDir);

    /// <summary>Перевести PATH користувача й ярлик автозапуску зі старої папки Ollama на нову.</summary>
    public static void Repoint(string oldDir, string newDir)
    {
        if (string.Equals(oldDir.TrimEnd('\\'), newDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;

        string path = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? "";
        var parts = path.Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
        bool changed = false;
        for (int i = 0; i < parts.Count; i++)
            if (string.Equals(Environment.ExpandEnvironmentVariables(parts[i]).Trim().TrimEnd('\\'), oldDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                parts[i] = newDir;
                changed = true;
            }
        if (changed) Environment.SetEnvironmentVariable("PATH", string.Join(';', parts), EnvironmentVariableTarget.User);

        string link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Ollama.lnk");
        string app = Path.Combine(newDir, "ollama app.exe");
        if (!File.Exists(link) || !File.Exists(app)) return;
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            dynamic shell = Activator.CreateInstance(shellType)!;
            dynamic shortcut = shell.CreateShortcut(link);
            shortcut.TargetPath = app;
            shortcut.WorkingDirectory = newDir;
            shortcut.Save();
        }
        catch (COMException)
        {
            // Ярлик не вдалося переписати — Ollama все одно запускає Open Forge.
        }
    }

    /// <summary>Чи вистачає місця. Повертає пояснення або null.</summary>
    public static string? CheckSpace() => CheckSpace(TargetDir);

    public static string? CheckSpace(string target)
    {
        long free = DataLocation.FreeSpace(target);
        // Інсталятор (~1–2 ГБ) лежить у папці даних; якщо це той самий диск — рахуємо разом.
        long need = NeedBytes + (2L << 30);
        if (free >= 0 && free < need)
            return $"Замало місця на диску {Path.GetPathRoot(target)}: Ollama потрібно ≈ {DataLocation.FormatSize(need)}, вільно {DataLocation.FormatSize(free)}.";
        return null;
    }

    /// <summary>Завантажити, перевірити й встановити. Після успіху Ollama вже запущена (інсталятор сам її стартує).</summary>
    public static Task InstallAsync(IProgress<PullProgress> progress, CancellationToken ct) => InstallAsync(TargetDir, progress, ct);

    public static async Task InstallAsync(string target, IProgress<PullProgress> progress, CancellationToken ct)
    {
        target = Path.GetFullPath(target).TrimEnd('\\');
        if (CheckSpace(target) is { } space) throw new FriendlyException(space);
        string? oldDir = CurrentDir;
        bool moving = oldDir != null && !string.Equals(Path.GetFullPath(oldDir).TrimEnd('\\'), target, StringComparison.OrdinalIgnoreCase);

        string dir = Path.Combine(DataLocation.Current, "downloads");
        Directory.CreateDirectory(dir);
        string setup = Path.Combine(dir, "OllamaSetup.exe");

        // Вже завантажений і справжній інсталятор використовуємо повторно (наприклад, після невдалої спроби).
        if (!File.Exists(setup) || VerifySignature(setup) != null)
        {
            await DownloadAsync(setup, progress, ct).ConfigureAwait(false);
            progress.Report(new PullProgress("Перевіряю підпис", 0, 0));
            if (VerifySignature(setup) is { } problem)
            {
                TryDelete(setup);
                throw new FriendlyException("Завантажений файл не пройшов перевірку підпису, тож я його не запускав. " + problem);
            }
        }

        if (oldDir != null)
        {
            // Працююча Ollama тримає свої файли — зупиняємо (разом зі значком біля годинника).
            progress.Report(new PullProgress("Зупиняю Ollama", 0, 0));
            OllamaService.Stop();
            await Task.Delay(1500, ct).ConfigureAwait(false);
        }
        progress.Report(new PullProgress("Встановлюю (1–2 хвилини)", 0, 0));
        Directory.CreateDirectory(target);
        var psi = new ProcessStartInfo(setup)
        {
            UseShellExecute = false,
            WorkingDirectory = dir,
        };
        foreach (var arg in new[] { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/SP-" }) psi.ArgumentList.Add(arg);
        if (!string.Equals(target, DefaultDir, StringComparison.OrdinalIgnoreCase)) psi.ArgumentList.Add("/DIR=" + target);

        using (var process = Process.Start(psi) ?? throw new FriendlyException("Не вдалося запустити інсталятор Ollama."))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(15));
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new FriendlyException("Встановлення триває понад 15 хвилин. Перевір, чи не чекає інсталятор відповіді у фоні, і спробуй ще раз.");
            }
            if (process.ExitCode != 0)
                throw new FriendlyException($"Інсталятор Ollama завершився з помилкою (код {process.ExitCode}). Спробуй ще раз або встанови вручну з ollama.com.");
        }

        SettingsStore.Update(s => s.OllamaDir = string.Equals(target, DataDir, StringComparison.OrdinalIgnoreCase) ? null : target);
        if (!File.Exists(Path.Combine(target, "ollama.exe")) && OllamaService.FindApp(out _) == null)
            throw new FriendlyException("Інсталятор відпрацював, але Ollama не знайдено. Перезапусти Open Forge.");

        if (moving)
        {
            Repoint(oldDir!, target);
            RemoveOldProgram(oldDir!);
        }

        TryDelete(setup);   // більше не потрібен — звільняємо місце
        progress.Report(new PullProgress("Запускаю Ollama", 0, 0));
        if (await OllamaClient.VersionAsync(ct).ConfigureAwait(false) == null)
            OllamaService.Start();
        if (await OllamaService.WaitUntilUpAsync(TimeSpan.FromSeconds(40), ct).ConfigureAwait(false) == null)
            throw new FriendlyException("Ollama встановлено, але вона ще не відповідає. Запусти її кнопкою вгорі за хвилину.");
        progress.Report(new PullProgress("Готово", 1, 1));
    }

    static async Task DownloadAsync(string file, IProgress<PullProgress> progress, CancellationToken ct)
    {
        string part = file + ".part";
        long have = File.Exists(part) ? new FileInfo(part).Length : 0;
        using var request = new HttpRequestMessage(HttpMethod.Get, SetupUrl);
        if (have > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);

        HttpResponseMessage response;
        try
        {
            response = await Web.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException)
        {
            throw new FriendlyException("Немає зв'язку з ollama.com. Перевір інтернет і спробуй ще раз.");
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                // Частина вже повна (або сервер змінив файл) — починаємо з нуля.
                TryDelete(part);
                await DownloadAsync(file, progress, ct).ConfigureAwait(false);
                return;
            }
            if (!response.IsSuccessStatusCode)
                throw new FriendlyException($"ollama.com відповів помилкою {(int)response.StatusCode}. Спробуй пізніше.");

            bool partial = response.StatusCode == HttpStatusCode.PartialContent;
            if (!partial) have = 0;
            long total = have + (response.Content.Headers.ContentLength ?? 0);

            await using (var src = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var dst = new FileStream(part, partial ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, true))
            {
                var buffer = new byte[1 << 20];
                long done = have;
                var last = DateTime.MinValue;
                int read;
                try
                {
                    while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        done += read;
                        if ((DateTime.UtcNow - last).TotalMilliseconds > 200)
                        {
                            progress.Report(new PullProgress("Завантажую Ollama", done, total));
                            last = DateTime.UtcNow;
                        }
                    }
                }
                catch (Exception e) when (e is HttpRequestException or IOException && !ct.IsCancellationRequested)
                {
                    throw new FriendlyException("Обірвався зв'язок. Натисни «Встановити» ще раз — завантаження продовжиться з того ж місця.");
                }
                if (total > 0 && done < total)
                    throw new FriendlyException("Файл завантажився не повністю. Натисни «Встановити» ще раз — докачається решта.");
            }
        }
        File.Move(part, file, true);
    }

    /// <summary>
    /// Прибрати стару копію програми Ollama після перенесення. Лише якщо це справді папка програми
    /// (є ollama.exe) і в ній немає моделей — моделі ніколи не видаляємо.
    /// </summary>
    static void RemoveOldProgram(string dir)
    {
        try
        {
            if (!File.Exists(Path.Combine(dir, "ollama.exe"))) return;
            if (Directory.Exists(Path.Combine(dir, "models")) || Directory.Exists(Path.Combine(dir, "blobs")) ||
                Directory.Exists(Path.Combine(dir, "manifests"))) return;
            string root = Path.GetPathRoot(dir) ?? "";
            if (string.Equals(dir.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
            Directory.Delete(dir, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Наприклад, Program Files без прав адміністратора — стара копія просто лишиться.
        }
    }

    static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // ── Перевірка цифрового підпису (Authenticode) ──

    /// <summary>null — підпис дійсний і належить Ollama; інакше пояснення.</summary>
    public static string? VerifySignature(string file)
    {
        if (WinVerifyTrustFile(file) is var code && code != 0)
            return $"Windows не підтверджує підпис файлу (код 0x{code:X8}).";
        try
        {
#pragma warning disable SYSLIB0057 // CreateFromSignedFile — саме те, що треба: сертифікат з підпису файлу
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(file));
#pragma warning restore SYSLIB0057
            string subject = cert.GetNameInfo(X509NameType.SimpleName, false) + " " + cert.Subject;
            return subject.Contains("Ollama", StringComparison.OrdinalIgnoreCase)
                ? null
                : $"Файл підписав не Ollama, а «{cert.GetNameInfo(X509NameType.SimpleName, false)}».";
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return "Файл не має цифрового підпису.";
        }
    }

    static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WinTrustFileInfo
    {
        public uint cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid action, ref WinTrustData data);

    static int WinVerifyTrustFile(string file)
    {
        var info = new WinTrustFileInfo { cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(), pcwszFilePath = file };
        IntPtr pInfo = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        try
        {
            Marshal.StructureToPtr(info, pInfo, false);
            var data = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                dwUIChoice = 2,            // WTD_UI_NONE — без вікон
                fdwRevocationChecks = 0,   // WTD_REVOKE_NONE — не чекаємо мережу заради списків відкликання
                dwUnionChoice = 1,         // WTD_CHOICE_FILE
                pFile = pInfo,
                dwStateAction = 0,
                dwProvFlags = 0x00000080,  // WTD_REVOCATION_CHECK_NONE
            };
            return WinVerifyTrust(IntPtr.Zero, GenericVerifyV2, ref data);
        }
        finally
        {
            Marshal.DestroyStructure<WinTrustFileInfo>(pInfo);
            Marshal.FreeHGlobal(pInfo);
        }
    }
}
