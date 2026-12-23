// Open Forge — службовий режим «/shots <папка>»: знімає кожен розділ у світлій і темній темі в PNG.
// Потрібен, щоб перевіряти дизайн на справжній Windows (GitHub Actions) без людини біля екрана.
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OpenForge.App.Theme;
using OpenForge.Core.Storage;

namespace OpenForge.App.Shell;

public partial class MainWindow
{
    async Task TakeShotsAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        Width = 1320;
        Height = 860;
        Left = 0;
        Top = 0;
        string demo = Path.Combine(Path.GetTempPath(), "OpenForgeDemo");
        Directory.CreateDirectory(demo);
        File.WriteAllText(Path.Combine(demo, "README.md"), "# Demo\nПроєкт для знімка.");
        File.WriteAllText(Path.Combine(demo, "main.py"), "print('hello')\n");

        // Демо-розмова агента для знімка «code-agent».
        string demo2 = Path.Combine(Path.GetTempPath(), "Calculator");
        Directory.CreateDirectory(demo2);
        File.WriteAllText(Path.Combine(demo2, "calc.py"), "import tkinter as tk\n");
        Core.Agent.AgentSessions.Save(new Core.Agent.AgentSessionData
        {
            Folder = Path.GetFullPath(demo2), Updated = DateTime.Now,
            Files = { Path.Combine(demo2, "calc.py"), Path.Combine(demo2, "README.md") },
            Feed =
            {
                new() { Kind = "user", Text = "Зроби калькулятор на Python з вікном" },
                new() { Kind = "text", Text = "Зроблю простий калькулятор на **tkinter** — він є в Python одразу, нічого ставити не треба." },
                new() { Kind = "step", Text = "Створює calc.py", Ok = true, Summary = "48 рядків", Detail = "import tkinter as tk\n\nroot = tk.Tk()\nroot.title(\"Калькулятор\")" },
                new() { Kind = "step", Text = "Запускає python calc.py", Ok = false, Summary = "NameError: name 'entry' is not defined", Detail = "Traceback (most recent call last):\n  File \"calc.py\", line 12\nNameError: name 'entry' is not defined" },
                new() { Kind = "step", Text = "Змінює calc.py", Ok = true, Summary = "виправлено рядок 12" },
                new() { Kind = "step", Text = "Запускає python calc.py", Ok = true, Summary = "вікно відкрилось" },
                new() { Kind = "notice", Text = "Агент зупинив програму calc.py після перевірки." },
                new() { Kind = "text", Text = "Готово ✅\n\n- `calc.py` — калькулятор з кнопками 0–9, + − × ÷ і «=»\n- Запуск: `python calc.py`\n\nПомилку з `entry` я знайшов при першому запуску й виправив." },
            },
        });

        int n = 0;
        foreach (var mode in new[] { ThemeMode.Light, ThemeMode.Dark })
        {
            ThemeService.SetMode(mode);
            string t = mode == ThemeMode.Light ? "light" : "dark";
            await Task.Delay(800);

            async Task Shot(string name, Action? act = null, int wait = 900)
            {
                try { act?.Invoke(); } catch (Exception e) { File.AppendAllText(Path.Combine(dir, "errors.txt"), $"{name}: {e}\n"); }
                await Task.Delay(wait);
                Save(Path.Combine(dir, $"{++n:00}-{t}-{name}.png"));
            }

            vm.Mode = AppMode.Chat;
            await Shot("chat", () => vm.Page = Page.Chat, 1500);
            await Shot("chat-demo", () =>
            {
                vm.Chat.Messages.Clear();
                vm.Chat.Messages.Add(new Chat.MessageItem(new Core.Chat.StoredMessage { Role = "user", Content = "Як у Python прочитати CSV і порахувати середнє по колонці?" }));
                vm.Chat.Messages.Add(new Chat.MessageItem(new Core.Chat.StoredMessage
                {
                    Role = "assistant", Model = "qwen3:4b", Stats = "42 ток/с · 3.1 с",
                    Thinking = "Користувач хоче простий приклад. Покажу pandas і варіант без бібліотек.",
                    Content = "## Найпростіше — через pandas\n\n1. Встанови бібліотеку: `pip install pandas`\n2. Прочитай файл і візьми колонку:\n\n```python\nimport pandas as pd\n\ndf = pd.read_csv(\"data.csv\")\nprint(df[\"ціна\"].mean())\n```\n\n| Спосіб | Швидкість | Залежності |\n|---|---|---|\n| pandas | висока | pandas |\n| csv | середня | немає |\n\n> Порада: для великих файлів додай `usecols=[\"ціна\"]` — так читається лише потрібна колонка.",
                }));
            }, 1500);
            vm.Chat.Messages.Clear();
            await Shot("models", () => vm.Page = Page.Models, 2000);
            await Shot("knowledge", () => vm.Page = Page.Knowledge);
            await Shot("compare", () => vm.Page = Page.Compare);
            await Shot("devices", () => vm.Page = Page.Devices, 1500);
            foreach (var cat in new[] { "general", "model", "memory", "templates", "storage", "about" })
                await Shot("settings-" + cat, () => { vm.Page = Page.Settings; settingsPage?.Show(cat); });
            vm.Mode = AppMode.Code;
            await Shot("code-empty", () => vm.Page = Page.Code);
            await Shot("code-project", () => vm.ProjectFolder = demo, 1500);
            await Shot("code-agent", () =>
            {
                if (!vm.Chat.Models.Contains("qwen2.5-coder:7b")) { vm.Chat.Models.Add("qwen2.5-coder:7b"); vm.Chat.Models.Add("qwen3:8b"); }
                vm.ProjectFolder = demo2;
            }, 1800);
            vm.Mode = AppMode.Chat;
            vm.Page = Page.Chat;
            await Shot("storage-sheet", () => _ = Sheets.Show(new Views.StorageSheet(firstRun: true, vm), 560));
            Sheets.Close();
            await Shot("ollama-sheet", () => _ = ShowInstallOllamaAsync());
            Sheets.Close();
            await Task.Delay(400);
            await Shot("narrow", () => { Width = 760; }, 1200);
            Width = 1320;
            await Task.Delay(600);
        }
        Application.Current.Shutdown();
    }

    void Save(string file)
    {
        if (Content is not FrameworkElement root) return;
        double w = root.ActualWidth, h = root.ActualHeight;
        if (w < 1 || h < 1) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle((Brush)FindResource("Brush.WindowBg"), null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, w, h));
        }
        var bmp = new RenderTargetBitmap((int)(w * dpi.DpiScaleX), (int)(h * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(file);
        enc.Save(fs);
    }
}
