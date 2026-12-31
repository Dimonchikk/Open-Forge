// Open Forge — Windows API для агента: вікна, знімки, мишка й клавіатура (без WinForms).
// Клавіші — у синтаксисі SendKeys: {ENTER}, {TAB}, {F5}, ^s (Ctrl+S), +{TAB} (Shift+Tab), %{F4} (Alt+F4), ~ — Enter.
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace OpenForge.Core.Agent;

internal static class AgentNative
{
    internal delegate bool EnumProc(IntPtr h, IntPtr lp);

    [StructLayout(LayoutKind.Sequential)] internal struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] internal struct POINT { public int X, Y; }

    [DllImport("user32.dll")] internal static extern bool EnumWindows(EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] internal static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr lp);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] internal static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] internal static extern int GetClassName(IntPtr h, StringBuilder sb, int max);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] internal static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] internal static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] internal static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
    [DllImport("user32.dll")] internal static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] internal static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] internal static extern bool AttachThreadInput(uint a, uint b, bool attach);
    [DllImport("user32.dll")] internal static extern bool BringWindowToTop(IntPtr h);
    [DllImport("kernel32.dll")] internal static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] internal static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] internal static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] internal static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern short VkKeyScan(char c);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);

    internal static Rectangle RectOf(RECT r) => Rectangle.FromLTRB(r.L, r.T, r.R, r.B);

    internal static Rectangle VirtualScreen =>
        new(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));

    internal static string WText(IntPtr h, bool cls)
    {
        var sb = new StringBuilder(512);
        if (cls) GetClassName(h, sb, sb.Capacity); else GetWindowText(h, sb, sb.Capacity);
        return sb.ToString();
    }

    internal static int PidOf(IntPtr h)
    {
        int pid = 0;
        if (h != IntPtr.Zero) GetWindowThreadProcessId(h, out pid);
        return pid;
    }

    // ── картинки ──

    /// <summary>PNG у base64, зменшений так, щоб довша сторона була не більша за 1600 px.</summary>
    internal static string Encode(Bitmap bmp)
    {
        double scale = EncodeScale(bmp.Width, bmp.Height);
        using var ms = new MemoryStream();
        if (scale >= 1) bmp.Save(ms, ImageFormat.Png);
        else
        {
            int w = Math.Max(1, (int)(bmp.Width * scale)), h = Math.Max(1, (int)(bmp.Height * scale));
            using var small = new Bitmap(w, h);
            using (var g = Graphics.FromImage(small))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(bmp, 0, 0, w, h);
            }
            small.Save(ms, ImageFormat.Png);
        }
        return Convert.ToBase64String(ms.ToArray());
    }

    internal static string? FromFile(string path)
    {
        try
        {
            using var img = new Bitmap(path);
            return Encode(img);
        }
        catch (Exception e) when (e is ArgumentException or IOException or ExternalException) { return null; }
    }

    internal static double EncodeScale(int w, int h) => Math.Min(1.0, 1600.0 / Math.Max(1, Math.Max(w, h)));

    // ── мишка ──

    const uint LDown = 0x02, LUp = 0x04, RDown = 0x08, RUp = 0x10;

    internal static void ClickAt(Point p, bool right, bool twice)
    {
        SetCursorPos(p.X, p.Y);
        Thread.Sleep(80);
        for (int i = 0; i < (twice ? 2 : 1); i++)
        {
            mouse_event(right ? RDown : LDown, 0, 0, 0, UIntPtr.Zero);
            mouse_event(right ? RUp : LUp, 0, 0, 0, UIntPtr.Zero);
            if (twice) Thread.Sleep(60);
        }
    }

    // ── клавіатура ──

    [StructLayout(LayoutKind.Sequential)]
    struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }

    [StructLayout(LayoutKind.Explicit)]
    struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }

    [StructLayout(LayoutKind.Sequential)]
    struct INPUT { public uint type; public InputUnion u; }

    const uint KeyUp = 0x0002, Unicode = 0x0004, Extended = 0x0001;

    static readonly Dictionary<string, byte> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ENTER"] = 0x0D, ["TAB"] = 0x09, ["ESC"] = 0x1B, ["ESCAPE"] = 0x1B, ["BACKSPACE"] = 0x08, ["BS"] = 0x08, ["BKSP"] = 0x08,
        ["DELETE"] = 0x2E, ["DEL"] = 0x2E, ["INSERT"] = 0x2D, ["INS"] = 0x2D, ["HOME"] = 0x24, ["END"] = 0x23,
        ["PGUP"] = 0x21, ["PGDN"] = 0x22, ["UP"] = 0x26, ["DOWN"] = 0x28, ["LEFT"] = 0x25, ["RIGHT"] = 0x27,
        ["SPACE"] = 0x20, ["CAPSLOCK"] = 0x14, ["PRTSC"] = 0x2C, ["BREAK"] = 0x13,
    };

    static bool IsExtended(byte vk) => vk is >= 0x21 and <= 0x28 or 0x2D or 0x2E;

    static void Vk(byte vk, bool up) => keybd_event(vk, 0, (up ? KeyUp : 0) | (IsExtended(vk) ? Extended : 0), UIntPtr.Zero);

    static void Press(byte vk, List<byte> mods)
    {
        foreach (var m in mods) Vk(m, false);
        Vk(vk, false);
        Vk(vk, true);
        for (int i = mods.Count - 1; i >= 0; i--) Vk(mods[i], true);
        Thread.Sleep(15);
    }

    static void TypeChar(char c)
    {
        var inputs = new INPUT[2];
        inputs[0].type = inputs[1].type = 1;
        inputs[0].u.ki = new KEYBDINPUT { wScan = c, dwFlags = Unicode };
        inputs[1].u.ki = new KEYBDINPUT { wScan = c, dwFlags = Unicode | KeyUp };
        SendInput(2, inputs, Marshal.SizeOf<INPUT>());
        Thread.Sleep(5);
    }

    static void CharWithMods(char c, List<byte> mods)
    {
        if (mods.Count == 0) { TypeChar(c); return; }
        short scan = VkKeyScan(c);
        if (scan == -1) { TypeChar(c); return; }
        var all = new List<byte>(mods);
        if ((scan & 0x100) != 0 && !all.Contains(0x10)) all.Add(0x10);
        Press((byte)(scan & 0xFF), all);
    }

    /// <summary>Натиснути клавіші в синтаксисі SendKeys.</summary>
    internal static void SendKeys(string spec)
    {
        var mods = new List<byte>();
        int i = 0;
        while (i < spec.Length)
        {
            char c = spec[i];
            if (c is '^' or '+' or '%')
            {
                mods.Add(c == '^' ? (byte)0x11 : c == '+' ? (byte)0x10 : (byte)0x12);
                i++;
                continue;
            }
            if (c == '(' && mods.Count > 0)
            {
                // ^(ab) — модифікатор тримається для всієї групи
                int end = spec.IndexOf(')', i + 1);
                if (end < 0) end = spec.Length;
                foreach (char g in spec[(i + 1)..end]) CharWithMods(g, mods);
                mods.Clear();
                i = end + 1;
                continue;
            }
            if (c == '{')
            {
                int end = spec.IndexOf('}', i + 2 <= spec.Length ? i + 2 : i + 1);
                if (end < 0) { CharWithMods(c, mods); mods.Clear(); i++; continue; }
                string name = spec[(i + 1)..end];
                int repeat = 1;
                int space = name.LastIndexOf(' ');
                if (space > 0 && int.TryParse(name[(space + 1)..], out int r)) { repeat = Math.Clamp(r, 1, 200); name = name[..space]; }
                for (int k = 0; k < repeat; k++)
                {
                    if (Named.TryGetValue(name, out byte vk)) Press(vk, mods);
                    else if (name.Length >= 2 && (name[0] == 'F' || name[0] == 'f') && int.TryParse(name[1..], out int f) && f is >= 1 and <= 24) Press((byte)(0x70 + f - 1), mods);
                    else foreach (char ch in name) CharWithMods(ch, mods);
                }
                mods.Clear();
                i = end + 1;
                continue;
            }
            if (c == '~') Press(0x0D, mods);
            else if (c == '\n') Press(0x0D, mods);
            else if (c != '\r') CharWithMods(c, mods);
            mods.Clear();
            i++;
        }
    }

    /// <summary>Звичайний текст → синтаксис SendKeys (спецсимволи в дужках, перенос рядка — Enter).</summary>
    internal static string EscapeKeys(string s)
    {
        var sb = new StringBuilder();
        foreach (char c in s)
        {
            if ("+^%~(){}[]".IndexOf(c) >= 0) sb.Append('{').Append(c).Append('}');
            else if (c == '\n') sb.Append("{ENTER}");
            else if (c != '\r') sb.Append(c);
        }
        return sb.ToString();
    }
}
