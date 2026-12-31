// Open Forge — модель у каталозі: опис, позначки й дві шкали від 1 до 10:
// «Потужність» (наскільки розумна) і «Твій ПК» (наскільки швидко піде на цьому комп'ютері).
using System.Globalization;
using System.Text.RegularExpressions;

namespace OpenForge.Core.Catalog;

/// <summary>Призначення моделі (фільтр у каталозі).</summary>
public enum Purpose { Chat, Code, Reasoning, Translation, Small }

/// <summary>Як модель піде на ПК: уся у відеопам'яті, частково в RAM (MoE — терпимо, звичайна — повільно), не вистачить пам'яті.</summary>
public enum Fit { Fast, Ok, Slow, No }

/// <summary>Оцінка «Твій ПК»: бал 1–10, вид, приблизна швидкість і пояснення людською мовою.</summary>
public sealed record FitScore(int Score, Fit Fit, double TokensPerSecond, string Label, string Detail);

public sealed partial class CatalogModel
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required Purpose Purpose { get; init; }
    /// <summary>Розмір завантаження, ГБ. Під час роботи модель займає приблизно на 1 ГБ більше (пам'ять розмови).</summary>
    public required double SizeGb { get; init; }
    public required string Description { get; init; }
    public required bool Uncensored { get; init; }
    /// <summary>Mixture of Experts: на кожне слово рахує лише частину параметрів — швидша за свій розмір.</summary>
    public required bool Moe { get; init; }
    public required IReadOnlyList<string> Tags { get; init; }

    /// <summary>Модель з Hugging Face, яку Open Forge завантажує сам і додає в Ollama.</summary>
    public string? GgufUrl { get; init; }
    public long GgufBytes { get; init; }

    /// <summary>Чи модель є в каталозі (false — встановлена користувачем, але нам невідома).</summary>
    public bool Known { get; init; } = true;

    public bool Thinks => Tags.Contains("думає");
    public bool Vision => Tags.Contains("зір");
    public bool Tools => Tags.Contains("інструменти");
    public bool Audio => Tags.Contains("аудіо");
    public bool Coder => Purpose == Purpose.Code || Tags.Contains("код");

    /// <summary>Хто зробив модель (для підпису під назвою).</summary>
    public string Publisher => Id.Contains('/') ? Id[..Id.IndexOf('/')] : GgufUrl != null ? "Hugging Face" : "Ollama";

    /// <summary>Мільярди параметрів — з назви («qwen3:8b», «gemma4:e4b», «qwen3:0.6b») або з розміру файлу.</summary>
    public double Params
    {
        get
        {
            var m = ParamsRegex().Match(Id);
            if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return v;
            return SizeGb / 0.62;   // 4-бітна модель — приблизно 0,62 ГБ на мільярд параметрів
        }
    }

    [GeneratedRegex(@":e?(\d+(?:\.\d+)?)[bB]\b")]
    private static partial Regex ParamsRegex();

    static readonly string[] NewGen = ["qwen3.5", "qwen3.6", "qwen3.8", "gemma4", "gemma-4", "gpt-oss", "qwen3-vl", "qwen3-coder", "devstral-small-2",
        "magistral", "mistral-small3.2", "phi4-reasoning", "qwq", "mimo-v2.6", "ornith", "nemotron-3.5", "glm-4.7", "bonsai-2", "flint", "lfm3"];
    static readonly string[] OldGen = ["llama2", "wizard-vicuna", "dolphin-mistral", "llava", "dolphin-phi", "mistral:7b", "dolphin-llama3",
        "deepseek-coder-v2", "moondream"];

    /// <summary>
    /// Потужність 1–10: наскільки модель розумна. Головне — кількість параметрів; нові покоління сильніші за свій розмір,
    /// старі — слабші; у MoE працює лише частина параметрів; сильніше стиснення трохи псує якість.
    /// </summary>
    public int Power
    {
        get
        {
            double p = Params;
            int s = p < 1 ? 1 : p < 2 ? 2 : p < 3.5 ? 3 : p < 6 ? 4 : p < 10 ? 5 : p < 16 ? 6 : p < 25 ? 7 : p < 34 ? 8 : p < 60 ? 9 : 10;
            string id = Id.ToLowerInvariant();
            if (NewGen.Any(id.Contains)) s++;
            if (OldGen.Any(id.Contains)) s--;
            if (Moe) s--;
            if (id.Contains("-q3_") || id.Contains("-q2_") || id.Contains("iq2") || id.Contains("iq3")) s--;
            return Math.Clamp(s, 1, 10);
        }
    }

    public string PowerLabel => Power switch
    {
        <= 3 => "Проста — для коротких питань",
        <= 5 => "Добра на кожен день",
        <= 7 => "Сильна",
        <= 8 => "Дуже сильна",
        _ => "Одна з найкращих відкритих",
    };

    /// <summary>
    /// Оцінка «Твій ПК» 1–10. Рахуємо, скільки пам'яті треба (модель + ~1 ГБ на розмову), скільки влазить у відеопам'ять,
    /// і приблизну швидкість: відеопам'ять ~300 ГБ/с корисної пропускної здатності, оперативна — ~40 ГБ/с.
    /// <paramref name="measured"/> — справжня швидкість з тесту на цьому ПК (якщо вже міряли).
    /// </summary>
    public FitScore FitFor(double vramGb, double ramGb, double? measured = null)
    {
        double need = SizeGb + 1.0;
        bool gpu = vramGb >= 2;
        double ramUsable = ramGb * 0.6;   // ~40 % RAM лишаємо Windows і програмам
        // MoE на кожне слово читає лише ~чверть ваг.
        double perToken = Moe ? SizeGb * 0.25 : SizeGb;

        Fit fit;
        int score;
        double tps;
        if (gpu && need <= vramGb)
        {
            fit = Fit.Fast;
            double ratio = need / vramGb;
            score = ratio <= 0.55 ? 10 : ratio <= 0.8 ? 9 : 8;
            tps = 300 / Math.Max(0.3, perToken);
        }
        else if (!gpu && SizeGb <= 2.6)
        {
            fit = Fit.Fast;
            score = SizeGb <= 1.2 ? 9 : 8;
            tps = 40 / Math.Max(0.3, perToken);
        }
        else if (ramGb <= 0 || need <= (gpu ? vramGb : 0) + ramUsable)
        {
            fit = Moe ? Fit.Ok : Fit.Slow;
            double inVram = gpu ? Math.Min(1, (vramGb - 1) / need) : 0;   // частка моделі у відеопам'яті
            score = Moe ? 4 + (int)Math.Round(3 * inVram) : 2 + (int)Math.Round(3 * inVram);
            double seconds = perToken * inVram / 300 + perToken * (1 - inVram) / 40;
            tps = 1 / Math.Max(0.001, seconds);
        }
        else
        {
            fit = Fit.No;
            score = 1;
            tps = 0;
        }

        if (measured is > 0)
        {
            tps = measured.Value;
            // Справжній замір важливіший за розрахунок: 30+ ток/с — комфортно, 3 і менше — боляче.
            score = tps >= 40 ? 10 : tps >= 25 ? 9 : tps >= 15 ? 8 : tps >= 10 ? 7 : tps >= 6 ? 6 : tps >= 4 ? 5 : tps >= 2.5 ? 4 : tps >= 1.5 ? 3 : 2;
        }
        tps = Math.Min(tps, 150);

        string speed = tps <= 0 ? "" : $" · ≈ {Math.Round(tps):0} ток/с";
        string label = score switch
        {
            >= 8 => "Летить" + speed,
            >= 6 => "Нормально" + speed,
            >= 4 => "Повільно" + speed,
            >= 2 => "Дуже повільно" + speed,
            _ => "Не потягне",
        };
        string detail = fit switch
        {
            Fit.Fast when gpu => $"Уся модель ({need:0.#} ГБ) влазить у відеопам'ять ({vramGb:0} ГБ) — повна швидкість.",
            Fit.Fast => "Маленька модель — швидка навіть без відеокарти.",
            Fit.Ok => $"Потрібно {need:0.#} ГБ — більше, ніж відеопам'яті ({vramGb:0} ГБ). Частина піде в оперативну пам'ять, але це MoE, тож працює терпимо.",
            Fit.Slow => $"Потрібно {need:0.#} ГБ — більше, ніж відеопам'яті ({vramGb:0} ГБ). Частина піде в оперативну пам'ять — у рази повільніше.",
            _ => $"Потрібно {need:0.#} ГБ, а відеопам'яті й вільної оперативної разом лише ≈ {vramGb + ramUsable:0} ГБ.",
        };
        if (measured is > 0) detail = $"Заміряно на твоєму ПК: {measured:0.#} ток/с. " + detail;
        return new FitScore(score, fit, tps, label, detail);
    }

    /// <summary>Чи підходить під пошуковий запит (назва, id, опис, позначки).</summary>
    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        foreach (var word in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (!(Name.Contains(word, StringComparison.CurrentCultureIgnoreCase) ||
                  Id.Contains(word, StringComparison.OrdinalIgnoreCase) ||
                  Description.Contains(word, StringComparison.CurrentCultureIgnoreCase) ||
                  Tags.Any(t => t.Contains(word, StringComparison.CurrentCultureIgnoreCase))))
                return false;
        return true;
    }
}
