// Open Forge — «Пам'ять розмови» (показник у полі вводу): скільки місця з вікна контексту моделі вже зайнято
// і чим саме (інструкція, повідомлення, файли, відповіді інструментів). Чат оновлює ці числа після кожної відповіді.
using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenForge.App.Theme;

namespace OpenForge.App.Shell;

public sealed partial class ContextPart : ObservableObject
{
    public ContextPart(string name, string brush)
    {
        Name = name;
        BrushKey = brush;
    }

    public string Name { get; }
    public string BrushKey { get; }
    public Brush Brush => ThemeService.Brush(BrushKey);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text))]
    int tokens;

    public string Text => ContextUsage.Format(Tokens);

    internal void RefreshBrush() => OnPropertyChanged(nameof(Brush));
}

public sealed partial class ContextUsage : ObservableObject
{
    readonly bool agent;

    /// <param name="agent">Пам'ять сесії агента: стискати її не треба, старі кроки він відкидає сам.</param>
    public ContextUsage(bool agent = false)
    {
        this.agent = agent;
        Parts =
        [
            new ContextPart("Інструкція", "Purple"),
            new ContextPart("Повідомлення", "Accent"),
            new ContextPart("Файли й знання", "Teal"),
            new ContextPart("Інструменти агента", "Warning"),
        ];
        ThemeService.Changed += () => { foreach (var p in Parts) p.RefreshBrush(); };
    }

    public ObservableCollection<ContextPart> Parts { get; }

    /// <summary>Розмір вікна контексту моделі в токенах (налаштування «Пам'ять розмови»).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsedText), nameof(Percent), nameof(Hint))]
    int limit = 8192;

    public int Used => Parts.Sum(p => p.Tokens);
    public double Percent => Limit <= 0 ? 0 : Math.Min(100, Used * 100.0 / Limit);
    public string UsedText => $"{Format(Used)} з {Format(Limit)}";

    public string Hint => agent
        ? Used == 0 ? "Сесію ще не почато." : "Коли місце закінчиться, агент сам відкине найстаріші кроки. Файли в папці лишаються."
        : Used == 0
        ? "Розмову ще не почато. Коли пам'ять заповниться, старі повідомлення модель забуває — тоді допоможе «Стиснути розмову»."
        : Percent >= 80
            ? "Пам'ять майже заповнена — модель скоро почне забувати початок. Стисни розмову."
            : $"Вільно ще ≈ {Format(Limit - Used)} токенів (≈ {Math.Max(0, (Limit - Used) / 330)} сторінок тексту).";

    /// <summary>Оновити розбивку (викликає чат після кожної відповіді).</summary>
    public void Set(int instruction, int messages, int files, int tools)
    {
        Parts[0].Tokens = instruction;
        Parts[1].Tokens = messages;
        Parts[2].Tokens = files;
        Parts[3].Tokens = tools;
        OnPropertyChanged(nameof(Used));
        OnPropertyChanged(nameof(UsedText));
        OnPropertyChanged(nameof(Percent));
        OnPropertyChanged(nameof(Hint));
    }

    public static string Format(int tokens) => tokens >= 1000 ? $"{tokens / 1000.0:0.#}K" : tokens.ToString();
}
