// Open Forge — «Слухати»: озвучка відповіді голосом Windows (без інтернету).
// Береться український голос, якщо він встановлений у Windows, інакше — голос за замовчуванням.
// Розмітка Markdown прибирається, а блоки коду не читаються.
using System.Speech.Synthesis;
using System.Text.RegularExpressions;

namespace OpenForge.App.Chat;

public static partial class Speech
{
    static SpeechSynthesizer? synth;
    static Action? onDone;

    /// <summary>Чи є в Windows український голос (інакше українську прочитає англійський голос — погано).</summary>
    public static bool HasUkrainianVoice
    {
        get
        {
            try
            {
                using var s = new SpeechSynthesizer();
                return s.GetInstalledVoices().Any(v => v.Enabled && v.VoiceInfo.Culture.Name.StartsWith("uk", StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception e) when (e is PlatformNotSupportedException or InvalidOperationException) { return false; }
        }
    }

    public static void Say(string markdown, Action done, Action<string> error)
    {
        Stop();
        try
        {
            synth = new SpeechSynthesizer();
            synth.SetOutputToDefaultAudioDevice();
            var voices = synth.GetInstalledVoices().Where(v => v.Enabled).ToList();
            bool cyrillic = Regex.IsMatch(markdown, "[а-яіїєґА-ЯІЇЄҐ]");
            var voice = voices.FirstOrDefault(v => v.VoiceInfo.Culture.Name.StartsWith(cyrillic ? "uk" : "en", StringComparison.OrdinalIgnoreCase))
                        ?? (cyrillic ? voices.FirstOrDefault(v => v.VoiceInfo.Culture.Name.StartsWith("ru", StringComparison.OrdinalIgnoreCase)) : null);
            if (voice != null) synth.SelectVoice(voice.VoiceInfo.Name);
            else if (cyrillic)
                error("У Windows немає українського голосу, тож текст прочитає інший. Додати: Параметри → Час і мова → Мова → Українська → «Мовлення».");
            onDone = done;
            var current = synth;
            synth.SpeakCompleted += (_, _) =>
            {
                if (!ReferenceEquals(current, synth)) return;
                var d = onDone;
                onDone = null;
                d?.Invoke();
            };
            synth.SpeakAsync(Plain(markdown));
        }
        catch (Exception e) when (e is PlatformNotSupportedException or InvalidOperationException or ArgumentException)
        {
            synth = null;
            error("Озвучка недоступна: " + e.Message);
            done();
        }
    }

    public static void Stop()
    {
        var s = synth;
        synth = null;
        var d = onDone;
        onDone = null;
        if (s != null)
        {
            try { s.SpeakAsyncCancelAll(); }
            catch (InvalidOperationException) { }
            s.Dispose();
        }
        d?.Invoke();
    }

    /// <summary>Markdown → звичайний текст для читання вголос.</summary>
    static string Plain(string md)
    {
        string s = CodeBlock().Replace(md, " (тут блок коду) ");
        s = InlineCode().Replace(s, "$1");
        s = Link().Replace(s, "$1");
        s = Marks().Replace(s, "");
        s = ListMark().Replace(s, "");
        s = s.Replace("|", ", ");
        return s;
    }

    [GeneratedRegex(@"```[\s\S]*?(```|$)")] private static partial Regex CodeBlock();
    [GeneratedRegex(@"`([^`]*)`")] private static partial Regex InlineCode();
    [GeneratedRegex(@"\[([^\]]+)\]\([^)]*\)")] private static partial Regex Link();
    [GeneratedRegex(@"[*_#>~]+")] private static partial Regex Marks();
    [GeneratedRegex(@"(?m)^\s*([-+]|\d+\.)\s+")] private static partial Regex ListMark();
}
