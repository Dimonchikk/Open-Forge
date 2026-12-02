// Open Forge — «Пристрої»: телефони Android та iPhone, плати ESP32, Arduino, Raspberry Pi Pico, STM32…
// Список оновлюється сам кожні кілька секунд, поки сторінка відкрита. Для кожного пристрою:
// режим і стан, подробиці (Android через adb), «Показати моделі» (опис іде в чат), COM-порт,
// перезавантаження Android у звичайний режим / Recovery / Fastboot (з підтвердженням).
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using OpenForge.App.Controls;
using OpenForge.App.Shell;
using OpenForge.Core.Devices;

namespace OpenForge.App.Views;

public sealed class DevicesPage : UserControl
{
    readonly ShellViewModel vm;
    readonly StackPanel list = new();
    readonly StackPanel tools = new();
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(4) };
    string signature = "?";
    bool scanning;

    public DevicesPage(ShellViewModel vm)
    {
        this.vm = vm;
        var root = Kit.Page("Пристрої",
            "Телефони й плати, підключені кабелем, з'являються тут самі. Опис пристрою можна передати моделі — вона підкаже, що з ним робити.",
            out var body, Kit.Button("Як підключити", "CircleHelp", click: () => _ = HelpAsync()));
        body.Children.Add(tools);
        body.Children.Add(list);
        Content = root;

        timer.Tick += async (_, _) => await ScanAsync();
        IsVisibleChanged += async (_, e) =>
        {
            if (e.NewValue is true) { FillTools(); await ScanAsync(); timer.Start(); }
            else timer.Stop();
        };
    }

    async Task ScanAsync()
    {
        if (scanning) return;
        scanning = true;
        try
        {
            var found = await Task.Run(DeviceScanner.Detect);
            string sig = DeviceScanner.Signature(found);
            if (sig != signature)
            {
                signature = sig;
                Fill(found);
            }
        }
        finally { scanning = false; }
    }

    void Fill(List<DeviceInfo> devices)
    {
        list.Children.Clear();
        if (devices.Count == 0)
        {
            list.Children.Add(Kit.Empty(Tone.Neutral, "Usb", "Пристроїв не знайдено",
                "Підключи телефон чи плату кабелем з передачею даних. Android: увімкни «Налагодження USB» у параметрах розробника, щоб бачити подробиці."));
            return;
        }
        list.Children.Add(Kit.Section($"Підключено · {devices.Count}", Tone.Accent, "Usb"));
        foreach (var d in devices) list.Children.Add(Card(d));
    }

    UIElement Card(DeviceInfo d)
    {
        var s = new StackPanel { Margin = new Thickness(16, 14, 14, 14) };
        var head = new DockPanel();
        var (tone, label) = d.State switch
        {
            DeviceState.Ok => (Tone.Success, "Готовий"),
            DeviceState.Attention => (Tone.Warning, "Потребує уваги"),
            DeviceState.Service => (Tone.Purple, "Службовий режим"),
            _ => (Tone.Danger, "Аварійний режим"),
        };
        var pill = new Pill { Tone = tone, Text = label, VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(pill, Dock.Right);
        head.Children.Add(pill);
        var tile = new ToneTile
        {
            Tone = d.Kind == DeviceKind.Board ? Tone.Teal : d.Kind == DeviceKind.Apple ? Tone.Neutral : Tone.Success,
            Icon = d.Kind == DeviceKind.Board ? "Microchip" : "Smartphone", Size = 40, Margin = new Thickness(0, 0, 12, 0),
        };
        DockPanel.SetDock(tile, Dock.Left);
        head.Children.Add(tile);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Kit.Text(d.Name, "Text.Headline", wrap: false));
        titles.Children.Add(Kit.Text(d.Mode, "Text.Secondary"));
        head.Children.Add(titles);
        s.Children.Add(head);

        if (d.Props.Count > 0)
        {
            var grid = new Grid { Margin = new Thickness(52, 10, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < d.Props.Count; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var k = Kit.Text(d.Props[i].Key, "Text.Secondary", wrap: false);
                var v = Kit.Text(d.Props[i].Value, "Text.Body", wrap: false);
                Grid.SetRow(k, i); Grid.SetRow(v, i); Grid.SetColumn(v, 1);
                grid.Children.Add(k);
                grid.Children.Add(v);
            }
            s.Children.Add(grid);
        }

        var actions = new WrapPanel { Margin = new Thickness(52, 12, 0, 0) };
        void Add(Button b) { b.Margin = new Thickness(0, 0, 8, 6); actions.Children.Add(b); }
        Add(Kit.Button("Показати моделі", "MessageSquare", "Button.Primary", () => ShowToModel(d)));
        if (d.Com.Length > 0)
            Add(Kit.Button("Скопіювати " + d.Com, "Copy", click: () => { try { Clipboard.SetText(d.Com); } catch (System.Runtime.InteropServices.COMException) { } }));
        if (d.Kind == DeviceKind.Android && d.Transport == "adb" && d.AdbState is "device" or "recovery")
        {
            Add(Kit.Button("Перезавантажити", "RotateCcw", click: () => _ = RebootAsync(d, "", "звичайному режимі")));
            Add(Kit.Button("У Recovery", "Undo2", click: () => _ = RebootAsync(d, "recovery", "режимі Recovery")));
            Add(Kit.Button("У Fastboot", "Zap", click: () => _ = RebootAsync(d, "bootloader", "режимі Fastboot")));
        }
        else if (d.Transport == "fastboot")
            Add(Kit.Button("Запустити систему", "Play", click: () => _ = RebootAsync(d, "fastboot-reboot", "звичайному режимі")));
        s.Children.Add(actions);
        return Kit.Card(s);
    }

    /// <summary>Опис пристрою — у чат як текстовий файл, з готовим питанням.</summary>
    void ShowToModel(DeviceInfo d)
    {
        try
        {
            string dir = Path.Combine(Path.GetTempPath(), "OpenForge-devices");
            Directory.CreateDirectory(dir);
            string safe = string.Concat(d.Name.Split(Path.GetInvalidFileNameChars()));
            string file = Path.Combine(dir, $"Пристрій — {safe}.txt");
            File.WriteAllText(file, d.Describe());
            vm.ModeIndex = 0;
            vm.Page = Shell.Page.Chat;
            vm.Chat.AddFiles([file]);
            vm.Chat.InsertPrompt(d.Kind == DeviceKind.Board ? "Ось моя плата. Допоможи з прошивкою."
                : "Ось мій пристрій. Що з ним можна зробити в цьому режимі?");
        }
        catch (IOException e)
        {
            vm.Error = "Не вдалося передати опис: " + e.Message;
        }
    }

    async Task RebootAsync(DeviceInfo d, string target, string where)
    {
        if (!await ConfirmSheet.AskAsync(this, $"Перезавантажити «{d.Name}»?",
                $"Пристрій перезавантажиться в {where}. Незбережені дані в застосунках на ньому можуть загубитися.", "Перезавантажити")) return;
        await Task.Run(() =>
        {
            if (target == "fastboot-reboot") DeviceScanner.Run(DeviceScanner.Fastboot, $"-s {d.Serial} reboot", 15000);
            else DeviceScanner.Run(DeviceScanner.Adb, $"-s {d.Serial} reboot {target}".TrimEnd(), 15000);
        });
        signature = "?";
    }

    /// <summary>Картка «Інструменти Android», якщо adb ще не встановлено.</summary>
    void FillTools()
    {
        tools.Children.Clear();
        if (DeviceScanner.ToolsDir != null) return;
        var bar = new ProgressBar { Maximum = 100, Height = 6, Width = 160, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
        Button? install = null;
        install = Kit.Button("Встановити", "Download", click: async () =>
        {
            install!.IsEnabled = false;
            bar.Visibility = Visibility.Visible;
            try
            {
                await Task.Run(() => DeviceScanner.InstallToolsAsync(new Progress<double>(p => bar.Value = p), CancellationToken.None));
                FillTools();
                signature = "?";
                await ScanAsync();
            }
            catch (Exception e) when (e is IOException or System.Net.Http.HttpRequestException or UnauthorizedAccessException or InvalidDataException)
            {
                vm.Error = "Не вдалося встановити інструменти Android: " + e.Message;
                install.IsEnabled = true;
                bar.Visibility = Visibility.Collapsed;
            }
        });
        var row = Kit.Row("Інструменти Android (adb і fastboot)",
            "Офіційні Android Platform Tools від Google (≈ 15 МБ, у папку даних Open Forge). Потрібні, щоб бачити модель, версію Android, заряд і перезавантажувати телефон у режими.",
            new ToneTile { Tone = Tone.Success, Icon = "Download", Size = 32 }, bar, install);
        tools.Children.Add(Kit.Section("Інструменти", Tone.Success, "Download"));
        tools.Children.Add(Kit.Card(row));
    }

    async Task HelpAsync()
    {
        await ConfirmSheet.AskAsync(this, "Як підключити пристрій",
            "Android: Налаштування → Про телефон → 7 разів торкнись «Номер збірки», потім Параметри розробника → «Налагодження USB». " +
            "Підключи кабелем і дозволь налагодження на екрані телефона.\n\n" +
            "iPhone / iPad: підключи кабелем і натисни «Довіряти» на екрані.\n\n" +
            "Плати (ESP32, Arduino, Pico, STM32): кабель має передавати дані, а не лише заряджати. Якщо немає COM-порту — встанови драйвер мікросхеми (CP210x, CH340 або FTDI). " +
            "Pico в режимі прошивки: тримай BOOTSEL і підключи кабель.\n\n" +
            "Службові режими (Recovery, Fastboot, Download, DFU, BOOTSEL) Open Forge показує сам, щойно пристрій у них підключено.",
            "Зрозуміло");
    }
}
