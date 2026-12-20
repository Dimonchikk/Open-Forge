// Open Forge — сповіщення Windows: «Відповідь готова» / «Агент закінчив», коли вікно програми згорнуте
// чи неактивне. Натискання на сповіщення відкриває програму. Плюс блимання кнопки на панелі завдань.
// Вимикається в «Налаштування» → «Загальні».
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Toolkit.Uwp.Notifications;
using OpenForge.Core.Storage;

namespace OpenForge.App.Services;

public static class Notifier
{
    static bool hooked;

    /// <summary>Показати сповіщення, якщо користувач зараз не дивиться на програму.</summary>
    public static void Done(string title, string text)
    {
        var window = Application.Current?.MainWindow;
        if (window == null || !SettingsStore.Current.Notifications) return;
        if (window.IsActive && window.WindowState != WindowState.Minimized) return;

        Flash(window);
        try
        {
            if (!hooked)
            {
                hooked = true;
                ToastNotificationManagerCompat.OnActivated += _ =>
                    Application.Current?.Dispatcher.BeginInvoke(() => (Application.Current.MainWindow as Shell.MainWindow)?.BringToFront());
            }
            string body = text.Replace('\n', ' ').Trim();
            if (body.Length > 160) body = body[..160] + "…";
            new ToastContentBuilder().AddText(title).AddText(body).Show();
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            // Сповіщення вимкнені в Windows чи недоступні — вистачить блимання на панелі завдань.
        }
    }

    /// <summary>Прибрати сповіщення програми з центру сповіщень (при видаленні).</summary>
    public static void Uninstall()
    {
        try { ToastNotificationManagerCompat.Uninstall(); }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException) { }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags, uCount, dwTimeout; }

    [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FLASHWINFO info);

    static void Flash(Window window)
    {
        var h = new WindowInteropHelper(window).Handle;
        if (h == IntPtr.Zero) return;
        var info = new FLASHWINFO { cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(), hwnd = h, dwFlags = 3 | 12, uCount = 3 };   // кнопка + заголовок, доки не активують
        FlashWindowEx(ref info);
    }
}
