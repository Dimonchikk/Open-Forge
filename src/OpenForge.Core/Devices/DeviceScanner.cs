// Open Forge — пристрої, підключені кабелем: Android (звичайний режим, Recovery, Sideload, Fastboot, Download Mode Samsung,
// EDL Qualcomm, MediaTek BROM), Apple (iPhone/iPad, режим відновлення, DFU) і плати (ESP32, Arduino, Pico, STM32…).
// Розпізнаємо за стандартними USB-ідентифікаторами виробників (WMI), а подробиці Android — через adb/fastboot
// (Android Platform Tools від Google ставляться в папку даних Open Forge однією кнопкою).
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Management;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using OpenForge.Core.Storage;

namespace OpenForge.Core.Devices;

/// <summary>Колір стану: зелений / помаранчевий / фіолетовий (службовий режим) / червоний.</summary>
public enum DeviceState { Ok, Attention, Service, Danger }

public enum DeviceKind { Android, Apple, Board }

public sealed class DeviceInfo
{
    public DeviceKind Kind { get; set; } = DeviceKind.Android;
    public string Name { get; set; } = "";
    public string Mode { get; set; } = "";
    public string Serial { get; set; } = "";
    public string Vid { get; set; } = "";
    public string Pid { get; set; } = "";
    public string Com { get; set; } = "";
    public DeviceState State { get; set; }
    /// <summary>adb | fastboot | usb</summary>
    public string Transport { get; set; } = "";
    /// <summary>device | recovery | sideload | unauthorized | …</summary>
    public string AdbState { get; set; } = "";
    public List<KeyValuePair<string, string>> Props { get; } = [];

    public string Key => $"{Kind}|{(Serial.Length > 0 ? Serial : Vid + Pid)}|{Mode}";

    /// <summary>Опис для моделі: що за пристрій, у якому режимі й чим з ним можна працювати.</summary>
    public string Describe()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Підключений кабелем пристрій (дані з Open Forge):");
        sb.AppendLine("Тип: " + Kind switch { DeviceKind.Apple => "Apple (iPhone / iPad / Mac)", DeviceKind.Board => "Плата / мікроконтролер", _ => "Android" });
        if (Com.Length > 0) sb.AppendLine("COM-порт: " + Com);
        sb.AppendLine("Назва: " + Name);
        sb.AppendLine("Режим: " + Mode);
        if (Serial.Length > 0) sb.AppendLine("Серійний номер / ID: " + Serial);
        if (Vid.Length > 0) sb.AppendLine($"USB: VID {Vid}, PID {Pid}");
        foreach (var p in Props) sb.AppendLine($"{p.Key}: {p.Value}");
        sb.AppendLine();
        sb.AppendLine(Kind switch
        {
            DeviceKind.Board => "Прошивають зазвичай через Arduino IDE, PlatformIO або esptool (ESP32/ESP8266: esptool --port " + (Com.Length > 0 ? Com : "COMx") +
                                " …). Raspberry Pi Pico у режимі BOOTSEL — скопіювати файл .uf2 на диск RPI-RP2 (або RP2350); STM32 у DFU — STM32CubeProgrammer або dfu-util.",
            DeviceKind.Android => DeviceScanner.ToolsDir != null
                ? "На ПК встановлено Android Platform Tools (adb і fastboot) — їх можна запускати командами adb / fastboot."
                : "Android Platform Tools (adb, fastboot) на ПК не встановлені — їх можна поставити в Open Forge («Пристрої» → «Встановити інструменти Android»).",
            _ => "Для відновлення чи оновлення iPhone/iPad на Windows використовують iTunes або застосунок «Пристрої Apple»; Mac у DFU відновлюють через Apple Configurator на іншому Mac.",
        });
        return sb.ToString();
    }
}

public static class DeviceScanner
{
    // ── Android Platform Tools ──

    public static string OwnToolsDir => Path.Combine(DataLocation.Current, "platform-tools");
    public const string ToolsUrl = "https://dl.google.com/android/repository/platform-tools-latest-windows.zip";

    /// <summary>Папка з adb.exe: наша (у папці даних), з Android SDK або з PATH. null — не знайдено.</summary>
    public static string? ToolsDir
    {
        get
        {
            var dirs = new List<string>
            {
                OwnToolsDir,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenForge", "platform-tools"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk", "platform-tools"),
            };
            dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
            foreach (string d in dirs)
            {
                try { if (d.Trim().Length > 0 && File.Exists(Path.Combine(d.Trim(), "adb.exe"))) return d.Trim(); }
                catch (ArgumentException) { }
            }
            return null;
        }
    }

    public static string? Adb => ToolsDir is { } d ? Path.Combine(d, "adb.exe") : null;
    public static string? Fastboot => ToolsDir is { } d && File.Exists(Path.Combine(d, "fastboot.exe")) ? Path.Combine(d, "fastboot.exe") : null;

    /// <summary>Завантажити й розпакувати Platform Tools у папку даних. progress — 0..100.</summary>
    public static async Task InstallToolsAsync(IProgress<double>? progress, CancellationToken ct)
    {
        string zip = Path.Combine(Path.GetTempPath(), "openforge-platform-tools.zip");
        try
        {
            using var http = new HttpClient();
            http.DefaultRequestHeaders.UserAgent.ParseAdd("OpenForge");
            using (var resp = await http.GetAsync(ToolsUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? 0, got = 0;
                await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using var f = File.Create(zip);
                var buf = new byte[1 << 16];
                int n;
                while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
                {
                    await f.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    got += n;
                    if (total > 0) progress?.Report(got * 100.0 / total);
                }
            }
            string parent = Path.GetDirectoryName(OwnToolsDir)!;
            Directory.CreateDirectory(parent);
            if (Directory.Exists(OwnToolsDir)) Directory.Delete(OwnToolsDir, true);
            ZipFile.ExtractToDirectory(zip, parent);   // в архіві — папка platform-tools
        }
        finally
        {
            try { File.Delete(zip); } catch (IOException) { }
        }
    }

    /// <summary>Запустити adb/fastboot і повернути весь вивід (stdout + stderr). Не довше timeoutMs.</summary>
    public static string Run(string? exe, string args, int timeoutMs = 5000)
    {
        if (exe == null) return "";
        try
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            var sb = new StringBuilder();
            using var p = new Process { StartInfo = psi };
            p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
            p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            if (p.WaitForExit(timeoutMs)) p.WaitForExit();   // без аргументу — ще й дочитати весь вивід
            else
            {
                try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                p.WaitForExit(1000);
            }
            lock (sb) return sb.ToString();
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return "";
        }
    }

    // ── Розпізнавання ──

    static readonly Dictionary<string, string> AndroidVendors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["18D1"] = "Google", ["04E8"] = "Samsung", ["2717"] = "Xiaomi", ["22B8"] = "Motorola", ["12D1"] = "Huawei",
        ["2A70"] = "OnePlus", ["0BB4"] = "HTC", ["1004"] = "LG", ["0FCE"] = "Sony", ["22D9"] = "OPPO / realme",
        ["2D95"] = "vivo", ["05C6"] = "Qualcomm", ["0E8D"] = "MediaTek", ["1949"] = "Amazon", ["19D2"] = "ZTE",
        ["17EF"] = "Lenovo", ["0B05"] = "ASUS", ["2A45"] = "Meizu", ["1EBF"] = "Nothing", ["29A9"] = "Tecno / Infinix",
    };

    sealed class PnpGroup
    {
        public string Vid = "", Pid = "", Serial = "", Name = "", Names = "";
        public bool Adb, Boot, Mtp;
        public string Com => Regex.Match(Names, @"\((COM\d+)\)") is { Success: true } m ? m.Groups[1].Value : "";
    }

    // Плати й USB-UART мікросхеми: VID:PID (або лише VID) → назва, режим, стан.
    static readonly Dictionary<string, (string Name, string Mode, bool Boot)> Boards = new(StringComparer.OrdinalIgnoreCase)
    {
        ["303A:1001"] = ("ESP32-S3 / C3 / C6", "вбудований USB (USB-JTAG/Serial)", false),
        ["303A:0002"] = ("ESP32-S2", "вбудований USB", false),
        ["303A"] = ("Плата Espressif (ESP32)", "", false),
        ["10C4:EA60"] = ("ESP32 / ESP8266 (CP210x)", "USB-UART CP210x", false),
        ["1A86:7523"] = ("Плата з CH340", "USB-UART CH340", false),
        ["1A86:7522"] = ("Плата з CH340K", "USB-UART CH340K", false),
        ["1A86:55D4"] = ("ESP32 (CH9102)", "USB-UART CH9102", false),
        ["1A86:55D3"] = ("ESP32 (CH343)", "USB-UART CH343", false),
        ["0403:6001"] = ("Плата / адаптер FTDI", "USB-UART FT232", false),
        ["0403:6010"] = ("Плата / адаптер FTDI", "USB-UART FT2232", false),
        ["0403:6014"] = ("Плата / адаптер FTDI", "USB-UART FT232H", false),
        ["0403:6015"] = ("Плата / адаптер FTDI", "USB-UART FT-X", false),
        ["2341:0043"] = ("Arduino Uno", "", false), ["2341:0001"] = ("Arduino Uno", "", false),
        ["2341:0042"] = ("Arduino Mega 2560", "", false), ["2341:0010"] = ("Arduino Mega 2560", "", false),
        ["2341:8036"] = ("Arduino Leonardo", "", false), ["2341:0036"] = ("Arduino Leonardo", "завантажувач", true),
        ["2341:8037"] = ("Arduino Micro", "", false), ["2341:0058"] = ("Arduino Nano Every", "", false),
        ["2341:805A"] = ("Arduino Nano 33 BLE", "", false), ["2341:1002"] = ("Arduino Uno R4 WiFi", "", false),
        ["2341:0069"] = ("Arduino Uno R4 Minima", "", false),
        ["2341"] = ("Плата Arduino", "", false), ["2A03"] = ("Плата Arduino", "", false),
        ["2E8A:0003"] = ("Raspberry Pi Pico (RP2040)", "BOOTSEL · прошивка .uf2", true),
        ["2E8A:000F"] = ("Raspberry Pi Pico 2 (RP2350)", "BOOTSEL · прошивка .uf2", true),
        ["2E8A:0005"] = ("Raspberry Pi Pico", "MicroPython", false),
        ["2E8A:000A"] = ("Raspberry Pi Pico", "Pico SDK", false),
        ["2E8A"] = ("Плата Raspberry Pi", "", false),
        ["0483:DF11"] = ("STM32", "DFU · режим прошивки", true),
        ["0483:5740"] = ("STM32", "віртуальний COM-порт", false),
        ["0483:374B"] = ("ST-Link (програматор STM32)", "", false), ["0483:3748"] = ("ST-Link (програматор STM32)", "", false),
        ["0483:374E"] = ("ST-Link (програматор STM32)", "", false), ["0483:3752"] = ("ST-Link (програматор STM32)", "", false),
        ["16C0:0483"] = ("Teensy", "", false), ["16C0:0478"] = ("Teensy", "завантажувач", true),
        ["0D28:0204"] = ("BBC micro:bit", "", false),
        ["239A"] = ("Плата Adafruit", "", false), ["2886"] = ("Плата Seeed (XIAO тощо)", "", false),
        ["1B4F"] = ("Плата SparkFun", "", false), ["1366"] = ("SEGGER J-Link (програматор)", "", false),
    };

    static DeviceInfo? BoardFrom(PnpGroup g)
    {
        if (!Boards.TryGetValue(g.Vid + ":" + g.Pid, out var b) && !Boards.TryGetValue(g.Vid, out b)) return null;
        var d = new DeviceInfo { Kind = DeviceKind.Board, Vid = g.Vid, Pid = g.Pid, Serial = g.Serial, Transport = "usb", Com = g.Com, Name = b.Name };
        d.State = b.Boot ? DeviceState.Service : d.Com.Length > 0 ? DeviceState.Ok : DeviceState.Attention;
        string mode = b.Mode.Length > 0 && !b.Mode.StartsWith("USB-UART") ? b.Mode : "";
        d.Mode = b.Boot ? b.Mode : (d.Com.Length > 0 ? d.Com : "немає COM — потрібен драйвер") + (mode.Length > 0 ? " · " + mode : "");
        if (b.Mode.StartsWith("USB-UART")) Add(d, "Мікросхема зв'язку", b.Mode[9..]);
        return d;
    }

    static List<PnpGroup> UsbDevices()
    {
        var groups = new Dictionary<string, PnpGroup>();
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name, PNPDeviceID FROM Win32_PnPEntity WHERE PNPDeviceID LIKE 'USB%'");
            foreach (ManagementObject o in s.Get())
            {
                string id = Convert.ToString(o["PNPDeviceID"]) ?? "", name = Convert.ToString(o["Name"]) ?? "";
                var m = Regex.Match(id, @"VID_([0-9A-F]{4})&PID_([0-9A-F]{4})(&MI_\d+)?\\(.*)$", RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                string vid = m.Groups[1].Value.ToUpperInvariant(), pid = m.Groups[2].Value.ToUpperInvariant();
                if (!groups.TryGetValue(vid + pid, out var g)) groups[vid + pid] = g = new PnpGroup { Vid = vid, Pid = pid };
                if (!m.Groups[3].Success) { g.Serial = m.Groups[4].Value; if (g.Name.Length == 0) g.Name = name; }
                g.Names += name + "\n";
                string low = name.ToLowerInvariant();
                if (low.Contains("adb")) g.Adb = true;
                if (low.Contains("bootloader") || low.Contains("fastboot")) g.Boot = true;
                if ((!m.Groups[3].Success || low.Contains("mtp")) && !low.Contains("composite") && !low.Contains("usb") && !low.Contains("adb"))
                {
                    g.Mtp = true;
                    g.Name = name;
                }
            }
        }
        catch (Exception e) when (e is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // WMI недоступний — показуємо лише те, що бачить adb.
        }
        return groups.Values.ToList();
    }

    static DeviceInfo? FromPnp(PnpGroup g)
    {
        if (BoardFrom(g) is { } board) return board;
        int pid = int.Parse(g.Pid, NumberStyles.HexNumber);
        if (g.Vid == "05AC")
        {
            var d = new DeviceInfo { Kind = DeviceKind.Apple, Vid = g.Vid, Pid = g.Pid, Serial = g.Serial, Transport = "usb" };
            if (pid is 0x1227 or 0x1222) { d.Name = "Apple-пристрій"; d.Mode = "DFU (iPhone, iPad або Mac)"; d.State = DeviceState.Service; }
            else if (pid is >= 0x1280 and <= 0x1283) { d.Name = "iPhone / iPad"; d.Mode = "Режим відновлення (Recovery)"; d.State = DeviceState.Attention; }
            else if (pid is >= 0x1290 and <= 0x12AF)
            {
                d.Name = g.Names.Contains("iPad") ? "iPad" : g.Names.Contains("iPhone") ? "iPhone" : "iPhone / iPad";
                d.Mode = "Увімкнено";
                d.State = DeviceState.Ok;
            }
            else return null;   // клавіатури, адаптери тощо
            return d;
        }
        bool known = AndroidVendors.TryGetValue(g.Vid, out string? vendor);
        if (!known && !g.Adb && !g.Boot) return null;
        var a = new DeviceInfo { Vid = g.Vid, Pid = g.Pid, Serial = g.Serial, Transport = "usb" };
        a.Name = g.Mtp && g.Name.Length > 0 ? g.Name : vendor ?? "Android-пристрій";
        if (g.Vid == "04E8" && pid == 0x685D) { a.Name = "Samsung"; a.Mode = "Download Mode (Odin)"; a.State = DeviceState.Service; }
        else if (g.Vid == "05C6" && pid == 0x9008) { a.Name = "Qualcomm-пристрій"; a.Mode = "EDL (Qualcomm 9008)"; a.State = DeviceState.Danger; }
        else if (g.Vid == "0E8D" && pid is 0x0003 or 0x2000) { a.Name = "MediaTek-пристрій"; a.Mode = pid == 0x0003 ? "MediaTek BROM" : "MediaTek Preloader"; a.State = DeviceState.Danger; }
        else if (g.Boot) { a.Mode = "Fastboot / Bootloader"; a.State = DeviceState.Service; }
        else if (g.Adb) { a.Mode = "Увімкнено · налагодження USB"; a.State = DeviceState.Ok; }
        else if (known) { a.Mode = "Увімкнено · лише файли (увімкни налагодження USB)"; a.State = DeviceState.Attention; }
        else return null;
        return a;
    }

    static string Prop(string text, string key) =>
        Regex.Match(text, Regex.Escape(key) + @":(\S+)") is { Success: true } m ? m.Groups[1].Value.Replace('_', ' ') : "";

    /// <summary>Пристрої, видимі через adb і fastboot (з подробицями).</summary>
    static List<DeviceInfo> AdbDevices()
    {
        var list = new List<DeviceInfo>();
        string? adb = Adb, fb = Fastboot;
        if (adb != null)
        {
            foreach (string line in Run(adb, "devices -l", 6000).Split('\n'))
            {
                var parts = line.Trim().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 || line.StartsWith("List of") || line.StartsWith('*')) continue;
                var d = new DeviceInfo { Serial = parts[0], Transport = "adb", AdbState = parts[1] };
                string model = Prop(line, "model");
                d.Name = model.Length > 0 ? model : "Android-пристрій";
                (d.Mode, d.State) = d.AdbState switch
                {
                    "device" => ("Увімкнено · налагодження USB", DeviceState.Ok),
                    "recovery" => ("Recovery", DeviceState.Attention),
                    "sideload" => ("Sideload (встановлення оновлення)", DeviceState.Attention),
                    "rescue" => ("Rescue", DeviceState.Attention),
                    "unauthorized" => ("Підтверди налагодження на телефоні", DeviceState.Attention),
                    "offline" => ("Не відповідає (offline)", DeviceState.Danger),
                    _ => (d.AdbState, DeviceState.Attention),
                };
                if (d.AdbState is "device" or "recovery")
                {
                    string o = Run(adb, "-s " + d.Serial + " shell \"getprop ro.product.manufacturer; getprop ro.product.model; getprop ro.build.version.release; " +
                                        "getprop ro.build.version.security_patch; getprop ro.build.display.id; getprop ro.boot.flash.locked; getprop ro.boot.verifiedbootstate; " +
                                        "getprop ro.product.cpu.abi; dumpsys battery | grep level\"", 6000);
                    var v = o.Replace("\r", "").Split('\n');
                    string At(int i) => i < v.Length ? v[i].Trim() : "";
                    if (At(1).Length > 0) d.Name = (At(0).Length > 0 ? Cap(At(0)) + " " : "") + At(1);
                    Add(d, "Android", At(2));
                    Add(d, "Безпековий патч", At(3));
                    Add(d, "Збірка", At(4));
                    Add(d, "Завантажувач", At(5) == "0" ? "розблоковано" : At(5) == "1" ? "заблоковано" : "");
                    Add(d, "Verified Boot", At(6));
                    Add(d, "Процесор (ABI)", At(7));
                    if (Regex.Match(o, @"level:\s*(\d+)") is { Success: true } lv) Add(d, "Заряд", lv.Groups[1].Value + " %");
                }
                list.Add(d);
            }
        }
        if (fb != null)
        {
            foreach (string line in Run(fb, "devices", 5000).Split('\n'))
            {
                var parts = line.Trim().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) continue;
                var d = new DeviceInfo
                {
                    Serial = parts[0], Transport = "fastboot", AdbState = parts[1], State = DeviceState.Service,
                    Mode = parts[1] == "fastbootd" ? "Fastbootd (userspace)" : "Fastboot / Bootloader",
                };
                string o = Run(fb, "-s " + d.Serial + " getvar all", 6000);
                string product = Var(o, "product");
                d.Name = product.Length > 0 ? product : "Android-пристрій";
                Add(d, "Завантажувач", Var(o, "unlocked") == "yes" ? "розблоковано" : Var(o, "unlocked") == "no" ? "заблоковано" : "");
                Add(d, "Активний слот", Var(o, "current-slot"));
                Add(d, "Версія завантажувача", Var(o, "version-bootloader"));
                Add(d, "Версія радіо", Var(o, "version-baseband"));
                list.Add(d);
            }
        }
        return list;
    }

    static string Var(string o, string key)
    {
        var m = Regex.Match(o, @"\(bootloader\)\s*" + Regex.Escape(key) + @":\s*(\S+)");
        if (!m.Success) m = Regex.Match(o, "^" + Regex.Escape(key) + @":\s*(\S+)", RegexOptions.Multiline);
        return m.Success ? m.Groups[1].Value : "";
    }

    static string Cap(string s) => s.Length == 0 ? s : char.ToUpper(s[0]) + s[1..];

    static void Add(DeviceInfo d, string k, string v)
    {
        if (!string.IsNullOrEmpty(v)) d.Props.Add(new KeyValuePair<string, string>(k, v));
    }

    /// <summary>Усі підключені пристрої. Android з adb/fastboot — з подробицями; решта — за USB-ідентифікаторами.</summary>
    public static List<DeviceInfo> Detect()
    {
        var pnp = UsbDevices();
        var rich = AdbDevices();
        var res = new List<DeviceInfo>(rich);
        foreach (var g in pnp)
        {
            if (FromPnp(g) is not { } d) continue;
            // Пристрій, який уже бачить adb чи fastboot, не дублюємо.
            if (d.Kind == DeviceKind.Android && rich.Any(r =>
                    (g.Serial.Length > 0 && r.Serial.Equals(g.Serial, StringComparison.OrdinalIgnoreCase)) ||
                    (g.Adb && r.Transport == "adb") || (g.Boot && r.Transport == "fastboot")))
                continue;
            res.Add(d);
        }
        return res;
    }

    /// <summary>Підпис списку — щоб оновлювати сторінку лише коли щось змінилось.</summary>
    public static string Signature(IEnumerable<DeviceInfo> list) =>
        string.Join(";", list.Select(d => d.Key + "|" + d.Name + "|" + d.Props.Count));
}
