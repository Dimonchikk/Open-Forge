// Open Forge — каталог моделей: вкладки «З цензурою / Без цензури / Встановлені», пошук, фільтри, сортування,
// порадник («що поставити для коду на моєму ПК?»), завантаження з прогресом, видалення й порівняння.
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OpenForge.Core.Catalog;
using OpenForge.Core.Hardware;
using OpenForge.Core.Ollama;
using OpenForge.Core.Storage;

namespace OpenForge.App.Models;

public enum ModelsTab { Censored, Uncensored, Installed }

public enum ModelsSort { BestForPc, Power, Smallest, Name }

/// <summary>Завдання для порадника.</summary>
public enum AdvisorTask { Chat, Code, Reasoning, Translation, Vision }

public sealed partial class ModelsViewModel : ObservableObject
{
    readonly Dictionary<string, ModelItem> items = new(StringComparer.OrdinalIgnoreCase);
    PcSpecs? specs;

    /// <summary>Повідомлення для смужки внизу вікна (помилки й «готово»).</summary>
    public event Action<string, bool>? Notify;

    public ModelsViewModel()
    {
        foreach (var m in ModelCatalog.All) Add(new ModelItem(m));
        _ = Task.Run(() => HardwareInfo.Specs).ContinueWith(t =>
        {
            specs = t.Result;
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                ApplySpecs();
                Apply();
            });
        }, TaskScheduler.Default);
        Apply();
    }

    void Add(ModelItem item)
    {
        items[item.Id] = item;
        item.CompareToggled += OnCompareToggled;
    }

    void OnCompareToggled(ModelItem item)
    {
        if (item.Compare && items.Values.Count(i => i.Compare) > CompareLimit)
        {
            item.Compare = false;   // більше трьох поруч не вміщується
            Notify?.Invoke($"Порівнювати можна до {CompareLimit} моделей одночасно.", false);
            return;
        }
        CompareChanged();
    }

    /// <summary>Моделі, які зараз видно (після вкладки, фільтрів і сортування).</summary>
    public ObservableCollection<ModelItem> Visible { get; } = [];

    // ── Вкладки й фільтри ──

    [ObservableProperty] ModelsTab tab = ModelsTab.Censored;
    [ObservableProperty] string query = "";
    /// <summary>0 — усі, далі за Purpose (+1), 6 — «бачать картинки».</summary>
    [ObservableProperty] int purposeIndex;
    [ObservableProperty] ModelsSort sort = ModelsSort.BestForPc;
    [ObservableProperty] bool onlyFits;

    public int TabIndex
    {
        get => (int)Tab;
        set { if (value >= 0) Tab = (ModelsTab)value; }
    }

    public int SortIndex
    {
        get => (int)Sort;
        set { if (value >= 0) Sort = (ModelsSort)value; }
    }

    public bool IsUncensoredTab => Tab == ModelsTab.Uncensored;
    public bool IsInstalledTab => Tab == ModelsTab.Installed;

    [ObservableProperty] string countText = "";
    [ObservableProperty] bool isEmpty;

    partial void OnTabChanged(ModelsTab value)
    {
        OnPropertyChanged(nameof(TabIndex));
        OnPropertyChanged(nameof(IsUncensoredTab));
        OnPropertyChanged(nameof(IsInstalledTab));
        Apply();
        UpdateAdvice();
    }

    partial void OnQueryChanged(string value) => Apply();
    partial void OnPurposeIndexChanged(int value) => Apply();
    partial void OnOnlyFitsChanged(bool value) => Apply();

    partial void OnSortChanged(ModelsSort value)
    {
        OnPropertyChanged(nameof(SortIndex));
        Apply();
    }

    bool PassesPurpose(CatalogModel m) => PurposeIndex switch
    {
        0 => true,
        6 => m.Vision,
        _ => (int)m.Purpose == PurposeIndex - 1,
    };

    void Apply()
    {
        IEnumerable<ModelItem> list = items.Values.Where(i =>
            Tab switch
            {
                ModelsTab.Censored => !i.Model.Uncensored && i.Model.Known,
                ModelsTab.Uncensored => i.Model.Uncensored && i.Model.Known,
                _ => i.Installed || i.Downloading,
            }
            && PassesPurpose(i.Model) && i.Model.Matches(Query) && (!OnlyFits || i.FitValue >= 6));

        list = Sort switch
        {
            ModelsSort.Power => list.OrderByDescending(i => i.Power).ThenByDescending(i => i.FitValue),
            ModelsSort.Smallest => list.OrderBy(i => i.Model.SizeGb),
            ModelsSort.Name => list.OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            // «Найкращі для твого ПК»: спершу ті, що летять, серед них — найрозумніші.
            _ => list.OrderByDescending(i => Math.Min(i.FitValue, 8)).ThenByDescending(i => i.Power).ThenBy(i => i.Model.SizeGb),
        };

        var result = list.ToList();
        Visible.Clear();
        foreach (var i in result) Visible.Add(i);
        IsEmpty = result.Count == 0;
        CountText = Tab == ModelsTab.Installed
            ? $"{result.Count} встановлено · {DataLocation.FormatSize((long)(result.Where(i => i.Installed).Sum(i => i.Model.SizeGb) * 1024 * 1024 * 1024))}"
            : $"{result.Count} {Plural(result.Count, "модель", "моделі", "моделей")}";
    }

    static string Plural(int n, string one, string few, string many) =>
        (n % 10 == 1 && n % 100 != 11) ? one : (n % 10 is >= 2 and <= 4 && n % 100 is < 12 or > 14) ? few : many;

    // ── Пристосування до ПК ──

    public string SpecsText => specs is { } s
        ? $"Оцінки для твого ПК: {(string.IsNullOrWhiteSpace(s.GpuName) ? "без відеокарти" : s.GpuName)} · відеопам'ять {s.VramGb:0} ГБ · оперативна {s.RamGb:0} ГБ"
        : "Визначаю твій ПК…";

    void ApplySpecs()
    {
        if (specs is not { } s) return;
        var measured = SettingsStore.Current.MeasuredSpeed;
        foreach (var i in items.Values)
            i.Fit = i.Model.FitFor(s.VramGb, s.RamGb, measured.TryGetValue(i.Id, out double tps) ? tps : null);
        OnPropertyChanged(nameof(SpecsText));
        UpdateAdvice();
    }

    /// <summary>Перерахувати оцінки (після тесту швидкості).</summary>
    public void RefreshFit()
    {
        ApplySpecs();
        Apply();
    }

    // ── Встановлені ──

    [ObservableProperty] bool ollamaOffline;

    /// <summary>Ollama взагалі немає на ПК — показуємо кнопку «Встановити Ollama».</summary>
    [ObservableProperty] bool ollamaNotInstalled;

    public event Action? InstallOllamaRequested;

    [RelayCommand]
    void InstallOllama() => InstallOllamaRequested?.Invoke();

    /// <summary>Підтягнути список встановлених з Ollama (при відкритті каталогу й після завантажень).</summary>
    public async Task RefreshInstalledAsync()
    {
        var installed = await OllamaClient.ModelsAsync();
        OllamaOffline = installed == null;
        if (installed == null) return;

        var names = new HashSet<string>(installed.Select(m => ModelCatalog.NoLatest(m.Name)), StringComparer.OrdinalIgnoreCase);
        foreach (var m in installed)
        {
            string id = ModelCatalog.NoLatest(m.Name);
            if (!items.ContainsKey(id))
            {
                var item = new ModelItem(ModelCatalog.Unknown(id, m.Size / 1e9));
                if (specs is { } s) item.Fit = item.Model.FitFor(s.VramGb, s.RamGb);
                Add(item);
            }
        }
        foreach (var i in items.Values) i.Installed = names.Contains(i.Id);
        InstalledNames = names;
        Apply();
    }

    /// <summary>Назви встановлених моделей (для вибору моделі в чаті).</summary>
    public IReadOnlySet<string> InstalledNames { get; private set; } = new HashSet<string>();

    // ── Завантаження й видалення ──

    [RelayCommand]
    async Task GetAsync(ModelItem item)
    {
        if (item.Downloading || item.Installed) return;
        item.Downloading = true;
        item.Progress = 0;
        item.ProgressText = "Підготовка…";
        item.Cancel = new CancellationTokenSource();
        var started = DateTime.UtcNow;
        var progress = new Progress<PullProgress>(p =>
        {
            item.Progress = p.Percent;
            item.ProgressText = p.Total > 0
                ? $"{p.Status} · {DataLocation.FormatSize(p.Completed)} з {DataLocation.FormatSize(p.Total)}{Eta(p, started)}"
                : p.Status + "…";
        });
        try
        {
            if (item.Model.GgufUrl is { } url)
                await Task.Run(() => ModelDownloader.ImportGgufAsync(item.Id, url, item.Model.GgufBytes, progress, item.Cancel.Token));
            else
                await Task.Run(() => ModelDownloader.PullAsync(item.Id, progress, item.Cancel.Token));
            item.Installed = true;
            Notify?.Invoke($"«{item.Name}» завантажено — можна спілкуватися.", false);
        }
        catch (OperationCanceledException)
        {
            // Скасував користувач — Ollama продовжить з того ж місця наступного разу.
        }
        catch (FriendlyException e)
        {
            Notify?.Invoke($"«{item.Name}»: {e.Message}", true);
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or System.IO.IOException)
        {
            Notify?.Invoke($"«{item.Name}»: завантаження перервалося ({e.Message}). Натисни «Отримати» ще раз — воно продовжиться.", true);
        }
        finally
        {
            item.Downloading = false;
            item.Cancel?.Dispose();
            item.Cancel = null;
            await RefreshInstalledAsync();
        }
    }

    static string Eta(PullProgress p, DateTime started)
    {
        double seconds = (DateTime.UtcNow - started).TotalSeconds;
        if (seconds < 3 || p.Completed <= 0 || p.Total <= p.Completed) return "";
        double left = (p.Total - p.Completed) / (p.Completed / seconds);
        return left < 60 ? " · ще < 1 хв" : left < 3600 ? $" · ще ~{left / 60:0} хв" : $" · ще ~{left / 3600:0.#} год";
    }

    [RelayCommand]
    static void CancelDownload(ModelItem item) => item.Cancel?.Cancel();

    /// <summary>Видалити (підтвердження питає сторінка).</summary>
    public async Task DeleteAsync(ModelItem item)
    {
        try
        {
            await ModelDownloader.DeleteAsync(item.Id);
            Notify?.Invoke($"«{item.Name}» видалено, місце звільнено.", false);
        }
        catch (FriendlyException e)
        {
            Notify?.Invoke(e.Message, true);
        }
        await RefreshInstalledAsync();
    }

    /// <summary>Додати модель за назвою Ollama або посиланням Hugging Face.</summary>
    public async Task AddByNameAsync(string name)
    {
        string id = NormalizeName(name);
        if (!items.TryGetValue(id, out var item))
        {
            item = new ModelItem(ModelCatalog.Unknown(id, 0));
            if (specs is { } s) item.Fit = item.Model.FitFor(s.VramGb, s.RamGb);
            Add(item);
        }
        Tab = ModelsTab.Installed;
        Apply();
        await GetAsync(item);
    }

    /// <summary>«https://huggingface.co/автор/репо» → «hf.co/автор/репо»; пробіли й «ollama pull» прибираємо.</summary>
    public static string NormalizeName(string text)
    {
        string s = text.Trim();
        foreach (var prefix in new[] { "ollama pull ", "ollama run " })
            if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) s = s[prefix.Length..].Trim();
        foreach (var prefix in new[] { "https://huggingface.co/", "http://huggingface.co/", "huggingface.co/", "https://hf.co/" })
            if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) s = "hf.co/" + s[prefix.Length..];
        if (s.StartsWith("https://ollama.com/", StringComparison.OrdinalIgnoreCase)) s = s["https://ollama.com/".Length..];
        if (s.StartsWith("library/", StringComparison.OrdinalIgnoreCase)) s = s["library/".Length..];
        return s.TrimEnd('/');
    }

    // ── Порівняння ──

    public IReadOnlyList<ModelItem> Compared => items.Values.Where(i => i.Compare).ToList();

    [ObservableProperty] int compareCount;

    /// <summary>Скільки моделей можна порівнювати одночасно.</summary>
    public const int CompareLimit = 3;

    void CompareChanged()
    {
        var chosen = items.Values.Where(i => i.Compare).ToList();
        CompareCount = chosen.Count;
        OnPropertyChanged(nameof(Compared));
    }

    [RelayCommand]
    void ClearCompare()
    {
        foreach (var i in items.Values) i.Compare = false;
        CompareChanged();
    }

    // ── Порадник ──

    [ObservableProperty] AdvisorTask advisorTask = AdvisorTask.Chat;
    [ObservableProperty] ModelItem? advice;
    [ObservableProperty] string adviceReason = "";

    public int AdvisorIndex
    {
        get => (int)AdvisorTask;
        set { if (value >= 0) AdvisorTask = (AdvisorTask)value; }
    }

    partial void OnAdvisorTaskChanged(AdvisorTask value)
    {
        OnPropertyChanged(nameof(AdvisorIndex));
        UpdateAdvice();
    }

    void UpdateAdvice()
    {
        if (specs == null) return;
        bool uncensored = Tab == ModelsTab.Uncensored;
        var pool = items.Values.Where(i => i.Model.Known && i.Model.Uncensored == uncensored && AdvisorTask switch
        {
            AdvisorTask.Code => i.Model.Coder,
            AdvisorTask.Reasoning => i.Model.Thinks,
            AdvisorTask.Translation => i.Model.Purpose == Purpose.Translation,
            AdvisorTask.Vision => i.Model.Vision,
            _ => i.Model.Purpose is Purpose.Chat or Purpose.Small,
        }).ToList();

        // Найрозумніша з тих, що летять; якщо таких немає — з тих, що працюють нормально.
        var best = pool.Where(i => i.FitValue >= 8).OrderByDescending(i => i.Power).ThenBy(i => i.Model.SizeGb).FirstOrDefault()
                   ?? pool.Where(i => i.FitValue >= 5).OrderByDescending(i => i.Power).ThenByDescending(i => i.FitValue).FirstOrDefault();
        Advice = best;
        AdviceReason = best == null
            ? "На жаль, для цього завдання немає моделі, яку твій ПК потягне комфортно."
            : best.FitValue >= 8
                ? $"Найрозумніша з тих, що летять на твоєму ПК: потужність {best.Power}/10, {best.FitLabel.ToLowerInvariant()}."
                : $"Найкращий компроміс для твого ПК: потужність {best.Power}/10, {best.FitLabel.ToLowerInvariant()}.";
    }
}
