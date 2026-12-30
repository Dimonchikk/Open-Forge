// Open Forge — захист від «зациклення»: малі моделі інколи починають без кінця писати той самий рядок
// («57. Перевірити файли… 58. Перевірити файли…»). Помічаємо це під час відповіді, зупиняємо модель
// і прибираємо повтори з тексту — так поводиться й Claude: відповідь не тягнеться безкінечно.
using System.Text;

namespace OpenForge.Core.Chat;

public static class RepetitionGuard
{
    /// <summary>Рядок без номера списку, маркера й зайвих пробілів — щоб «57. Текст» і «58. Текст» вважались однаковими.</summary>
    static string Norm(string line)
    {
        string t = line.Trim();
        int i = 0;
        while (i < t.Length && (char.IsDigit(t[i]) || t[i] is '.' or ')' or '-' or '*' or '•' or '#' or '>' || char.IsWhiteSpace(t[i]))) i++;
        t = t[i..];
        var sb = new StringBuilder(t.Length);
        bool space = false;
        foreach (char c in t)
        {
            if (char.IsWhiteSpace(c)) { if (!space) sb.Append(' '); space = true; }
            else { sb.Append(char.ToLowerInvariant(c)); space = false; }
        }
        return sb.ToString().Trim();
    }

    /// <summary>Повні рядки (останній, недописаний, не враховуємо), довші за 12 символів.</summary>
    static List<string> Lines(string text, bool complete)
    {
        var raw = text.Split('\n').ToList();
        if (complete && !text.EndsWith('\n') && raw.Count > 0) raw.RemoveAt(raw.Count - 1);
        return raw.Select(Norm).Where(l => l.Length >= 12).ToList();
    }

    /// <summary>Чи текст зациклився: той самий рядок 6 разів поспіль, 10 разів на 40 рядків,
    /// 2–3 рядки по колу або фраза, що повторюється без переносів.</summary>
    public static bool IsLooping(string text) => LoopStart(text, complete: true) >= 0;

    /// <summary>Прибрати зациклений хвіст: лишити текст до місця, де почались повтори (самі повтори — щонайбільше двічі).</summary>
    public static string TrimLoop(string text)
    {
        int cut = LoopStart(text, complete: false);
        return cut < 0 ? text : text[..cut].TrimEnd() + "\n\n…";
    }

    /// <summary>Позиція, з якої текст варто обрізати, або −1, якщо зациклення немає.</summary>
    static int LoopStart(string text, bool complete)
    {
        if (text.Length < 300) return -1;
        string tail = text.Length > 6000 ? text[^6000..] : text;
        int offset = text.Length - tail.Length;
        var lines = Lines(tail, complete);
        bool looping = false;
        if (lines.Count >= 6)
        {
            var last6 = lines.TakeLast(6).ToList();
            var last12 = lines.TakeLast(12).ToList();
            var window = lines.TakeLast(40).ToList();
            looping = last6.Distinct().Count() == 1
                      || last12.Count == 12 && last12.Distinct().Count() <= 3
                      || window.Count >= 16 && window.GroupBy(x => x).Max(g => g.Count()) >= 10;
        }
        if (looping)
        {
            // Обрізати з третьої появи рядка, який повторюється найчастіше.
            var counts = new Dictionary<string, int>();
            int pos = offset;
            foreach (string rawLine in tail.Split('\n'))
            {
                string n = Norm(rawLine);
                if (n.Length >= 12)
                {
                    counts[n] = counts.GetValueOrDefault(n) + 1;
                    if (counts[n] == 3) return pos;
                }
                pos += rawLine.Length + 1;
            }
            return Math.Max(0, text.Length - 1);
        }

        // Фраза по колу без переносів рядка: «добре добре добре…», «так і так і так і…».
        string t = text.Length > 1500 ? text[^1500..] : text;
        for (int period = 6; period <= 300 && period * 5 <= t.Length; period++)
        {
            string unit = t[^period..];
            if (unit.Count(char.IsLetter) < 3) continue;   // «-----» чи «=====» — не зациклення
            bool same = true;
            for (int k = 2; k <= 5 && same; k++)
                same = string.CompareOrdinal(t, t.Length - k * period, unit, 0, period) == 0;
            if (!same) continue;
            // Знайти початок повторів і лишити дві копії.
            int start = text.Length - period;
            while (start - period >= 0 && string.CompareOrdinal(text, start - period, unit, 0, period) == 0) start -= period;
            return Math.Min(text.Length, start + 2 * period);
        }
        return -1;
    }
}
