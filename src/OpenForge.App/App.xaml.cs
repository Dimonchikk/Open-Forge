// Open Forge — точка входу WPF. Тема й кольори готуються до появи першого вікна.
// Одна копія програми: повторний запуск лише показує вже відкрите вікно.
// Ключі запуску: /gallery — демовікно дизайн-системи (усі компоненти наживо);
// /portable — запустити без встановлення; /uninstall — відкрити вікно видалення (його запускає Windows з «Програм»).
// Завантажений файл (ще не встановлений) спершу показує вікно встановлення.
using System.Windows;
using System.Windows.Threading;
using OpenForge.App.Shell;
using OpenForge.App.Theme;
using OpenForge.App.Views;

namespace OpenForge.App;

public partial class App : Application
{
    SingleInstance? single;

    /// <summary>Запуск з «Програми та компоненти» → «Видалити»: головне вікно одразу показує вікно видалення.</summary>
    public static bool StartWithUninstall { get; private set; }
    public static string? ShotsDir { get; private set; }
    public static bool SelfTest { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        bool gallery = e.Args.Any(a => a.Equals("/gallery", StringComparison.OrdinalIgnoreCase));

        // /software — малювати процесором, без відеокарти (якщо драйвер збоїть і вікно лишається порожнім).
        if (e.Args.Any(a => a.Equals("/software", StringComparison.OrdinalIgnoreCase)) ||
            Environment.GetEnvironmentVariable("OPENFORGE_SOFTWARE_RENDER") == "1")
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        bool Has(string key) => e.Args.Any(a => a.Equals(key, StringComparison.OrdinalIgnoreCase));
        StartWithUninstall = Has("/uninstall");
        // /shots <папка> — службовий режим для перевірки дизайну: знімки всіх розділів у світлій і темній темі.
        int shotsAt = Array.FindIndex(e.Args, a => a.Equals("/shots", StringComparison.OrdinalIgnoreCase));
        if (shotsAt >= 0 && shotsAt + 1 < e.Args.Length) ShotsDir = e.Args[shotsAt + 1];
        // /selftest <папка> — справжня перевірка з запущеною Ollama: чат, моделі, агент; звіт і знімки.
        int testAt = Array.FindIndex(e.Args, a => a.Equals("/selftest", StringComparison.OrdinalIgnoreCase));
        if (testAt >= 0 && testAt + 1 < e.Args.Length) { ShotsDir = e.Args[testAt + 1]; SelfTest = true; }

        // Ще не встановлено (запустили щойно завантажений файл) — вікно встановлення замість програми.
        if (!gallery && ShotsDir == null && !Has("/portable") && !StartWithUninstall && !Services.Setup.IsInstalledCopy)
        {
            ThemeService.Initialize(this);
            var setup = new InstallWindow();
            MainWindow = setup;
            setup.Show();
            return;
        }

        if (!gallery && ShotsDir == null)
        {
            single = new SingleInstance(
                () => Dispatcher.BeginInvoke(() => (MainWindow as Shell.MainWindow)?.BringToFront()),
                () => Dispatcher.BeginInvoke(() => (MainWindow as Shell.MainWindow)?.ShowUninstall()),
                askUninstall: StartWithUninstall);
            if (!single.IsFirst)
            {
                Shutdown();
                return;
            }
        }

        ThemeService.Initialize(this);
        Window window = gallery ? new DesignGallery() : new Shell.MainWindow();
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // Програми й сервери, які запустив агент, не лишаються працювати після закриття Open Forge.
        Core.Agent.AgentRunner.StopAll();
        single?.Dispose();
        base.OnExit(e);
    }

    static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            string log = System.IO.Path.Combine(Core.Storage.AppPaths.Logs, "errors.log");
            System.IO.File.AppendAllText(log, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {e.Exception}\n\n");
        }
        catch (System.IO.IOException)
        {
            // Журнал недоступний — це не привід падати вдруге.
        }
        e.Handled = true;
        // Поки відкрите вікно з помилкою, інтерфейс перемальовується — і та сама помилка може статися знову.
        // Друге вікно поверх першого не показуємо, інакше вони накладаються без кінця (аж до переповнення стеку).
        // У службових режимах (/shots, /selftest) вікон немає взагалі — помилка лише в журналі.
        if (showingError || ShotsDir != null) return;
        showingError = true;
        try
        {
            MessageBox.Show("Щось пішло не так:\n" + e.Exception.Message + "\n\nПодробиці — у журналі помилок програми.",
                "Open Forge", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally { showingError = false; }
    }

    static bool showingError;
}
