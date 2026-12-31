// Open Forge — частина «/selftest»: саме вікно, як його бачить людина. Чи видно й чи натискаються кнопки
// «Згорнути / Розгорнути / Закрити» на кожному екрані, чи можна звідусіль вийти, «Назад» і «Вперед», меню вибору моделі
// й дозволів, показник пам'яті. Знімки тут — справжнього вікна Windows разом з меню (SaveReal), а не лише вмісту.
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using OpenForge.App.Controls;
using OpenForge.App.Theme;
using OpenForge.Core.Chat;
using OpenForge.Core.Storage;

namespace OpenForge.App.Shell;

public partial class MainWindow
{
    /// <summary>Показувати кнопки й меню: клік мишкою в самоперевірці замінює подія натискання.</summary>
    static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, b));

    static List<string> MenuTexts(ItemsControl menu) => menu.Items.OfType<MenuItem>().Where(m => m.Visibility == Visibility.Visible && m.IsHitTestVisible)
        .Select(m => m.Header is StackPanel s ? string.Join(" — ", s.Children.OfType<TextBlock>().Select(t => t.Text)) : m.Header?.ToString() ?? "").ToList();

    async Task WindowTestAsync(Action<string> log, string dir)
    {
        int n = 0;
        async Task Real(string name, int wait = 450)
        {
            await Task.Delay(wait);
            SaveReal(Path.Combine(dir, $"w{++n:00}-{name}.png"));
        }

        log("── Кнопки вікна ──");
        foreach (var page in new[] { Page.Chat, Page.Chats, Page.Projects, Page.Artifacts, Page.Models, Page.Settings, Page.Code })
        {
            vm.Page = page;
            await Task.Delay(350);
            string bad = Caption.Problems();
            Check(log, bad.Length == 0, $"кнопки вікна видно й вони натискаються: {page} {bad}");
        }
        vm.InspectorOpen = true;
        await Task.Delay(500);
        Check(log, vm.InspectorShown && Caption.Problems().Length == 0, "кнопки вікна на місці, коли відкрито праву панель у «Коді»");
        vm.Page = Page.Chat;
        await Task.Delay(500);
        Check(log, !vm.InspectorShown && Inspector.ActualWidth < 1, $"у «Чаті» правої панелі немає (ширина {Inspector.ActualWidth:0.#})");
        ShowArtifact("python", "print('привіт')");
        await Task.Delay(300);
        Check(log, Caption.Problems().Length == 0, "кнопки вікна на місці, коли відкрито артефакт");
        CloseArtifact();

        Caption.PressForTest("maximize");
        await Task.Delay(700);
        Check(log, WindowState == WindowState.Maximized && Caption.Problems().Length == 0, "«Розгорнути» — на весь екран, кнопки лишаються " + Caption.Problems());
        Caption.PressForTest("maximize");
        await Task.Delay(500);
        Check(log, WindowState == WindowState.Normal, "«Відновити розмір»");
        Caption.PressForTest("minimize");
        await Task.Delay(500);
        Check(log, WindowState == WindowState.Minimized, "«Згорнути»");
        WindowState = WindowState.Normal;
        await Task.Delay(500);
        bool closing = false;
        CancelEventHandler hold = (_, e) => { closing = true; e.Cancel = true; };
        Closing += hold;
        Caption.PressForTest("close");
        Closing -= hold;
        Check(log, closing, "«Закрити»");

        double wide = Width;
        foreach (double w in new[] { 900.0, 600.0 })
        {
            Width = w;
            await Task.Delay(900);
            Check(log, Caption.Problems().Length == 0, $"вузьке вікно {w:0}: кнопки на місці {Caption.Problems()}");
            if (w < 700) await Real("narrow", 100);
        }
        Width = wide;
        await Task.Delay(900);

        log("── Вихід, «Назад» і «Вперед» ──");
        vm.Chat.NewChat();
        await AskAsync("Скажи: добре", log);
        string chat = vm.Chat.CurrentId!;
        await Task.Delay(300);
        await Real("chat");
        vm.Page = Page.Projects;
        await Task.Delay(300);
        vm.Page = Page.Settings;
        await Task.Delay(500);
        Check(log, SettingsOverlay.IsVisible && SettingsClose is { IsVisible: true, IsEnabled: true }, "«Налаштування» відкриваються вікном поверх програми, з кнопкою закриття");
        await Real("settings");
        SettingsClose.Command.Execute(null);
        await Task.Delay(400);
        Check(log, vm.Page == Page.Projects, $"вихід з «Налаштувань» веде туди, звідки прийшли ({vm.Page})");
        vm.Page = Page.Settings;
        await Task.Delay(400);
        settingsPage!.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this)!, 0, Key.Escape) { RoutedEvent = PreviewKeyDownEvent });
        await Task.Delay(400);
        Check(log, vm.Page == Page.Projects, $"Esc теж виходить з «Налаштувань» ({vm.Page})");
        vm.GoBackCommand.Execute(null);
        await Task.Delay(400);
        Check(log, vm.Page == Page.Chat && vm.Chat.CurrentId == chat, $"«Назад» повертає в той самий чат ({vm.Page})");
        vm.GoForwardCommand.Execute(null);
        await Task.Delay(400);
        Check(log, vm.Page == Page.Projects, $"«Вперед» ({vm.Page})");
        vm.GoBackCommand.Execute(null);
        await Task.Delay(300);

        log("── Меню ──");
        OnProfileMenu(ProfileButton, new RoutedEventArgs());
        await Task.Delay(300);
        var profile = MenuTexts(ProfileMenu);
        Check(log, profile.SequenceEqual(["Налаштування", "Тема"]), "меню внизу: лише налаштування й тема — " + string.Join(", ", profile));
        ProfileMenu.Items.OfType<MenuItem>().First().Focus();
        await Real("profile-menu");
        ProfileMenu.IsOpen = false;

        vm.TogglePinnedCommand.Execute(null);
        bool closed = !vm.PinnedOpen;
        vm.TogglePinnedCommand.Execute(null);
        Check(log, closed && vm.PinnedOpen, "«Закріплені» згортаються й розгортаються");

        // Попереднє меню ще закривається (згасає) і забирає в нового фокус — як людина, чекаємо мить.
        await Task.Delay(400);
        Click(chatPage!.ModelButton);
        var models = chatPage.ModelButton.LastMenu!;
        await Task.Delay(2500);   // стільки триває оновлення списку моделей після переходу в чат
        Check(log, models.IsOpen, $"меню моделей відкрилося від кліку й не закрилося саме (фокус: {Keyboard.FocusedElement}, вікно активне: {IsActive})");
        var texts = MenuTexts(models);
        Check(log, texts.Count == vm.Chat.Models.Count + 1 && texts[^1] == "Завантажити інші моделі…", "вибір моделі: " + string.Join("; ", texts));
        models.Items.OfType<MenuItem>().First(m => m.IsHitTestVisible).Focus();
        await Real("model-menu");
        models.Items.OfType<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        models.IsOpen = false;
        await Task.Delay(1200);
        Check(log, vm.Page == Page.Models && modelsPage?.Rows.Items.Count > 20, $"«Завантажити інші моделі…» відкриває список ({modelsPage?.Rows.Items.Count})");
        await Real("models");
        Click(modelsPage!.LeaveButton);
        await Task.Delay(400);
        Check(log, vm.Page == Page.Chat, "зі списку моделей можна вийти");

        chatPage.Meter.OpenCard();
        await Task.Delay(300);
        string card = chatPage.Meter.CardTextForTest();
        Check(log, card.Contains("Зайнято") && card.Contains("Повідомлення") && card.Contains("Вільне місце"), "показник пам'яті: " + card);
        await Real("memory");
        var corner = chatPage.Meter.CardBoundsForTest(this);
        Check(log, corner.Left > 0 && corner.Right < ActualWidth && corner.Top > 0, $"картка пам'яті вміщується у вікно ({corner.Left:0}–{corner.Right:0} з {ActualWidth:0})");
        chatPage.Meter.CloseCard();

        log("── «Код» ──");
        ModeSwitch.SelectedIndex = 1;
        await Task.Delay(700);
        Check(log, vm.Page == Page.Code, "перемикач «Чат / Код» угорі");
        var allow = codePage!.OpenPermissionsForTest()!;
        await Task.Delay(700);
        Check(log, allow.IsOpen, "меню дозволів відкрилося");
        var choices = MenuTexts(allow);
        Check(log, choices.Count == 3 && choices.All(c => c.Contains(" — ")), "дозволи з поясненнями: " + string.Join("; ", choices));
        await Real("permissions");
        allow.Items.OfType<MenuItem>().First(m => m.IsHitTestVisible).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        allow.IsOpen = false;
        Check(log, codePage.DescribeForTest().Contains("дозвіл: «Питати завжди»"), "дозвіл змінюється: " + codePage.DescribeForTest());

        ThemeService.SetMode(ThemeMode.Dark);
        ModeSwitch.SelectedIndex = 0;
        await Real("dark-chat", 900);
        OnProfileMenu(ProfileButton, new RoutedEventArgs());
        await Task.Delay(300);
        ProfileMenu.Items.OfType<MenuItem>().First().Focus();
        await Real("dark-profile-menu");
        ProfileMenu.IsOpen = false;
        chatPage.Meter.OpenCard();
        await Real("dark-memory");
        chatPage.Meter.CloseCard();
        vm.Page = Page.Models;
        await Real("dark-models", 1000);
        vm.Page = Page.Settings;
        await Real("dark-settings", 700);
        ThemeService.SetMode(ThemeMode.Light);
    }

    // ── Знімок справжнього вікна разом з меню ──

    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect { public int Left, Top, Right, Bottom; }

    delegate bool EnumProc(nint hwnd, nint l);

    [DllImport("user32.dll")] static extern bool EnumThreadWindows(uint thread, EnumProc proc, nint l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern bool GetWindowRect(nint hwnd, out NativeRect r);
    [DllImport("user32.dll")] static extern bool PrintWindow(nint hwnd, nint hdc, uint flags);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    /// <summary>Зняти вікно так, як його малює Windows (з рамкою), і всі відкриті меню поверх нього.</summary>
    void SaveReal(string file)
    {
        var all = new List<nint>();
        EnumThreadWindows(GetCurrentThreadId(), (h, _) => { if (IsWindowVisible(h)) all.Add(h); return true; }, 0);
        nint main = new WindowInteropHelper(this).Handle;
        if (!GetWindowRect(main, out var area)) return;
        using var canvas = new System.Drawing.Bitmap(area.Right - area.Left, area.Bottom - area.Top, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = System.Drawing.Graphics.FromImage(canvas);
        // Перелік іде згори донизу — малюємо навпаки: спершу вікно, потім меню.
        foreach (nint h in all.Where(h => h != main).Append(main).Reverse())
        {
            if (!GetWindowRect(h, out var r) || r.Right - r.Left < 4 || r.Bottom - r.Top < 4) continue;
            using var part = new System.Drawing.Bitmap(r.Right - r.Left, r.Bottom - r.Top, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var pg = System.Drawing.Graphics.FromImage(part))
            {
                nint hdc = pg.GetHdc();
                PrintWindow(h, hdc, 2);
                pg.ReleaseHdc(hdc);
            }
            if (h != main) part.MakeTransparent(System.Drawing.Color.FromArgb(0, 0, 0));   // прозорі поля меню PrintWindow віддає чорними
            g.DrawImage(part, r.Left - area.Left, r.Top - area.Top, part.Width, part.Height);
        }
        canvas.Save(file, System.Drawing.Imaging.ImageFormat.Png);
    }
}
