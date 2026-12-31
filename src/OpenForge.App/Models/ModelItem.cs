// Open Forge — модель у каталозі для інтерфейсу: картка, шкали, стан (встановлена / завантажується / ні).
using CommunityToolkit.Mvvm.ComponentModel;
using OpenForge.App.Controls;
using OpenForge.Core.Catalog;
using OpenForge.Core.Storage;

namespace OpenForge.App.Models;

/// <summary>Позначка на картці.</summary>
public sealed record ModelPill(Tone Tone, string Text, string Icon);

public sealed partial class ModelItem : ObservableObject
{
    public ModelItem(CatalogModel model) => Model = model;

    public CatalogModel Model { get; }
    public string Id => Model.Id;
    public string Name => Model.Name;
    public string Description => Model.Description;
    public string Subtitle => $"{Model.Publisher} · {DataLocation.FormatSize((long)(Model.SizeGb * 1024 * 1024 * 1024))}";

    /// <summary>Скільки займе на диску.</summary>
    public string SizeText => DataLocation.FormatSize((long)(Model.SizeGb * 1024 * 1024 * 1024));

    // ── Плитка за призначенням ──

    public string Icon => Model.Vision && Model.Purpose is Purpose.Chat or Purpose.Small ? "Eye" : Model.Purpose switch
    {
        Purpose.Code => "FileCode",
        Purpose.Reasoning => "Brain",
        Purpose.Translation => "Languages",
        Purpose.Small => "Zap",
        _ => "MessageSquare",
    };

    public Tone Tone => Model.Purpose switch
    {
        Purpose.Code => Tone.Teal,
        Purpose.Reasoning => Tone.Purple,
        Purpose.Translation => Tone.Warning,
        Purpose.Small => Tone.Success,
        _ => Tone.Accent,
    };

    public string PurposeText => Model.Purpose switch
    {
        Purpose.Code => "Код",
        Purpose.Reasoning => "Міркування",
        Purpose.Translation => "Переклад",
        Purpose.Small => "Швидка",
        _ => "Чат",
    };

    public IReadOnlyList<ModelPill> Pills
    {
        get
        {
            var list = new List<ModelPill>();
            if (Model.Uncensored) list.Add(new(Tone.Purple, "Без цензури", "Lock"));
            if (Model.Thinks) list.Add(new(Tone.Purple, "Міркує", "Sparkles"));
            if (Model.Vision) list.Add(new(Tone.Accent, "Бачить картинки", "Eye"));
            if (Model.Tools) list.Add(new(Tone.Teal, "Інструменти", "WandSparkles"));
            if (Model.Coder && Model.Purpose != Purpose.Code) list.Add(new(Tone.Teal, "Код", "FileCode"));
            if (Model.Moe) list.Add(new(Tone.Neutral, "MoE", "Layers"));
            if (!Model.Known) list.Add(new(Tone.Neutral, "Не з каталогу", "Info"));
            return list;
        }
    }

    // ── Шкали ──

    public int Power => Model.Power;
    public string PowerLabel => Model.PowerLabel;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FitValue), nameof(FitLabel), nameof(FitDetail), nameof(FitTone))]
    FitScore fit = new(0, OpenForge.Core.Catalog.Fit.No, 0, "Визначаю твій ПК…", "");

    public int FitValue => Fit.Score;
    public string FitLabel => Fit.Label;
    public string FitDetail => Fit.Detail;
    public Tone FitTone => Fit.Score >= 7 ? Tone.Success : Fit.Score >= 4 ? Tone.Warning : Tone.Danger;

    // ── Стан ──

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGet))]
    bool installed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGet))]
    bool downloading;

    [ObservableProperty] double progress;
    [ObservableProperty] string progressText = "";

    /// <summary>Вибрана для порівняння.</summary>
    [ObservableProperty] bool compare;

    /// <summary>Позначку «Порівняти» змінено (каталог рахує вибрані й не дає вибрати більше трьох).</summary>
    public event Action<ModelItem>? CompareToggled;

    partial void OnCompareChanged(bool value) => CompareToggled?.Invoke(this);

    public bool CanGet => !Installed && !Downloading;

    internal CancellationTokenSource? Cancel;
}
