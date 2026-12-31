// Open Forge — «Артефакти», як у Claude: усе, що моделі написали в чатах кодом, — сторінки HTML, картинки SVG і код.
// Картка — назва (заголовок сторінки чи перший рядок), мова й чат; клік відкриває чат і артефакт у панелі праворуч.
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using OpenForge.App.Controls;
using OpenForge.App.Shell;
using OpenForge.Core.Chat;

namespace OpenForge.App.Views;

public sealed partial class ArtifactsPage : UserControl
{
    /// <summary>Артефакт з чату.</summary>
    public sealed record Item(string ChatId, string ChatTitle, DateTime Updated, string Lang, string Code, string Title, bool IsPage);

    readonly ShellViewModel vm;
    readonly Action<string, string> show;
    readonly StackPanel host = new();

    public ArtifactsPage(ShellViewModel vm, Action<string, string> show)
    {
        this.vm = vm;
        this.show = show;
        var root = Kit.Page("Артефакти",
            "Сторінки, картинки й код, які модель написала в чатах. Відкрий — і побачиш перегляд і код поруч з розмовою.", out var body);
        body.Children.Add(host);
        Content = root;
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) Fill(); };
    }

    [GeneratedRegex(@"```([\w+#.-]*)[^\n]*\n([\s\S]*?)```")]
    private static partial Regex CodeBlock();

    [GeneratedRegex(@"<title>\s*([^<]{1,80})\s*</title>", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlTitle();

    /// <summary>Знайти артефакти в усіх чатах: блоки коду від 3 рядків і всі сторінки HTML / SVG.</summary>
    public static List<Item> Collect(int limit = 200)
    {
        var items = new List<Item>();
        foreach (var summary in ChatStore.All())
        {
            if (ChatStore.Open(summary.Id) is not { } conv) continue;
            foreach (var m in conv.Messages.Where(m => m.Role == "assistant"))
                foreach (Match match in CodeBlock().Matches(m.Content))
                {
                    string lang = match.Groups[1].Value.Trim();
                    string code = match.Groups[2].Value;
                    bool page = ArtifactPanel.IsPage(lang, code);
                    if (!page && code.Split('\n').Length < 3) continue;
                    string title = page && HtmlTitle().Match(code) is { Success: true } t ? t.Groups[1].Value.Trim()
                        : page && lang.Equals("svg", StringComparison.OrdinalIgnoreCase) ? "Картинка SVG"
                        : FirstLine(code);
                    items.Add(new Item(conv.Id, conv.Title, conv.Updated, lang, code, title, page));
                    if (items.Count >= limit) return items;
                }
        }
        return items;
    }

    static string FirstLine(string code)
    {
        string line = code.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "Код";
        return line.Length > 60 ? line[..57] + "…" : line;
    }

    void Fill()
    {
        host.Children.Clear();
        var items = Collect();
        if (items.Count == 0)
        {
            host.Children.Add(Kit.Empty(Tone.Accent, "Shapes", "Ще немає артефактів",
                "Попроси модель зробити сторінку, картинку SVG чи програму — код з відповіді з'явиться тут.",
                Kit.Button("Новий чат", "Plus", "Button.Primary", () => vm.Chat.NewChat())));
            return;
        }
        var grid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 12, -12, 0) };
        foreach (var it in items)
        {
            var s = new StackPanel();
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var tile = new ToneTile { Tone = it.IsPage ? Tone.Accent : Tone.Neutral, Icon = it.IsPage ? "Eye" : "FileCode", Size = 30 };
            DockPanel.SetDock(tile, Dock.Left);
            top.Children.Add(tile);
            var kind = Kit.Text(it.IsPage ? (it.Lang.Equals("svg", StringComparison.OrdinalIgnoreCase) ? "SVG" : "Сторінка") : (it.Lang.Length > 0 ? it.Lang : "код"), "Text.Caption", wrap: false);
            kind.Margin = new Thickness(10, 0, 0, 0);
            kind.VerticalAlignment = VerticalAlignment.Center;
            top.Children.Add(kind);
            s.Children.Add(top);
            var title = Kit.Text(it.Title, "Text.Headline", wrap: false);
            title.FontSize = 14;
            s.Children.Add(title);
            var chat = Kit.Text(it.ChatTitle + " · " + ChatsPage.Ago(it.Updated), "Text.Secondary", wrap: false);
            chat.FontSize = 12;
            chat.Margin = new Thickness(0, 2, 0, 0);
            s.Children.Add(chat);
            var card = new Card { Padding = new Thickness(16, 14, 16, 14), Content = s, IsInteractive = true, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 12, 12) };
            var item = it;
            card.MouseLeftButtonUp += (_, _) =>
            {
                vm.Chat.Open(item.ChatId);
                Dispatcher.BeginInvoke(() => show(item.Lang, item.Code), System.Windows.Threading.DispatcherPriority.Loaded);
            };
            grid.Children.Add(card);
        }
        host.Children.Add(grid);
    }
}
