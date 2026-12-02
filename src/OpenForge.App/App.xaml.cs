// Open Forge — точка входу WPF. Тема й кольори готуються до появи першого вікна.
// Одна копія програми: повторний запуск лише показує вже відкрите вікно.
// Ключі запуску: /gallery — демовікно дизайн-системи (усі компоненти наживо).
using System.Windows;
using System.Windows.Threading;
using OpenForge.App.Shell;
using OpenForge.App.Theme;
using OpenForge.App.Views;

namespace OpenForge.App;

public partial class App : Application
{
    SingleInstance? single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;
        bool gallery = e.Args.Any(a => a.Equals("/gallery", StringComparison.OrdinalIgnoreCase));

        // /software — малювати процесором, без відеокарти (якщо драйвер збоїть і вікно лишається порожнім).
        if (e.Args.Any(a => a.Equals("/software", StringComparison.OrdinalIgnoreCase)) ||
            Environment.GetEnvironmentVariable("OPENFORGE_SOFTWARE_RENDER") == "1")
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;

        if (!gallery)
        {
            single = new SingleInstance(() => Dispatcher.BeginInvoke(() => (MainWindow as Shell.MainWindow)?.BringToFront()));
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
        MessageBox.Show("Щось пішло не так:\n" + e.Exception.Message + "\n\nПодробиці — у журналі помилок програми.",
            "Open Forge", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;
    }
}
