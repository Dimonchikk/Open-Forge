// Open Forge — «/selftest <папка>»: справжня перевірка з запущеною Ollama і встановленими моделями.
// Пише звіт report.txt (рядки PASS / FAIL) і знімки. Частини незалежні одна від одної, тож їх можна
// запускати окремо й одночасно: змінна OPENFORGE_SELFTEST=chat,projects (порожня — усі частини).
using System.IO;
using System.Windows;
using OpenForge.App.Theme;
using OpenForge.Core.Chat;
using OpenForge.Core.Knowledge;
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

        string[] parts = (Environment.GetEnvironmentVariable("OPENFORGE_SELFTEST") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        bool Part(string name) => parts.Length == 0 || parts.Contains(name, StringComparer.OrdinalIgnoreCase);

        // Своя тимчасова папка в кожного запуску — паралельні тести не заважають одне одному.
        string temp = Path.Combine(Path.GetTempPath(), "OpenForgeTest-" + Environment.ProcessId);
        try
        {
            Directory.CreateDirectory(temp);
            await Task.Delay(1500);
            await vm.Chat.RefreshModelsAsync();
            Log("Моделі: " + string.Join(", ", vm.Chat.Models));
            Check(Log, vm.Chat.Models.Count > 0, "Ollama відповідає, моделі є");
            if (vm.Chat.Models.Count == 0) return;
            vm.Chat.Model = vm.Chat.Models.FirstOrDefault(m => m.Contains("qwen")) ?? vm.Chat.Models[0];

            if (Part("window")) await WindowTestAsync(Log, dir);
            if (Part("library"))
            {
                SettingsStore.Update(s => s.ExtraTools = true);   // «Знання» належать до додаткових інструментів
                LoopGuardTest(Log);
                await LibraryTestAsync(Log, Shot, temp);
            }
            if (Part("chat"))
            {
                await ConversationTestAsync(Log, Shot, dir);
                await ChatFeaturesTestAsync(Log, Shot);
                await ChatOrganizeTestAsync(Log);
            }
            if (Part("projects")) await ProjectsTestAsync(Log, Shot);
            if (Part("artifacts"))
            {
                await ArtifactTestAsync(Log, Shot);
                await PagesTestAsync(Log, Shot);
            }
            if (Part("compare")) await CompareTestAsync(Log, Shot);
            if (Part("code")) await AgentTestAsync(Log, Shot, temp);
            Log("ГОТОВО");
        }
        catch (Exception e) { Log("FAIL ВИНЯТОК: " + e); }
        finally
        {
            try { Directory.Delete(temp, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* програму агента ще не закрито — Windows прибере Temp сама */ }
            Application.Current.Shutdown();
        }
    }

    /// <summary>Дві репліки (модель пам'ятає розмову) і експорт у три формати.</summary>
    async Task ConversationTestAsync(Action<string> log, Func<string, int, Task> shot, string dir)
    {
        log("── Розмова й експорт ──");
        vm.Page = Page.Chat;
        vm.Chat.NewChat();
        string a = await AskAsync("Поясни одним реченням, що таке Python.", log);
        Check(log, a.Trim().Length > 0, "модель відповідає");
        string b = await AskAsync("Про яку мову програмування я щойно питав? Відповідай одним словом.", log);
        Check(log, b.Contains("Python", StringComparison.OrdinalIgnoreCase) || b.Contains("Пайтон", StringComparison.CurrentCultureIgnoreCase), "модель пам'ятає розмову");
        Check(log, vm.Chat.Messages.Last().Stats?.Contains("ток/с") == true, "під відповіддю видно швидкість");
        await shot("chat-real", 900);

        var conv = ChatStore.Open(vm.Chat.CurrentId!);
        Check(log, conv?.Messages.Count == 4, "чат на диску: 4 повідомлення");
        if (conv == null) return;
        Check(log, Services.ChatExport.ToMarkdown(conv).Contains("Python"), "експорт у Markdown");
        string docx = Path.Combine(dir, "export.docx"), pdf = Path.Combine(dir, "export.pdf");
        Services.ChatExport.SaveDocx(conv, docx);
        Check(log, new FileInfo(docx).Length > 1500, "експорт у Word");
        await Services.ChatExport.SavePdfAsync(conv, pdf);
        Check(log, File.Exists(pdf) && new FileInfo(pdf).Length > 5000, "експорт у PDF");
    }

    /// <summary>Обрані, папки, мітки, стиль, зупинка відповіді.</summary>
    async Task ChatOrganizeTestAsync(Action<string> log)
    {
        log("── Обрані, папки, мітки, стиль, зупинка ──");
        vm.Chat.NewChat();
        await AskAsync("Скажи: добре", log);
        string id = vm.Chat.CurrentId!;
        vm.Chat.TogglePin(id);
        await Task.Delay(300);
        Check(log, vm.Chat.Pinned.Any(c => c.Id == id) && vm.Chat.Recent.All(c => c.Id != id), "«Закріпити» переносить чат у «Закріплені»");
        vm.Chat.TogglePin(id);
        await Task.Delay(300);
        Check(log, vm.Chat.Pinned.All(c => c.Id != id) && vm.Chat.Recent.Any(c => c.Id == id), "«Відкріпити» повертає в «Недавні»");
        vm.Chat.SetFolder(id, "Навчання");
        await Task.Delay(300);
        Check(log, vm.Chat.Folders.Any(f => f.Name == "Навчання" && f.Chats.Any(c => c.Id == id)), "чат у папці");
        vm.Chat.RenameFolder("Навчання", "Робота");
        await Task.Delay(300);
        Check(log, vm.Chat.Folders.Any(f => f.Name == "Робота") && vm.Chat.Folders.All(f => f.Name != "Навчання"), "перейменування папки");
        vm.Chat.RemoveFolder("Робота");
        await Task.Delay(300);
        Check(log, !vm.Chat.HasFolders && ChatStore.Open(id) != null, "папку прибрано, чат лишився");
        vm.Chat.SetColor(id, "Success");
        Check(log, ChatStore.Open(id)?.Color == "Success", "кольорова мітка");

        vm.Chat.PresetChoice = Chat.ChatViewModel.PresetOptions.First(p => p.Key == "precise");
        Check(log, vm.Chat.StyleLabel == "Точний" && SettingsStore.Current.ModelPresets.GetValueOrDefault(vm.Chat.Model!) == "precise", "стиль «Точний» запам'ятовується для моделі");
        vm.Chat.PresetChoice = Chat.ChatViewModel.PresetOptions.First(p => p.Key == "default");
        Check(log, vm.Chat.StyleLabel == "", "звичайний стиль — без підпису");

        vm.Chat.NewChat();
        vm.Chat.Input = "Напиши дуже довге оповідання про мандрівку горами, щонайменше сто речень.";
        var send = vm.Chat.SendCommand.ExecuteAsync(null);
        for (int i = 0; i < 100 && vm.Chat.Messages.LastOrDefault() is not { IsAssistant: true, Text.Length: > 20 }; i++) await Task.Delay(50);
        vm.Chat.Stop();
        await send;
        Check(log, !vm.Chat.Busy && vm.Chat.Messages.Last().Stats?.Contains("зупинено") == true, $"кнопка «Зупинити» спиняє відповідь («{vm.Chat.Messages.Last().Stats}»)");
    }

    /// <summary>Знання, шаблони, навички, пам'ять.</summary>
    async Task LibraryTestAsync(Action<string> log, Func<string, int, Task> shot, string temp)
    {
        log("── Знання ──");
        string docs = Path.Combine(temp, "Документи");
        Directory.CreateDirectory(docs);
        File.WriteAllText(Path.Combine(docs, "гараж.txt"), "Код від гаража — 4827. Ключі лежать у синій скриньці біля дверей.");
        File.WriteAllText(Path.Combine(docs, "рецепт.md"), "# Борщ\nБуряк, капуста, картопля, м'ясо. Варити дві години.");
        KnowledgeIndex.AddFolder(docs);
        await KnowledgeIndex.RefreshAsync(null, CancellationToken.None);
        Check(log, KnowledgeIndex.Folders().Any(f => f.Files == 2), "папку проіндексовано (2 файли)");
        Check(log, KnowledgeIndex.Search("який код від гаража").FirstOrDefault()?.Name == "гараж.txt", "пошук знаходить потрібний файл");
        SettingsStore.Update(s => s.UseKnowledge = true);
        vm.Page = Page.Chat;
        vm.Chat.NewChat();
        string a = await AskAsync("Який код від гаража? Відповідай лише числом.", log);
        Check(log, a.Contains("4827"), "модель відповідає за документом");
        Check(log, vm.Chat.Messages.Last().Sources?.Any() == true, "під відповіддю видно джерело");
        await shot("knowledge-answer", 700);
        KnowledgeIndex.RemoveFolder(docs);
        Check(log, KnowledgeIndex.Folders().Count == 0 && File.Exists(Path.Combine(docs, "гараж.txt")), "папку прибрано зі знань, файли на місці");

        log("── Шаблони, навички, пам'ять ──");
        var prompts = Library.Prompts();
        Check(log, prompts.Count > 0, $"стартові шаблони є ({prompts.Count})");
        prompts.Add(new PromptTemplate { Title = "Тест", Text = "Привіт, {ім'я}! Тема: {тема}." });
        Library.SavePrompts(prompts);
        var mine = Library.Prompts().FirstOrDefault(p => p.Title == "Тест");
        Check(log, mine?.Variables.Count == 2, "свій шаблон збережено, змінні знайдено");
        Check(log, Library.Fill(mine?.Text ?? "", new Dictionary<string, string> { ["ім'я"] = "Дмитре", ["тема"] = "море" }) == "Привіт, Дмитре! Тема: море.", "змінні підставляються");
        Library.SaveSkill("Тестова навичка", "Коли просять перевірити", "Відповідай коротко.");
        var skill = Library.Skills().FirstOrDefault(s => s.Name == "Тестова навичка");
        Check(log, skill != null, "навичку збережено");
        if (skill != null) Library.DeleteSkill(skill);
        Check(log, Library.Skills().All(s => s.Name != "Тестова навичка"), "навичку видалено");
        Library.Remember("Користувач любить помаранчевий колір");
        Check(log, Library.Memory().Any(m => m.Contains("помаранчевий")), "факт запам'ятовується");
        Library.SaveMemory([]);
        Check(log, Library.Memory().Count == 0, "пам'ять очищається");
    }

    async Task CompareTestAsync(Action<string> log, Func<string, int, Task> shot)
    {
        log("── Моделі, порівняння, пристрої, налаштування ──");
        SettingsStore.Update(s => s.ExtraTools = true);
        vm.Page = Page.Models;
        await shot("models-installed", 2500);
        vm.Page = Page.Compare;
        await Task.Delay(1200);
        string result = comparePage == null ? "" : await comparePage.SelfTestAsync("Назви столицю України одним словом.", TimeSpan.FromMinutes(2));
        log("  " + result.Replace("\n", "\n  "));
        Check(log, result.Split('\n').Length >= 2 && result.Split('\n').All(l => l.Contains("Готово")), "порівняння: усі колонки відповіли");
        await shot("compare-ready", 700);
        vm.Page = Page.Devices;
        await shot("devices", 1800);
        foreach (string cat in new[] { "general", "model", "memory", "templates", "storage", "about" })
        {
            vm.Page = Page.Settings;
            settingsPage?.Show(cat);
            await Task.Delay(250);
        }
        Check(log, SettingsHost.Content == settingsPage && SettingsOverlay.IsVisible, "усі розділи налаштувань відкриваються");
        ThemeService.SetMode(ThemeMode.Dark);
        await Task.Delay(500);
        Check(log, ThemeService.IsDark, "темна тема вмикається");
        vm.Page = Page.Chat;
        await shot("chat-dark", 900);
        ThemeService.SetMode(ThemeMode.Light);
    }

    async Task AgentTestAsync(Action<string> log, Func<string, int, Task> shot, string temp)
    {
        log("── Агент ──");
        string proj = Path.Combine(temp, "AgentTest");
        Directory.CreateDirectory(proj);
        vm.Mode = AppMode.Code;
        vm.ProjectFolder = proj;
        vm.Page = Page.Code;
        await Task.Delay(1500);
        Check(log, codePage != null, "розділ «Код» відкривається");
        if (codePage == null) return;
        string feed = await codePage.SelfTestAsync("Створи файл hello.py, який друкує Hello, Open Forge!, і запусти його.", TimeSpan.FromMinutes(3));
        log("  " + Short(feed.Replace('\n', ' '), 900));
        Check(log, feed != "TIMEOUT" && feed.Length < 20000, $"агент завершив роботу, без нескінченного тексту ({feed.Length} символів)");
        string hello = Path.Combine(proj, "hello.py");
        Check(log, File.Exists(hello) && File.ReadAllText(hello).Contains("Hello"), "агент створив hello.py");
        await shot("agent-real", 900);
        await CodeSessionsTestAsync(log, shot, proj, Path.Combine(temp, "AgentTest2"));
    }
}
