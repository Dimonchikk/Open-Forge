// Open Forge — агент бачить і керує вікнами програм, які сам запустив: знімок вікна одразу після запуску,
// список кнопок і полів (UI Automation Windows), клік по кнопці чи меню за текстом або за координатами
// зі скріншота, введення тексту, клавіші. Після кожної дії — новий знімок, як у людини, що тестує програму.
// Вікнами, які були відкриті до роботи агента (вікна користувача), агент не керує.
using System.Collections;
using System.Drawing;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using OpenForge.Core.Chat;
using static OpenForge.Core.Agent.AgentNative;

namespace OpenForge.Core.Agent;

public sealed partial class AgentRunner
{
    sealed class Win { public IntPtr H; public string Title = "", Class = ""; public int Pid; public Rectangle R; }

    static bool InFront(Win w) => PidOf(GetForegroundWindow()) == w.Pid;

    // Windows часто не дає фоновій програмі забрати фокус — пробуємо кілька способів і чесно кажемо, якщо не вийшло
    // (тоді клавіш і кліків мишкою НЕ буде — щоб не надрукувати в чужому вікні).
    static bool Front(Win w)
    {
        if (IsIconic(w.H)) ShowWindow(w.H, 9);
        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (InFront(w)) return true;
            IntPtr fg = GetForegroundWindow();
            uint fgThread = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out _), me = GetCurrentThreadId();
            keybd_event(0x12, 0, 0, UIntPtr.Zero);
            keybd_event(0x12, 0, 2, UIntPtr.Zero);
            if (fgThread != 0 && fgThread != me) AttachThreadInput(me, fgThread, true);
            BringWindowToTop(w.H);
            SetForegroundWindow(w.H);
            if (fgThread != 0 && fgThread != me) AttachThreadInput(me, fgThread, false);
            Thread.Sleep(250);
        }
        return InFront(w);
    }

    const string NoFocus = "Windows не дав вивести вікно програми на передній план, тому клавіші й кліки мишкою скасовано " +
                           "(інакше вони потрапили б у чуже вікно). Спробуй дію з target — кнопки й поля натискаються без мишки — або попроси користувача клікнути у вікно програми.";

    static List<Win> TopWindows()
    {
        var list = new List<Win>();
        int self = Environment.ProcessId;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            if (!GetWindowRect(h, out var r) || r.R - r.L < 40 || r.B - r.T < 30) return true;
            GetWindowThreadProcessId(h, out int pid);
            if (pid == self) return true;
            list.Add(new Win { H = h, Title = WText(h, false), Class = WText(h, true), Pid = pid, R = RectOf(r) });
            return true;
        }, IntPtr.Zero);
        return list;
    }

    // Вікна користувача (були до роботи агента) і процеси, чиї вікна відкрив агент.
    HashSet<IntPtr> userWindows = [];
    readonly HashSet<int> minePids = [];

    void RememberUserWindows()
    {
        var set = new HashSet<IntPtr>();
        try { foreach (var w in TopWindows()) if (!minePids.Contains(w.Pid)) set.Add(w.H); }
        catch (Exception e) when (e is not OutOfMemoryException) { }
        userWindows = set;
    }

    bool Mine(Win w) => minePids.Contains(w.Pid) || !userWindows.Contains(w.H);

    Win? FindWin(string title)
    {
        Win? best = null;
        int Score(Win w) => (Mine(w) ? 2 : 0) + (string.Equals(w.Title, title, StringComparison.OrdinalIgnoreCase) ? 1 : 0);
        foreach (var w in TopWindows())
        {
            if (w.Title.Length == 0 || w.Title.IndexOf(title, StringComparison.OrdinalIgnoreCase) < 0) continue;
            if (best == null || Score(w) > Score(best)) best = w;
        }
        return best;
    }

    string MyTitles()
    {
        var names = new List<string>();
        foreach (var w in TopWindows())
            if (Mine(w) && w.Title.Length > 0 && !names.Contains("«" + w.Title + "»")) names.Add("«" + w.Title + "»");
        return names.Count == 0 ? "жодного" : string.Join(", ", names);
    }

    // ── знімки вікон ──

    IntPtr shotHwnd;
    Point shotOrigin;
    double shotScale = 1;
    Size shotSize;

    bool ShotHwnd(Win w)
    {
        if (IsIconic(w.H))
        {
            ShowWindow(w.H, 9);
            Thread.Sleep(400);
            if (GetWindowRect(w.H, out var rr)) w.R = RectOf(rr);
        }
        if (w.R.Width < 10 || w.R.Height < 10) return false;
        using (var bmp = new Bitmap(w.R.Width, w.R.Height))
        {
            using (var g = Graphics.FromImage(bmp))
            {
                IntPtr hdc = g.GetHdc();
                try { PrintWindow(w.H, hdc, 2); }
                finally { g.ReleaseHdc(hdc); }
            }
            AddShot(Encode(bmp));
        }
        RememberShot(w.H, w.R);
        return true;
    }

    // Ділянка екрана: вікно разом з меню й діалогами, що відкрились після кліку.
    bool ShotScreen(Win w)
    {
        var area = w.R;
        foreach (var o in TopWindows())
            if (o.Pid == w.Pid && o.H != w.H && Mine(o)) area = Rectangle.Union(area, o.R);
        area.Intersect(VirtualScreen);
        if (area.Width < 10 || area.Height < 10) return ShotHwnd(w);
        using (var bmp = new Bitmap(area.Width, area.Height))
        {
            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(area.Location, Point.Empty, area.Size);
            AddShot(Encode(bmp));
        }
        RememberShot(w.H, area);
        return true;
    }

    void RememberShot(IntPtr h, Rectangle area)
    {
        shotHwnd = h;
        shotOrigin = area.Location;
        shotScale = EncodeScale(area.Width, area.Height);
        shotSize = new Size((int)(area.Width * shotScale), (int)(area.Height * shotScale));
    }

    string ShotNote() => ModelSeesImages
        ? $" Скріншот ({shotSize.Width}×{shotSize.Height} px) надіслано тобі наступним повідомленням; координати x,y для кліку бери з нього."
        : "";

    string AutoShotAfterStart(HashSet<IntPtr> before)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Win? found = null;
        while (sw.ElapsedMilliseconds < 9000 && !cancel)
        {
            foreach (var w in TopWindows())
                if (!before.Contains(w.H) && w.Title.Length > 0 && w.R.Width > 120 && w.R.Height > 80) { found = w; break; }
            if (found != null) break;
            Thread.Sleep(400);
        }
        if (found == null) return "\nНового вікна не з'явилось (консольна програма, сервер або програма ще запускається).";
        minePids.Add(found.Pid);
        Thread.Sleep(900);
        if (GetWindowRect(found.H, out var r)) found.R = RectOf(r);
        if (!ShotHwnd(found)) return "\nВідкрилось вікно «" + found.Title + "», але зробити знімок не вдалося.";
        return "\nВідкрилось вікно «" + found.Title + "»; знімок показано користувачу." + ShotNote() + Elements(found);
    }

    bool ShotWindow(string title, out string result)
    {
        var w = FindWin(title);
        if (w == null) { result = "вікно з назвою «" + title + "» не знайдено. Відкриті вікна програм агента: " + MyTitles(); return false; }
        if (!Mine(w)) { result = "«" + w.Title + "» — вікно користувача, відкрите ще до початку роботи. Агент працює лише з програмами, які запустив сам."; return false; }
        if (!ShotHwnd(w)) { result = "вікно згорнуте або порожнє"; return false; }
        result = "знімок вікна «" + w.Title + "» зроблено й показано користувачу." + ShotNote() + Elements(w);
        return true;
    }

    // ── UI Automation (кнопки, поля, меню) — через рефлексію, без прямих посилань на збірки ──

    sealed class El { public string Name = "", Type = ""; public Rectangle R; public object? Obj; }

    static Assembly? uiaClient;
    static Type? scopeType;
    static bool uiaTried;

    static bool LoadUia()
    {
        if (uiaTried) return uiaClient != null;
        uiaTried = true;
        try
        {
            uiaClient = Assembly.Load("UIAutomationClient");
            var types = Assembly.Load("UIAutomationTypes");
            scopeType = types.GetType("System.Windows.Automation.TreeScope");
        }
        catch (Exception e) when (e is IOException or BadImageFormatException or FileLoadException)
        {
            uiaClient = null;
        }
        return uiaClient != null && scopeType != null;
    }

    static object? Prop(object? o, string name) => o?.GetType().GetProperty(name)?.GetValue(o, null);

    static bool TryPattern(object? el, string patternType, out object? pattern)
    {
        pattern = null;
        if (el == null || uiaClient == null) return false;
        try
        {
            var pt = uiaClient.GetType("System.Windows.Automation." + patternType);
            object? id = pt?.GetField("Pattern")?.GetValue(null);
            var m = el.GetType().GetMethod("TryGetCurrentPattern");
            if (id == null || m == null) return false;
            var args = new object?[] { id, null };
            if (m.Invoke(el, args) is not true) return false;
            pattern = args[1];
            return pattern != null;
        }
        catch (Exception e) when (e is TargetInvocationException or InvalidOperationException or ArgumentException) { return false; }
    }

    static bool UiaPress(object? el)
    {
        try
        {
            if (TryPattern(el, "InvokePattern", out var p)) { p!.GetType().GetMethod("Invoke")!.Invoke(p, null); return true; }
            if (TryPattern(el, "TogglePattern", out p)) { p!.GetType().GetMethod("Toggle")!.Invoke(p, null); return true; }
            if (TryPattern(el, "SelectionItemPattern", out p)) { p!.GetType().GetMethod("Select")!.Invoke(p, null); return true; }
            if (TryPattern(el, "ExpandCollapsePattern", out p)) { p!.GetType().GetMethod("Expand")!.Invoke(p, null); return true; }
        }
        catch (Exception e) when (e is TargetInvocationException or InvalidOperationException) { }
        return false;
    }

    static bool UiaSetText(object? el, string text)
    {
        try
        {
            if (!TryPattern(el, "ValuePattern", out var p)) return false;
            if (Prop(Prop(p, "Current"), "IsReadOnly") is true) return false;
            p!.GetType().GetMethod("SetValue")!.Invoke(p, new object[] { text.Replace("\r\n", "\n").Replace("\n", "\r\n") });
            return true;
        }
        catch (Exception e) when (e is TargetInvocationException or InvalidOperationException) { return false; }
    }

    static List<El> UiElements(IntPtr h)
    {
        var list = new List<El>();
        if (!LoadUia()) return list;
        var t = new Thread(() =>
        {
            try
            {
                var ae = uiaClient!.GetType("System.Windows.Automation.AutomationElement")!;
                var condT = uiaClient.GetType("System.Windows.Automation.Condition")!;
                object cond = condT.GetField("TrueCondition")!.GetValue(null)!;
                object? rootEl = ae.GetMethod("FromHandle")!.Invoke(null, new object[] { h });
                if (ae.GetMethod("FindAll", new[] { scopeType!, condT })!.Invoke(rootEl, new object[] { Enum.ToObject(scopeType!, 4), cond }) is not IEnumerable all) return;
                int n = 0;
                foreach (object e in all)
                {
                    if (++n > 1500) break;
                    try
                    {
                        object? cur = Prop(e, "Current");
                        string name = (Prop(cur, "Name") as string ?? "").Trim();
                        if (name.Length == 0 || name.Length > 80) continue;
                        if (Prop(cur, "IsOffscreen") is true) continue;
                        object? rect = Prop(cur, "BoundingRectangle");
                        if (rect == null || Prop(rect, "IsEmpty") is true) continue;
                        var r = new Rectangle((int)(double)Prop(rect, "X")!, (int)(double)Prop(rect, "Y")!,
                                              (int)(double)Prop(rect, "Width")!, (int)(double)Prop(rect, "Height")!);
                        if (r.Width < 2 || r.Height < 2) continue;
                        string type = Prop(cur, "LocalizedControlType") as string ?? "";
                        lock (list) list.Add(new El { Name = name, Type = type, R = r, Obj = e });
                    }
                    catch (Exception x) when (x is not OutOfMemoryException) { }
                }
            }
            catch (Exception x) when (x is not OutOfMemoryException) { }
        }) { IsBackground = true };
        t.SetApartmentState(ApartmentState.MTA);
        t.Start();
        t.Join(8000);   // дуже складні вікна не мають зупиняти агента
        lock (list) return new List<El>(list);
    }

    List<El> AllElements(Win w)
    {
        var list = UiElements(w.H);
        foreach (var o in TopWindows())
            if (o.Pid == w.Pid && o.H != w.H && Mine(o)) list.AddRange(UiElements(o.H));
        if (list.Count == 0)
            EnumChildWindows(w.H, (c, _) =>
            {
                if (!IsWindowVisible(c)) return true;
                string t = WText(c, false).Trim();
                if (t.Length > 0 && t.Length <= 80 && GetWindowRect(c, out var r))
                    list.Add(new El { Name = t, Type = WText(c, true).Contains("BUTTON", StringComparison.OrdinalIgnoreCase) ? "кнопка" : "", R = RectOf(r) });
                return true;
            }, IntPtr.Zero);
        return list;
    }

    string Elements(Win w)
    {
        List<El> els;
        try { els = AllElements(w); }
        catch (Exception e) when (e is not OutOfMemoryException) { return ""; }
        if (els.Count == 0) return "";
        var sb = new StringBuilder("\nЕлементи у вікні (тип: назва):");
        var seen = new HashSet<string>();
        int n = 0;
        foreach (var e in els)
        {
            string line = (e.Type.Length > 0 ? e.Type + ": " : "") + e.Name;
            if (!seen.Add(line)) continue;
            sb.Append("\n- ").Append(line);
            if (++n >= 45) { sb.Append("\n- …"); break; }
        }
        return sb.ToString();
    }

    static bool Num(string v, out int n)
    {
        n = 0;
        if (!double.TryParse(v.Trim().Trim('"'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d)) return false;
        n = (int)Math.Round(d);
        return true;
    }

    static string Norm(string s) => Regex.Replace(s.Replace("&", ""), @"\s+", " ").Trim().ToLowerInvariant();

    El? FindEl(Win w, string target)
    {
        string t = Norm(target);
        El? exact = null, part = null;
        foreach (var e in AllElements(w))
        {
            string n = Norm(e.Name);
            if (n == t) { if (exact == null || e.R.Width * e.R.Height < exact.R.Width * exact.R.Height) exact = e; }
            else if (part == null && n.Contains(t)) part = e;
        }
        return exact ?? part;
    }

    // Клік мишкою — лише якщо під курсором справді вікно цієї програми.
    static bool ClickSafe(Win w, Point p, bool right, bool twice)
    {
        IntPtr under = WindowFromPoint(new POINT { X = p.X, Y = p.Y });
        if (PidOf(GetAncestor(under, 2)) != w.Pid && PidOf(under) != w.Pid) return false;
        ClickAt(p, right, twice);
        return true;
    }

    bool WindowAction(ToolCall a, out string result)
    {
        string title = a.Arg("title"), action = a.Arg("action").ToLowerInvariant(), target = a.Arg("target"), text = a.Arg("text");
        if (action.Length == 0) action = "click";
        var w = FindWin(title);
        if (w == null) { result = "вікно з назвою «" + title + "» не знайдено. Відкриті вікна програм агента: " + MyTitles(); return false; }
        if (!Mine(w)) { result = "«" + w.Title + "» — вікно користувача, відкрите ще до початку роботи. Агент керує лише програмами, які запустив сам."; return false; }

        string did;
        if (action == "close")
        {
            PostMessage(w.H, 0x0010, IntPtr.Zero, IntPtr.Zero);   // WM_CLOSE — без фокусу
            Thread.Sleep(900);
            result = IsWindow(w.H) && IsWindowVisible(w.H)
                ? "вікну надіслано команду закритися, але воно ще відкрите (можливо, питає підтвердження)"
                : "вікно «" + w.Title + "» закрито";
            var still = FindWin(title);
            if (still != null && Mine(still)) { ShotScreen(still); result += "." + ShotNote() + Elements(still); }
            return true;
        }

        if (action == "key")
        {
            if (text.Length == 0) text = target;
            if (!Front(w)) { result = NoFocus; return false; }
            SendKeys(text);
            did = "натиснуто " + text;
        }
        else
        {
            El? el = null;
            Point? at = null;
            string what = "";
            if (target.Length > 0)
            {
                el = FindEl(w, target);
                if (el == null)
                {
                    result = "елемент «" + target + "» не знайдено у вікні «" + w.Title + "»." + Elements(w) +
                             (ModelSeesImages ? "\nМожна також вказати x і y з останнього скріншота." : "");
                    return false;
                }
                at = new Point(el.R.X + el.R.Width / 2, el.R.Y + el.R.Height / 2);
                what = (el.Type.Length > 0 ? el.Type + " " : "") + "«" + el.Name + "»";
            }
            else if (a.Arguments.ContainsKey("x") && a.Arguments.ContainsKey("y"))
            {
                if (!Num(a.Arg("x"), out int x) || !Num(a.Arg("y"), out int y)) { result = "x і y мають бути числами"; return false; }
                if (shotHwnd == IntPtr.Zero) { result = "спершу зроби скріншот вікна (screenshot_window), щоб координати було від чого рахувати"; return false; }
                at = new Point(shotOrigin.X + (int)Math.Round(x / shotScale), shotOrigin.Y + (int)Math.Round(y / shotScale));
                what = "точку " + x + "," + y;
            }
            else if (action != "type") { result = "вкажи target (текст кнопки, пункту меню чи поля) або x і y зі скріншота"; return false; }

            if (action == "type")
            {
                if (el == null || !UiaSetText(el.Obj, text))
                {
                    if (!Front(w)) { result = NoFocus; return false; }
                    if (at.HasValue && !ClickSafe(w, at.Value, false, false)) { result = "точка " + what + " не належить вікну програми — клік скасовано"; return false; }
                    Thread.Sleep(150);
                    if (!InFront(w)) { result = NoFocus; return false; }
                    SendKeys(EscapeKeys(text));
                }
                did = "введено «" + (text.Length > 60 ? text[..60] + "…" : text) + "»" + (what.Length > 0 ? " у " + what : "");
            }
            else
            {
                bool done = action == "click" && el != null && UiaPress(el.Obj);
                if (!done)
                {
                    if (!Front(w)) { result = NoFocus; return false; }
                    if (!ClickSafe(w, at!.Value, action == "right_click", action == "double_click")) { result = "точка " + what + " не належить вікну програми — клік скасовано"; return false; }
                }
                did = (action == "double_click" ? "двічі клікнуто " : action == "right_click" ? "клікнуто правою кнопкою " : "натиснуто ") + what;
            }
        }

        Thread.Sleep(900);   // дати програмі відреагувати
        var now = FindWin(title) ?? (IsWindow(w.H) ? w : null);
        if (now == null || !IsWindowVisible(now.H))
        {
            result = did + ". Після цього вікно «" + w.Title + "» закрилось. Відкриті вікна програм агента: " + MyTitles();
            return true;
        }
        if (GetWindowRect(now.H, out var rect)) now.R = RectOf(rect);
        ShotScreen(now);
        result = did + ". Новий знімок вікна показано користувачу." + ShotNote() + Elements(now);
        return true;
    }
}
