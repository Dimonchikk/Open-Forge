// Open Forge — бібліотека в папці даних:
//  • навички (skills\<назва>\SKILL.md) — інструкції, які модель створює сама під час розмови й потім використовує;
//  • пам'ять про користувача (memory.json) — короткі факти, які модель запропонувала запам'ятати;
//  • шаблони промтів (prompts\prompts.json) зі змінними на кшталт {мова}.
// Усе — звичайні файли: їх можна відкрити, змінити руками чи скопіювати на інший ПК.
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OpenForge.Core.Storage;

namespace OpenForge.Core.Chat;

/// <summary>Навичка: назва, коли застосовувати й сама інструкція.</summary>
public sealed record Skill(string Name, string Description, string Body, string Folder, bool Enabled)
{
    public string File => Path.Combine(Folder, "SKILL.md");
}

/// <summary>Шаблон промту.</summary>
public sealed class PromptTemplate
{
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";

    /// <summary>Змінні {назва} у тексті, без повторів.</summary>
    public IReadOnlyList<string> Variables => Library.VariablesOf(Text);
}

public static partial class Library
{
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Щось змінилося (навичка, пам'ять чи шаблон) — сторінки оновлюються.</summary>
    public static event Action? Changed;

    static void Notify() => Changed?.Invoke();

    // ═════════════ Навички ═════════════

    public static List<Skill> Skills()
    {
        var off = SettingsStore.Current.DisabledSkills;
        var list = new List<Skill>();
        foreach (string dir in Directory.EnumerateDirectories(AppPaths.Skills))
        {
            string file = Path.Combine(dir, "SKILL.md");
            if (!File.Exists(file)) continue;
            string text;
            try { text = File.ReadAllText(file, Encoding.UTF8); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            var (name, description, body) = ParseSkill(text);
            if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileName(dir);
            list.Add(new Skill(name, description, body, dir, !off.Contains(Path.GetFileName(dir))));
        }
        return list.OrderBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Розібрати SKILL.md: шапка «---» з name/description, далі інструкція.</summary>
    public static (string Name, string Description, string Body) ParseSkill(string text)
    {
        string name = "", description = "", body = text.Trim();
        var m = FrontMatter().Match(text);
        if (m.Success)
        {
            foreach (string line in m.Groups[1].Value.Split('\n'))
            {
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;
                string key = line[..colon].Trim().ToLowerInvariant(), value = line[(colon + 1)..].Trim().Trim('"');
                if (key == "name") name = value;
                else if (key == "description") description = value;
            }
            body = text[m.Length..].Trim();
        }
        return (name, description, body);
    }

    /// <summary>Зберегти навичку (нову або змінену). Повертає її папку.</summary>
    public static string SaveSkill(string name, string description, string body, string? folder = null)
    {
        name = name.Trim();
        folder ??= UniqueFolder(AppPaths.Skills, Slug(name));
        Directory.CreateDirectory(folder);
        var sb = new StringBuilder();
        sb.Append("---\n");
        sb.Append("name: ").Append(name.Replace('\n', ' ')).Append('\n');
        sb.Append("description: ").Append(description.Trim().Replace('\n', ' ')).Append('\n');
        sb.Append("---\n\n");
        sb.Append(body.Trim()).Append('\n');
        File.WriteAllText(Path.Combine(folder, "SKILL.md"), sb.ToString(), new UTF8Encoding(false));
        Notify();
        return folder;
    }

    public static void DeleteSkill(Skill skill)
    {
        try { Directory.Delete(skill.Folder, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        Notify();
    }

    public static void SetSkillEnabled(Skill skill, bool enabled)
    {
        string key = Path.GetFileName(skill.Folder);
        SettingsStore.Update(s =>
        {
            if (enabled) s.DisabledSkills.Remove(key);
            else if (!s.DisabledSkills.Contains(key)) s.DisabledSkills.Add(key);
        });
        Notify();
    }

    static string Slug(string name)
    {
        var sb = new StringBuilder();
        foreach (char ch in name.ToLowerInvariant())
            sb.Append(char.IsLetterOrDigit(ch) ? ch : '-');
        string slug = MultiDash().Replace(sb.ToString(), "-").Trim('-');
        if (slug.Length > 40) slug = slug[..40].Trim('-');
        return slug.Length > 0 ? slug : "skill";
    }

    static string UniqueFolder(string root, string slug)
    {
        string path = Path.Combine(root, slug);
        for (int i = 2; Directory.Exists(path); i++) path = Path.Combine(root, $"{slug}-{i}");
        return path;
    }

    // ═════════════ Пам'ять про користувача ═════════════

    static string MemoryFile => Path.Combine(AppPaths.Data, "memory.json");

    public static List<string> Memory()
    {
        try
        {
            return File.Exists(MemoryFile)
                ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(MemoryFile, Encoding.UTF8), Json) ?? []
                : [];
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public static void SaveMemory(IEnumerable<string> facts)
    {
        var list = facts.Select(f => f.Trim()).Where(f => f.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        File.WriteAllText(MemoryFile, JsonSerializer.Serialize(list, Json), new UTF8Encoding(false));
        Notify();
    }

    public static void Remember(string fact) => SaveMemory(Memory().Append(fact));

    // ═════════════ Шаблони промтів ═════════════

    static string PromptsFile => Path.Combine(AppPaths.Prompts, "prompts.json");

    public static List<PromptTemplate> Prompts()
    {
        try
        {
            if (File.Exists(PromptsFile))
                return JsonSerializer.Deserialize<List<PromptTemplate>>(File.ReadAllText(PromptsFile, Encoding.UTF8), Json) ?? [];
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
        // Перший запуск — кілька корисних прикладів.
        var starter = new List<PromptTemplate>
        {
            new() { Title = "Переклад", Text = "Переклади на {мова}. Збережи стиль і форматування, нічого не додавай:\n\n{текст}" },
            new() { Title = "Коротко", Text = "Перекажи головне з тексту в 5 пунктах простою мовою:\n\n{текст}" },
            new() { Title = "Виправ помилки", Text = "Виправ орфографію, пунктуацію й стиль. Поверни лише виправлений текст:\n\n{текст}" },
            new() { Title = "Поясни код", Text = "Поясни, що робить цей код, крок за кроком, і де в ньому можуть бути помилки:\n\n{код}" },
            new() { Title = "Лист", Text = "Напиши ввічливий лист для {кому} про {тема}. Тон: {тон}." },
        };
        SavePrompts(starter);
        return starter;
    }

    public static void SavePrompts(IEnumerable<PromptTemplate> prompts)
    {
        File.WriteAllText(PromptsFile, JsonSerializer.Serialize(prompts.ToList(), Json), new UTF8Encoding(false));
        Notify();
    }

    public static IReadOnlyList<string> VariablesOf(string text) =>
        Variable().Matches(text).Select(m => m.Groups[1].Value.Trim()).Where(v => v.Length > 0).Distinct().ToList();

    /// <summary>Підставити значення змінних у шаблон.</summary>
    public static string Fill(string text, IReadOnlyDictionary<string, string> values) =>
        Variable().Replace(text, m => values.TryGetValue(m.Groups[1].Value.Trim(), out var v) ? v : m.Value);

    // ═════════════ Інструкція для моделі ═════════════

    /// <summary>
    /// Додаток до інструкції: пам'ять про користувача, увімкнені навички та як запропонувати нову навичку чи факт.
    /// Модель відповідає звичайним текстом; блоки ```skill і ```memory чат показує як картки «Зберегти?».
    /// </summary>
    public static string SystemAddon(bool allowProposals)
    {
        var sb = new StringBuilder();
        var memory = Memory();
        if (memory.Count > 0)
        {
            sb.Append("\n\nЩо ти знаєш про користувача (він сам дозволив це запам'ятати):\n");
            foreach (string fact in memory.Take(40)) sb.Append("- ").Append(fact).Append('\n');
        }

        var skills = Skills().Where(s => s.Enabled).ToList();
        if (skills.Count > 0)
        {
            sb.Append("\n\nТвої навички. Коли запит підходить під навичку — дій за її інструкцією:\n");
            int budget = 6000;
            foreach (var s in skills)
            {
                string entry = $"\n### {s.Name}\nКоли: {s.Description}\n{s.Body}\n";
                if (entry.Length > budget) entry = $"\n### {s.Name}\nКоли: {s.Description}\n(інструкція задовга, головне — назва й опис)\n";
                if (entry.Length > budget) break;
                sb.Append(entry);
                budget -= entry.Length;
            }
        }

        if (allowProposals)
        {
            sb.Append("""


                Ти можеш створювати собі навички. Якщо користувач просить запам'ятати, як щось робити, або пояснює повторювану
                процедуру (формат звіту, стиль листів, порядок дій) — наприкінці відповіді запропонуй навичку окремим блоком:
                ```skill
                name: Коротка назва
                description: Коли її застосовувати (одне речення)
                ---
                Покрокова інструкція для себе.
                ```
                Якщо користувач розповідає про себе щось корисне надовго (ім'я, професію, мову, вподобання) — запропонуй запам'ятати
                одним рядком у блоці:
                ```memory
                Факт про користувача
                ```
                Користувач сам вирішить, чи зберегти. Не пропонуй без потреби і не більше одного блоку кожного типу на відповідь.
                """);
        }
        return sb.ToString();
    }

    /// <summary>Знайти в відповіді блоки ```skill і ```memory. Повертає текст без них і знайдене.</summary>
    public static (string Text, (string Name, string Description, string Body)? Skill, string? Memory) ExtractProposals(string answer)
    {
        (string, string, string)? skill = null;
        string? memory = null;
        string text = ProposalBlock().Replace(answer, m =>
        {
            string kind = m.Groups[1].Value.ToLowerInvariant(), body = m.Groups[2].Value.Trim();
            if (kind == "memory")
            {
                memory ??= body.Split('\n')[0].Trim();
                return "";
            }
            // Блок має вигляд «name: …\ndescription: …\n---\nінструкція» — додаємо відкривальну «---», і це звичайний SKILL.md.
            var (name, description, instruction) = ParseSkill("---\n" + body.Replace("\r\n", "\n", StringComparison.Ordinal));
            if (name.Length > 0 && instruction.Length > 0) skill ??= (name, description, instruction);
            return "";
        });
        return (text.TrimEnd(), skill, memory);
    }

    [GeneratedRegex(@"\A\s*---\s*\n(.*?)\n---\s*(\n|\z)", RegexOptions.Singleline)]
    private static partial Regex FrontMatter();

    [GeneratedRegex(@"-{2,}")]
    private static partial Regex MultiDash();

    [GeneratedRegex(@"\{([^{}\n]{1,40})\}")]
    private static partial Regex Variable();

    [GeneratedRegex(@"```(skill|memory)[ \t]*\r?\n(.*?)\r?\n?```", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ProposalBlock();
}
