// Open Forge — власні кнопки вікна «Згорнути / Розгорнути / Закрити». Малюємо їх самі: рідні кнопки Windows
// лежать під вмістом вікна, і суцільне тло програми їх закриває. На кнопці «Розгорнути» працює підказка
// макетів Windows 11 (Snap) — для цього вікно відповідає системі, що під мишкою саме ця кнопка.
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;

namespace OpenForge.App.Controls;

public sealed class CaptionButtons : StackPanel
{
    const int WM_NCHITTEST = 0x0084, WM_NCLBUTTONDOWN = 0x00A1, WM_NCLBUTTONUP = 0x00A2, WM_NCMOUSELEAVE = 0x02A2;
    const int HTMAXBUTTON = 9;

    public const double ButtonWidth = 46, ButtonHeight = 52;   // на всю висоту верхньої смуги — в один ряд з її кнопками

    readonly Cell minimize, maximize, close;
    readonly Path maximizeGlyph;
    Window? window;

    public CaptionButtons() : this(canMaximize: true) { }

    public CaptionButtons(bool canMaximize)
    {
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Top;
        minimize = new Cell("M0,5 H10", "Згорнути", danger: false);
        maximize = new Cell("M0,0 H10 V10 H0 Z", "Розгорнути", danger: false);
        close = new Cell("M0,0 L10,10 M10,0 L0,10", "Закрити", danger: true);
        maximizeGlyph = maximize.Glyph;
        minimize.Clicked += () => { if (window != null) window.WindowState = WindowState.Minimized; };
        maximize.Clicked += ToggleMaximize;
        close.Clicked += () => window?.Close();
        Children.Add(minimize);
        if (canMaximize) Children.Add(maximize);
        Children.Add(close);
        Loaded += (_, _) => Attach();
    }

    void Attach()
    {
        if (window != null || Window.GetWindow(this) is not { } w) return;
        window = w;
        w.StateChanged += (_, _) => UpdateGlyph();
        UpdateGlyph();
        if (Children.Contains(maximize) && PresentationSource.FromVisual(w) is HwndSource source) source.AddHook(Hook);
    }

    void ToggleMaximize()
    {
        if (window != null) window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    void UpdateGlyph()
    {
        bool max = window?.WindowState == WindowState.Maximized;
        maximizeGlyph.Data = Geometry.Parse(max ? "M0,2.5 H7.5 V10 H0 Z M2.5,2.5 V0 H10 V7.5 H7.5" : "M0,0 H10 V10 H0 Z");
        maximize.ToolTip = max ? "Відновити розмір" : "Розгорнути";
    }

    nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_NCHITTEST when IsVisible:
                bool over = Contains(maximize, new Point((short)(lParam.ToInt64() & 0xFFFF), (short)((lParam.ToInt64() >> 16) & 0xFFFF)));
                maximize.Hot = over;
                if (!over) return 0;
                handled = true;
                return HTMAXBUTTON;
            case WM_NCLBUTTONDOWN when wParam == HTMAXBUTTON:
                handled = true;   // інакше Windows намалює тут свою стару кнопку
                return 0;
            case WM_NCLBUTTONUP when wParam == HTMAXBUTTON:
                handled = true;
                ToggleMaximize();
                return 0;
            case WM_NCMOUSELEAVE:
                maximize.Hot = false;
                return 0;
        }
        return 0;
    }

    static bool Contains(FrameworkElement e, Point screen)
    {
        if (!e.IsVisible || PresentationSource.FromVisual(e) == null) return false;
        var p = e.PointFromScreen(screen);
        return p.X >= 0 && p.Y >= 0 && p.X < e.ActualWidth && p.Y < e.ActualHeight;
    }

    /// <summary>Для самоперевірки: чи справді кнопку видно й нею можна натиснути (нічого не лежить поверх).</summary>
    public string Problems()
    {
        var bad = new List<string>();
        foreach (var (cell, name) in new[] { (minimize, "згорнути"), (maximize, "розгорнути"), (close, "закрити") })
        {
            if (!Children.Contains(cell)) continue;
            if (!cell.IsVisible || cell.ActualWidth < 20 || window == null) { bad.Add(name + ": не видно"); continue; }
            var center = cell.TranslatePoint(new Point(cell.ActualWidth / 2, cell.ActualHeight / 2), window);
            var hit = window.InputHitTest(center) as DependencyObject;
            while (hit != null && hit != cell) hit = VisualTreeHelper.GetParent(hit);
            if (hit == null) bad.Add(name + ": щось лежить поверх");
            if (center.X > window.ActualWidth || center.X < window.ActualWidth - 170) bad.Add(name + ": не в кутку вікна");
        }
        return string.Join("; ", bad);
    }

    /// <summary>Для самоперевірки: натиснути кнопку, як мишкою.</summary>
    public void PressForTest(string which) => (which == "minimize" ? minimize : which == "close" ? close : maximize).Press();

    /// <summary>Одна кнопка: тонка іконка, м'яке підсвічування; «Закрити» — червона.</summary>
    sealed class Cell : Border
    {
        public readonly Path Glyph;
        readonly bool danger;
        bool pressed, hot;

        public event Action? Clicked;

        public Cell(string glyph, string tip, bool danger)
        {
            this.danger = danger;
            Width = ButtonWidth;
            Height = ButtonHeight;
            ToolTip = tip;
            Background = Brushes.Transparent;
            Glyph = new Path
            {
                Data = Geometry.Parse(glyph), StrokeThickness = 1, Width = 11, Height = 11, SnapsToDevicePixels = true,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            };
            RenderOptions.SetEdgeMode(Glyph, danger ? EdgeMode.Unspecified : EdgeMode.Aliased);
            Child = Glyph;
            WindowChrome.SetIsHitTestVisibleInChrome(this, true);
            System.Windows.Automation.AutomationProperties.SetName(this, tip);
            MouseEnter += (_, _) => Hot = true;
            MouseLeave += (_, _) => { pressed = false; Hot = false; };
            MouseLeftButtonDown += (_, e) => { pressed = true; Paint(); e.Handled = true; };
            MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                if (!pressed) return;
                pressed = false;
                Paint();
                Clicked?.Invoke();
            };
            Paint();
        }

        public bool Hot
        {
            get => hot;
            set
            {
                if (hot == value) return;
                hot = value;
                Paint();
            }
        }

        public void Press() => Clicked?.Invoke();

        void Paint()
        {
            if (danger && hot)
            {
                Background = new SolidColorBrush(pressed ? Color.FromRgb(0xA3, 0x2A, 0x1C) : Color.FromRgb(0xC4, 0x35, 0x23));
                Glyph.Stroke = Brushes.White;
                return;
            }
            if (hot) SetResourceReference(BackgroundProperty, pressed ? "Brush.Pressed" : "Brush.Hover");
            else Background = Brushes.Transparent;
            Glyph.SetResourceReference(Shape.StrokeProperty, "Brush.TextPrimary");
        }
    }
}
