// Open Forge — тема інтерфейсу. Кольори лежать у ресурсах програми як пензлі «Brush.*» і кольори «Color.*»;
// у XAML вони беруться через DynamicResource, тож при зміні теми інтерфейс перефарбовується сам.
// Плавність (200 мс): перед зміною робимо знімок кожного вікна, кладемо його поверх і розчиняємо (Crossfade).
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Microsoft.Win32;
using OpenForge.Core.Storage;

namespace OpenForge.App.Theme;

public static class ThemeService
{
    static bool initialized;

    /// <summary>Чи зараз темна тема (з урахуванням режиму «Авто»).</summary>
    public static bool IsDark { get; private set; }

    /// <summary>Обраний режим: Авто / Світла / Темна.</summary>
    public static ThemeMode Mode => SettingsStore.Current.Theme;

    /// <summary>Чи вікна мають ефект Mica (Windows 11 22H2+). Без нього — суцільні кольори.</summary>
    /// Як у Claude, вікно має суцільні теплі кольори, тож Mica вимкнено.
    public static bool MicaAvailable { get; } = false;

    /// <summary>Тема змінилася.</summary>
    public static event Action? Changed;

    /// <summary>Записати кольори в ресурси програми. Викликається один раз на старті, до появи вікон.</summary>
    public static void Initialize(Application app)
    {
        if (initialized) return;
        initialized = true;
        IsDark = Resolve(Mode);
        WriteResources(app);

        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General && Mode == ThemeMode.Auto)
                app.Dispatcher.BeginInvoke(() => Apply(animate: true));
        };
    }

    /// <summary>Змінити режим теми, зберегти й плавно перефарбувати інтерфейс.</summary>
    public static void SetMode(ThemeMode mode)
    {
        SettingsStore.Update(s => s.Theme = mode);
        Apply(animate: true);
    }

    static void Apply(bool animate)
    {
        bool dark = Resolve(Mode);
        if (dark == IsDark) return;
        var app = Application.Current;
        if (animate && !Motion.Reduced)
            foreach (Window w in app.Windows)
                Crossfade.Capture(w, Motion.Normal.TimeSpan.Subtract(TimeSpan.FromMilliseconds(50)));
        IsDark = dark;
        WriteResources(app);
        foreach (Window w in app.Windows)
            Backdrop.Refresh(w);
        Changed?.Invoke();
    }

    static void WriteResources(Application app)
    {
        foreach (var (name, pair) in Palette.Colors)
            Put(app, name, IsDark ? pair.Dark : pair.Light);
        var sidebar = MicaAvailable ? Palette.Colors["SidebarTint"] : Palette.Colors["SidebarSolid"];
        Put(app, "Sidebar", IsDark ? sidebar.Dark : sidebar.Light);
        WriteEffects(app);
    }

    static void Put(Application app, string name, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        app.Resources["Brush." + name] = brush;
        app.Resources["Color." + name] = color;
    }

    /// <summary>Тіні: у світлій темі — м'які й ледь помітні, у темній — їх замінює тонка світла обводка (CardStroke).</summary>
    static void WriteEffects(Application app)
    {
        app.Resources["Effect.Card"] = IsDark
            ? null
            : Frozen(new DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Direction = 270, Opacity = 0.07, Color = Colors.Black, RenderingBias = RenderingBias.Performance });
        app.Resources["Effect.Popup"] = Frozen(new DropShadowEffect
        {
            BlurRadius = 28, ShadowDepth = 8, Direction = 270, Opacity = IsDark ? 0.45 : 0.14, Color = Colors.Black, RenderingBias = RenderingBias.Performance,
        });
        app.Resources["Effect.Knob"] = Frozen(new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Direction = 270, Opacity = 0.22, Color = Colors.Black });
    }

    static DropShadowEffect Frozen(DropShadowEffect e)
    {
        e.Freeze();
        return e;
    }

    static bool Resolve(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => false,
        ThemeMode.Dark => true,
        _ => SystemPrefersDark(),
    };

    /// <summary>Чи в Windows обрано темний режим для програм.</summary>
    public static bool SystemPrefersDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch (System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>Пензель поточної теми за назвою ролі (для коду, де немає XAML).</summary>
    public static Brush Brush(string name) => (Brush)Application.Current.Resources["Brush." + name];
}
