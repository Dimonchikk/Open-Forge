// Open Forge — повідомлення в чаті для інтерфейсу: текст (наживо під час відповіді), міркування, вкладення,
// швидкість, джерела зі «Знань» і картки «Зберегти навичку?» / «Запам'ятати?».
using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using OpenForge.Core.Chat;

namespace OpenForge.App.Chat;

/// <summary>Пропозиція моделі: зберегти навичку або факт про користувача.</summary>
public sealed partial class Proposal : ObservableObject
{
    public Proposal(bool isSkill, string title, string description, string body)
    {
        IsSkill = isSkill;
        Title = title;
        Description = description;
        Body = body;
    }

    public bool IsSkill { get; }
    public string Title { get; set; }
    public string Description { get; set; }
    public string Body { get; set; }

    public string Heading => IsSkill ? "Модель пропонує нову навичку" : "Запам'ятати про тебе?";
    public string Icon => IsSkill ? "WandSparkles" : "Brain";

    /// <summary>null — ще не вирішено; інакше — що сталося («Збережено», «Відхилено»).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    string? outcome;

    public bool IsOpen => Outcome == null;
}

/// <summary>Вкладення в повідомленні: картинка (мініатюра) або файл (назва).</summary>
public sealed record AttachmentView(string Name, bool IsImage, BitmapImage? Thumb);

public sealed partial class MessageItem : ObservableObject
{
    public MessageItem(StoredMessage stored)
    {
        Stored = stored;
        text = stored.Content;
        thinking = stored.Thinking ?? "";
        // Старі чати (2.x) тримали міркування в тексті між <think>…</think>.
        if (stored.Role == "assistant" && text.StartsWith("<think>", StringComparison.Ordinal))
        {
            int end = text.IndexOf("</think>", StringComparison.Ordinal);
            if (end > 0)
            {
                thinking = text[7..end].Trim();
                text = text[(end + 8)..].TrimStart();
            }
        }
        stats = stored.Stats ?? "";
        foreach (var img in stored.Images ?? [])
            Attachments.Add(new AttachmentView("Зображення", true, Thumbnail(img)));
        foreach (var f in stored.Files ?? [])
            Attachments.Add(new AttachmentView(f.Name, false, null));
    }

    /// <summary>Що зберігається в файлі чату.</summary>
    public StoredMessage Stored { get; }

    public string Role => Stored.Role;
    public bool IsUser => Role == "user";
    public bool IsAssistant => Role == "assistant";
    public bool IsSummary => Role == "summary";

    [ObservableProperty] string text;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasThinking), nameof(ThinkingLabel))]
    string thinking;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThinkingLabel), nameof(ShowActions))]
    bool streaming;

    [ObservableProperty] bool thinkingOpen;

    /// <summary>Остання відповідь у чаті (лише під нею кнопка «Ще раз»).</summary>
    [ObservableProperty] bool isLast;
    [ObservableProperty] string stats;
    [ObservableProperty] string? error;

    /// <summary>Скільки секунд модель думала.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThinkingLabel))]
    double thinkSeconds;

    /// <summary>Відповідь зараз читається вголос («Слухати»).</summary>
    [ObservableProperty] bool isSpeaking;

    public bool HasThinking => !string.IsNullOrWhiteSpace(Thinking);
    public bool ShowActions => !Streaming;

    public string ThinkingLabel => Streaming && string.IsNullOrEmpty(Text)
        ? "Думає…"
        : ThinkSeconds >= 1 ? $"Думав {ThinkSeconds:0} с" : "Міркування";

    public ObservableCollection<AttachmentView> Attachments { get; } = [];
    public bool HasAttachments => Attachments.Count > 0;

    /// <summary>Уривки зі «Знань», на які спиралася відповідь.</summary>
    public ObservableCollection<string> Sources { get; } = [];

    public ObservableCollection<Proposal> Proposals { get; } = [];

    /// <summary>Передати поточний стан у збережене повідомлення.</summary>
    public void Commit()
    {
        Stored.Content = Text;
        Stored.Thinking = string.IsNullOrWhiteSpace(Thinking) ? null : Thinking;
        Stored.Stats = string.IsNullOrEmpty(Stats) ? null : Stats;
        Stored.ThinkSec = Math.Round(ThinkSeconds, 1);
    }

    public static BitmapImage? Thumbnail(string base64)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = new MemoryStream(Convert.FromBase64String(base64));
            image.DecodePixelHeight = 240;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is FormatException or NotSupportedException or IOException or InvalidOperationException)
        {
            return null;
        }
    }
}
