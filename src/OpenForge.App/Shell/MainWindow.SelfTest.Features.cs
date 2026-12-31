// Open Forge — частина «/selftest»: функції чату (ще раз, зміна, гілка, видалення, перейменування, пошук,
// вкладений файл, стиснення) і «Проєкти» (інструкція й файли проєкту справді доходять до моделі).
// Кожна перевірка пише в звіт рядок «PASS …» або «FAIL …».
using System.IO;
using OpenForge.Core.Chat;
using OpenForge.Core.Storage;

namespace OpenForge.App.Shell;

public partial class MainWindow
{
    /// <summary>Надіслати повідомлення в поточний чат і дочекатися відповіді.</summary>
    async Task<string> AskAsync(string text, Action<string> log)
    {
        vm.Chat.Input = text;
        if (!vm.Chat.SendCommand.CanExecute(null)) { log("FAIL «Надіслати» недоступна для: " + text); return ""; }
        var t0 = DateTime.Now;
        await vm.Chat.SendCommand.ExecuteAsync(null);
        while (vm.Chat.Busy && DateTime.Now - t0 < TimeSpan.FromMinutes(4)) await Task.Delay(300);
        var last = vm.Chat.Messages.LastOrDefault();
        string answer = last?.Text ?? "";
        log($"  «{text}» → {(DateTime.Now - t0).TotalSeconds:0.0} с: {answer.Replace('\n', ' ')[..Math.Min(answer.Length, 220)]}");
        if (!string.IsNullOrEmpty(last?.Error)) log("  помилка: " + last.Error);
        return answer;
    }

    static void Check(Action<string> log, bool ok, string what) => log((ok ? "PASS " : "FAIL ") + what);
    /// <summary>Те, що залежить від розуму крихітної тестової моделі, а не від програми: записуємо, але тест не валимо.</summary>
    static void Note(Action<string> log, bool ok, string what) => log((ok ? "PASS " : "NOTE ") + what);

    /// <summary>Захист від зациклення: повтори помічає, а звичайний текст, код і лінії — ні.</summary>
    static void LoopGuardTest(Action<string> log)
    {
        log("── Захист від зациклення ──");
        string nl = Environment.NewLine;
        string list = "План роботи:" + nl + string.Join(nl, Enumerable.Range(1, 40).Select(i => i + ". Перевірити наступні файли через команду list_files."));
        Check(log, RepetitionGuard.IsLooping(list), "той самий пункт списку 40 разів — зациклення");
        string cut = RepetitionGuard.TrimLoop(list);
        Check(log, cut.StartsWith("План роботи") && cut.Length < 250, $"повтори обрізано ({list.Length} → {cut.Length} символів)");
        Check(log, RepetitionGuard.IsLooping("Відповідь: " + string.Concat(Enumerable.Repeat("і так далі, ", 80))), "фраза по колу без переносів — зациклення");
        string code = string.Join(nl, Enumerable.Range(1, 60).Select(i => "button" + i + " = Button(root, text='" + i + "', command=press" + i + ")"));
        Check(log, !RepetitionGuard.IsLooping(code), "схожі, але різні рядки коду — не зациклення");
        Check(log, !RepetitionGuard.IsLooping("Заголовок" + nl + new string('-', 600)), "довга лінія з рисок — не зациклення");
        string normal = string.Join(nl, Enumerable.Range(1, 30).Select(i => "Крок " + i + " описує окрему дію номер " + i * 7 + " у цьому плані."));
        Check(log, !RepetitionGuard.IsLooping(normal), "звичайний план з різних кроків — не зациклення");
    }

    async Task ChatFeaturesTestAsync(Action<string> log, Func<string, int, Task> shot)
    {
        log("── Функції чату ──");
        vm.Page = Page.Chat;
        vm.Chat.NewChat();
        Check(log, vm.Chat.IsEmpty, "новий чат порожній (видно привітання)");
        await AskAsync("Скажи одне слово: привіт", log);
        string? id = vm.Chat.CurrentId;
        Check(log, id != null && ChatStore.Open(id) != null, "чат збережено на диск");
        Check(log, !vm.Chat.IsEmpty, "після повідомлення привітання зникло");

        // Ще раз
        int before = vm.Chat.Messages.Count;
        string first = vm.Chat.Messages.Last().Text;
        if (vm.Chat.RegenerateCommand.CanExecute(null)) await vm.Chat.RegenerateCommand.ExecuteAsync(null);
        while (vm.Chat.Busy) await Task.Delay(300);
        Check(log, vm.Chat.Messages.Count == before && vm.Chat.Messages.Last().Text.Length > 0, $"«Відповісти ще раз» замінює відповідь (було «{Short(first)}», стало «{Short(vm.Chat.Messages.Last().Text)}»)");

        // Гілка
        var lastAnswer = vm.Chat.Messages.Last();
        vm.Chat.BranchCommand.Execute(lastAnswer);
        Check(log, vm.Chat.CurrentId != id && vm.Chat.Messages.Count == before && vm.Chat.Title.StartsWith('↳'), "гілка — новий чат з тими ж повідомленнями");
        string? branchId = vm.Chat.CurrentId;

        // Зміна свого повідомлення
        vm.Chat.Open(id!);
        var mine = vm.Chat.Messages.First(m => m.IsUser);
        vm.Chat.EditCommand.Execute(mine);
        Check(log, vm.Chat.Input.Contains("привіт") && vm.Chat.Messages.Count == 0, "«Змінити» повертає текст у поле й прибирає все після");
        await AskAsync("Скажи одне слово: дякую", log);
        Check(log, vm.Chat.Messages.Count == 2, "після зміни — нова відповідь");

        // Перейменування і пошук
        vm.Chat.Rename(vm.Chat.CurrentId!, "Тестовий чат перейменовано");
        Check(log, ChatStore.Open(vm.Chat.CurrentId!)?.Title == "Тестовий чат перейменовано", "перейменування чату");
        vm.Chat.Search = "перейменовано";
        await Task.Delay(500);
        Check(log, vm.Chat.Recent.Any(c => c.Title.Contains("перейменовано")) && vm.Chat.Recent.Count == 1, "пошук у чатах знаходить чат");
        vm.Chat.Search = "";
        await Task.Delay(300);

        // Видалення повідомлення й чату
        vm.Chat.DeleteMessageCommand.Execute(vm.Chat.Messages.Last());
        Check(log, vm.Chat.Messages.Count == 1, "видалення відповіді");
        string keep = vm.Chat.CurrentId!;
        vm.Chat.Delete(branchId!);
        Check(log, ChatStore.Open(branchId!) == null && ChatStore.Open(keep) != null, "видалення гілки не чіпає основний чат");

        // Вкладений файл
        string file = Path.Combine(Path.GetTempPath(), $"openforge-test-note-{Environment.ProcessId}.txt");
        File.WriteAllText(file, "Секретне слово сьогодні: ГАРБУЗ.");
        vm.Chat.NewChat();
        vm.Chat.AddFiles([file]);
        Check(log, vm.Chat.Attachments.Count == 1, "файл додається у поле вводу");
        string a = await AskAsync("Яке секретне слово в файлі? Відповідай одним словом.", log);
        Check(log, a.Contains("ГАРБУЗ", StringComparison.CurrentCultureIgnoreCase) || a.Contains("Гарбуз"), "модель читає вкладений файл");
        await shot("chat-file", 800);

        // Стиснення розмови
        await AskAsync("Назви три кольори.", log);
        await AskAsync("А тепер три фрукти.", log);
        int count = vm.Chat.Messages.Count;
        await vm.Chat.CompactConversationAsync();
        while (vm.Chat.Busy) await Task.Delay(300);
        Check(log, vm.Chat.Messages.Any(m => m.IsSummary), $"«Стиснути розмову» робить переказ (повідомлень було {count}, стало {vm.Chat.Messages.Count})");
    }

    async Task ProjectsTestAsync(Action<string> log, Func<string, int, Task> shot)
    {
        log("── Проєкти ──");
        var project = new Project
        {
            Name = "Тест проєкту",
            Description = "Перевірка інструкції й файлів",
            Instructions = "Кожну відповідь починай словом «Звісно».",
            Files = { new AttachedFile { Name = "кіт.txt", Text = "Кота Дмитра звати Барсик. Йому 4 роки.", Chars = 40 } },
        };
        ProjectStore.Save(project);
        Check(log, ProjectStore.Get(project.Id)?.Files.Count == 1, "проєкт збережено з файлом");

        vm.Page = Page.Projects;
        await Task.Delay(700);
        projectsPage?.Show(project.Id);
        await shot("project", 900);

        vm.Chat.NewChatInProject(project.Id);
        Check(log, vm.ToolbarTitle.StartsWith("Тест проєкту"), $"заголовок чату показує проєкт («{vm.ToolbarTitle}»)");
        string a = await AskAsync("Як звати кота Дмитра?", log);
        Check(log, a.Contains("Барсик", StringComparison.CurrentCultureIgnoreCase), "модель бачить файл проєкту");
        Note(log, a.TrimStart().StartsWith("Звісно", StringComparison.CurrentCultureIgnoreCase), "модель виконує інструкцію проєкту (мала модель може й не виконати)");
        string? chatId = vm.Chat.CurrentId;
        Check(log, chatId != null && ChatStore.Open(chatId)?.Project == project.Id, "чат записано в проєкт");
        Check(log, ProjectStore.Chats(project.Id).Count == 1, "чат видно в списку проєкту");
        await shot("chat-in-project", 900);

        // Звичайний чат не бачить проєкту
        vm.Chat.NewChat();
        string b = await AskAsync("Як звати кота Дмитра? Якщо не знаєш — скажи «не знаю».", log);
        Check(log, !b.Contains("Барсик", StringComparison.CurrentCultureIgnoreCase), "звичайний чат не бачить файлів проєкту");

        // Видалення проєкту
        ProjectStore.Delete(project.Id);
        Check(log, ProjectStore.Get(project.Id) == null && chatId != null && ChatStore.Open(chatId) is { Project: null }, "видалення проєкту лишає чат без проєкту");
    }

    async Task ArtifactTestAsync(Action<string> log, Func<string, int, Task> shot)
    {
        log("── Артефакти ──");
        vm.Page = Page.Chat;
        vm.Chat.NewChat();
        string a = await AskAsync("Напиши коротку HTML-сторінку з <title>Тест</title> і заголовком h1 «Привіт». Дай лише код у блоці ```html.", log);
        var m = System.Text.RegularExpressions.Regex.Match(a, @"```(\w*)\s*\n([\s\S]*?)```");
        Note(log, m.Success, "модель дала блок коду");
        string code = m.Success ? m.Groups[2].Value : "<!doctype html><html><head><title>Тест</title></head><body><h1>Привіт</h1></body></html>";
        ShowArtifact(m.Success ? m.Groups[1].Value : "html", code);
        Check(log, ArtifactHost.Visibility == System.Windows.Visibility.Visible && ArtifactHost.ActualWidth >= 0, "панель артефакту відкрилась");
        for (int i = 0; i < 60 && artifact?.PreviewReady != true; i++) await Task.Delay(300);
        if (artifact?.PreviewReady != true)
        {
            // WebView2 на чистій Windows інколи стартує довше — ще одна спроба.
            log("  перегляд ще не готовий — відкриваю ще раз");
            ShowArtifact("html", code);
            for (int i = 0; i < 60 && artifact?.PreviewReady != true; i++) await Task.Delay(300);
        }
        Check(log, artifact?.PreviewReady == true, "живий перегляд сторінки (WebView2) працює");
        if (artifact != null) log("  заголовок сторінки в перегляді: " + await artifact.PreviewTitleAsync());
        log($"  панель: {ArtifactHost.Visibility}, ширина {ArtifactHost.ActualWidth:0}×{ArtifactHost.ActualHeight:0}, повідомлення «{artifact?.PreviewMessage}»");
        await shot("artifact", 1200);
        ShowArtifact("python", "print('привіт')\n");
        Check(log, ArtifactHost.Visibility == System.Windows.Visibility.Visible, "код Python відкривається в панелі");
        await shot("artifact-code", 600);
        vm.Chat.NewChat();
        Check(log, ArtifactHost.Visibility == System.Windows.Visibility.Collapsed, "новий чат закриває панель артефакту");
    }

    /// <summary>Сесії «Коду», як у Claude Code: нова сесія посередині, кілька сесій в одній папці, відкриття й видалення.</summary>
    async Task CodeSessionsTestAsync(Action<string> log, Func<string, int, Task> shot, string proj, string proj2)
    {
        log("── Сесії «Коду» ──");
        var first = vm.CodeSessions.FirstOrDefault(s => Core.Agent.AgentSessions.SameFolder(s.Folder, proj));
        Check(log, first != null && first.Title.StartsWith("Створи файл hello.py"), $"сесія агента в бічному меню («{first?.Title}» · {first?.FolderName})");
        Check(log, vm.ToolbarTitle.StartsWith("Створи файл"), $"заголовок угорі — завдання сесії («{vm.ToolbarTitle}»)");

        vm.NewCodeSession();
        await Task.Delay(600);
        Check(log, codePage?.DescribeForTest().Contains("поле посередині: True") == true, "нова сесія — поле посередині: " + codePage?.DescribeForTest());
        Check(log, vm.CodeSession != null && Core.Agent.AgentSessions.SameFolder(vm.CodeSession.Folder, proj), "нова сесія бере останню папку");
        await shot("code-new-session", 700);

        Directory.CreateDirectory(proj2);
        vm.SetCodeFolder(proj2);
        await Task.Delay(500);
        Check(log, codePage?.DescribeForTest().Contains("папка в полі: «AgentTest2»") == true, "вибір іншої папки в полі вводу: " + codePage?.DescribeForTest());

        if (codePage != null)
        {
            string feed = await codePage.SelfTestAsync("Створи файл note.txt з текстом «два».", TimeSpan.FromMinutes(2));
            log("  друга сесія: " + feed.Replace('\n', ' ')[..Math.Min(feed.Length, 300)]);
        }
        await Task.Delay(800);
        vm.RefreshCodeSessions();
        Check(log, vm.CodeSessions.Count >= 2, $"дві сесії в списку ({vm.CodeSessions.Count})");
        Check(log, File.Exists(Path.Combine(proj2, "note.txt")), "агент другої сесії працює у своїй папці (note.txt)");
        Check(log, !File.Exists(Path.Combine(proj, "note.txt")), "друга сесія не чіпає папку першої");

        if (first != null)
        {
            vm.OpenCodeSession(first.Id);
            await Task.Delay(700);
            Check(log, codePage?.DescribeForTest().Contains("поле посередині: False") == true && vm.CodeSession?.Feed.Count > 0,
                "відкриття старої сесії показує її кроки: " + codePage?.DescribeForTest());
        }
        string? second = vm.CodeSessions.FirstOrDefault(s => Core.Agent.AgentSessions.SameFolder(s.Folder, proj2))?.Id;
        if (second != null)
        {
            vm.DeleteCodeSessionCommand.Execute(second);
            await Task.Delay(400);
            Check(log, vm.CodeSessions.All(s => s.Id != second) && File.Exists(Path.Combine(proj2, "note.txt")), "видалення сесії лишає файли в папці");
        }
        else Check(log, false, "друга сесія знайдена для видалення");
    }

    /// <summary>«Чати», «Артефакти», «Додати в проєкт», ім'я в привітанні.</summary>
    async Task PagesTestAsync(Action<string> log, Func<string, int, Task> shot)
    {
        log("── Сторінки «Чати» й «Артефакти» ──");
        vm.Mode = AppMode.Chat;
        vm.Page = Page.Chats;
        await Task.Delay(800);
        Check(log, chatsPage != null && ChatStore.All().Count > 0, $"сторінка «Чати» відкривається (чатів: {ChatStore.All().Count})");
        await shot("chats", 600);

        // Розмова зі сторінкою HTML — щоб перевіряти саму програму, а не те, чи модель згадала про блок коду.
        var demo = new Conversation { Title = "Сторінка для тесту" };
        demo.Messages.Add(new StoredMessage { Role = "user", Content = "Зроби сторінку" });
        demo.Messages.Add(new StoredMessage { Role = "assistant", Content = "```html\n<!doctype html><html><head><title>Тест</title></head><body><h1>Привіт</h1></body></html>\n```" });
        ChatStore.Save(demo);
        var items = Views.ArtifactsPage.Collect();
        Check(log, items.Any(i => i.IsPage), $"«Артефакти» знаходять сторінку HTML з чату (усього артефактів: {items.Count})");
        vm.Page = Page.Artifacts;
        await shot("artifacts", 900);

        // «Додати в проєкт»
        var p = new Project { Name = "Перевірка «Додати в проєкт»", Instructions = "Відповідай одним словом." };
        ProjectStore.Save(p);
        string? chatId = ChatStore.All().FirstOrDefault()?.Id;
        if (chatId != null)
        {
            vm.Chat.Open(chatId);
            vm.Chat.SetProject(chatId, p.Id);
            Check(log, ChatStore.Open(chatId)?.Project == p.Id && vm.ToolbarTitle.StartsWith(p.Name), $"«Додати в проєкт» переносить чат («{vm.ToolbarTitle}»)");
            vm.Chat.SetProject(chatId, null);
            Check(log, ChatStore.Open(chatId)?.Project == null, "«Вийняти з проєкту»");
        }
        ProjectStore.Delete(p.Id);

        // Ім'я в привітанні й профілі
        SettingsStore.Update(s => s.DisplayName = "Дмитро");
        vm.RefreshUserName();
        vm.Chat.NewChat();
        await Task.Delay(600);
        Check(log, vm.UserName == "Дмитро" && vm.UserInitial == "Д", "ім'я з налаштувань у профілі");
        await shot("greeting-name", 700);
        SettingsStore.Update(s => s.DisplayName = null);
        vm.RefreshUserName();
    }

    static string Short(string s, int max = 40) => s.Length > max ? s[..max] + "…" : s;
}
