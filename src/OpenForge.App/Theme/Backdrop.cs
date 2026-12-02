// Open Forge — фон вікна: Mica у Windows 11 (як vibrancy у macOS), темний заголовок у темній темі.
// На Windows 10 Mica немає — вікно отримує суцільне тло, а бічне меню — Brush.SidebarSolid.
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace OpenForge.App.Theme;

public static class Backdrop
{
    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    const int DWMSBT_NONE = 1, DWMSBT_MAINWINDOW = 2, DWMSBT_TRANSIENTWINDOW = 3;
    const int DWMWCP_ROUND = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct Margins { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("dwmapi.dll")]
    static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    /// <summary>Яке тло просить вікно: основне (Mica) чи тимчасове (Acrylic — для швидкого виклику й меню).</summary>
    public static readonly DependencyProperty KindProperty = DependencyProperty.RegisterAttached(
        "Kind", typeof(BackdropKind), typeof(Backdrop), new PropertyMetadata(BackdropKind.Mica));

    public static BackdropKind GetKind(Window w) => (BackdropKind)w.GetValue(KindProperty);
    public static void SetKind(Window w, BackdropKind v) => w.SetValue(KindProperty, v);

    /// <summary>Підключити ефект до вікна. Викликати в конструкторі вікна.</summary>
    public static void Attach(Window window)
    {
        window.SourceInitialized += (_, _) => Refresh(window);
    }

    /// <summary>Оновити тло й колір заголовка (після зміни теми).</summary>
    public static void Refresh(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        int dark = ThemeService.IsDark ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        int corner = DWMWCP_ROUND;
        DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

        if (ThemeService.MicaAvailable)
        {
            // Прозоре тло WPF + розширена рамка DWM = під вмістом видно системний матеріал.
            if (HwndSource.FromHwnd(hwnd) is { CompositionTarget: not null } source)
                source.CompositionTarget.BackgroundColor = Colors.Transparent;
            window.Background = Brushes.Transparent;
            var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            DwmExtendFrameIntoClientArea(hwnd, ref margins);
            int type = GetKind(window) == BackdropKind.Acrylic ? DWMSBT_TRANSIENTWINDOW : DWMSBT_MAINWINDOW;
            DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref type, sizeof(int));
        }
        else
        {
            int none = DWMSBT_NONE;
            DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref none, sizeof(int));
            window.SetResourceReference(Window.BackgroundProperty, "Brush.SidebarSolid");
        }
    }
}

public enum BackdropKind { Mica, Acrylic }
