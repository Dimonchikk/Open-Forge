// Open Forge — «/selftest <папка>»: справжня перевірка з запущеною Ollama і встановленими моделями.
// Проходить чат (дві репліки), Моделі, Порівняння, агента в «Коді»; пише звіт report.txt і знімки.
using System.IO;
using System.Windows;
using OpenForge.App.Theme;
using OpenForge.Core.Storage;

namespace OpenForge.App.Shell;

public partial class MainWindow
{
    async Task SelfTestAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        string report = Path.Combine(dir, "report.txt");
        void Log(string line) { File.AppendAllText(report, $"{DateTime.Now:HH:mm:ss} {line}\n"); }
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.Error) && !string.IsNullOrEmpty(vm.Error)) Log("ПОМИЛКА В ПРОГРАМІ: " + vm.Error);
        };
        Width = 1320; Height = 860; Left = 0; Top = 0;
        ThemeService.SetMode(ThemeMode.Light);
        int n = 0;
        async Task Shot(string name, int wait = 900) { await Task.Delay(wait); Save(Path.Combine(dir, $"t{++n:00}-{name}.png")); }

        try
        {
            await Task.Delay(1500);
            Log($"Ollama запущена: {vm.OllamaRunning}");
            await vm.Chat.RefreshModelsAsync();
            Log("Моделі: " + string.Join(", ", vm.Chat.Models));
            if (vm.Chat.Models.Count == 0) { Log("FAIL: немає моделей"); return; }

            // ── Чат: дві репліки, друга перевіряє, що модель пам'ятає розмову ──
            vm.Page = Page.Chat;
            vm.Chat.NewChat();
            vm.Chat.Model = vm.Chat.Models.FirstOrDefault(m => m.Contains("qwen")) ?? vm.Chat.Models[0];
            Log("Модель чату: " + vm.Chat.Model);
            foreach (string q in new[] { "Поясни одним реченням, що таке Python.", "Тепер перекажи це трьома короткими пунктами." })
            {
                vm.Chat.Input = q;
                var t0 = DateTime.Now;
                if (!vm.Chat.SendCommand.CanExecute(null)) { Log("FAIL: «Надіслати» недоступна"); break; }
                await vm.Chat.SendCommand.ExecuteAsync(null);
                while (vm.Chat.Busy && DateTime.Now - t0 < TimeSpan.FromMinutes(4)) await Task.Delay(400);
                var last = vm.Chat.Messages.LastOrDefault();
                Log($"Чат «{q}» → {(DateTime.Now - t0).TotalSeconds:0.0} с, статистика «{last?.Stats}», помилка «{last?.Error}», відповідь: {last?.Text?.Replace('\n', ' ')}");
                if (last == null || string.IsNullOrWhiteSpace(last.Text)) Log("FAIL: порожня відповідь");
            }
            await Shot("chat-real", 1200);
            Log("Чатів у списку: " + vm.Chat.Recent.Count);
            await ChatFeaturesTestAsync(Log, Shot);
            await ProjectsTestAsync(Log, Shot);
            await ArtifactTestAsync(Log, Shot);

            vm.Page = Page.Models;
            await Shot("models-installed", 3500);
            // ── Експорт розмови ──
            try
            {
                var conv = Core.Chat.ChatStore.All().Select(c => Core.Chat.ChatStore.Open(c.Id)).FirstOrDefault(c => c?.Messages.Any(m => m.Content.Contains("Python")) == true);
                if (conv != null)
                {
                    string md = Services.ChatExport.ToMarkdown(conv);
                    Log($"Експорт Markdown: {md.Length} символів, є питання: {md.Contains("Python")}");
                    string docx = Path.Combine(dir, "export.docx");
                    Services.ChatExport.SaveDocx(conv, docx);
                    Log($"Експорт DOCX: {new FileInfo(docx).Length} байт");
                    string pdf = Path.Combine(dir, "export.pdf");
                    await Services.ChatExport.SavePdfAsync(conv, pdf);
                    Log($"Експорт PDF: {(File.Exists(pdf) ? new FileInfo(pdf).Length + " байт" : "FAIL — файлу немає")}");
                }
                else Log("FAIL: збережений чат не читається");
            }
            catch (Exception e) { Log("FAIL експорт: " + e.Message); }

            vm.Page = Page.Compare;
            await Task.Delay(1500);
            if (comparePage != null)
                Log("Порівняння:\n" + await comparePage.SelfTestAsync("Назви столицю України одним словом.", TimeSpan.FromMinutes(4)));
            await Shot("compare-ready", 1000);
            vm.Page = Page.Devices;
            await Shot("devices", 2000);

            // ── Агент ──
            string proj = Path.Combine(Path.GetTempPath(), "AgentTest");
            if (Directory.Exists(proj)) Directory.Delete(proj, true);
            Directory.CreateDirectory(proj);
            vm.Mode = AppMode.Code;
            vm.ProjectFolder = proj;
            vm.Page = Page.Code;
            await Task.Delay(2500);
            if (codePage != null)
            {
                string feed = await codePage.SelfTestAsync("Створи файл hello.py, який друкує Hello, Open Forge!, і запусти його.", TimeSpan.FromMinutes(6));
                Log("Агент:\n" + feed);
                Log("Файл hello.py є: " + File.Exists(Path.Combine(proj, "hello.py")) +
                    (File.Exists(Path.Combine(proj, "hello.py")) ? " → " + File.ReadAllText(Path.Combine(proj, "hello.py")).Replace('\n', ' ') : ""));
            }
            else Log("FAIL: сторінка «Код» не створилась");
            await Shot("agent-real", 1500);
            await CodeSessionsTestAsync(Log, Shot, proj);
            await PagesTestAsync(Log, Shot);

            ThemeService.SetMode(ThemeMode.Dark);
            vm.Mode = AppMode.Chat;
            vm.Page = Page.Chat;
            await Shot("chat-real-dark", 1500);
            Log("ГОТОВО");
        }
        catch (Exception e) { Log("ВИНЯТОК: " + e); }
        finally { Application.Current.Shutdown(); }
    }
}
