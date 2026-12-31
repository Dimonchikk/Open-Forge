// Open Forge — «Чати», як у Claude: уся історія розмов з пошуком. Рядок — назва чату, проєкт і коли востаннє писали;
// клік відкриває чат. Пошук шукає і в назвах, і в тексті повідомлень.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OpenForge.App.Controls;
using OpenForge.App.Shell;
using OpenForge.Core.Chat;

namespace OpenForge.App.Views;

public sealed class ChatsPage : UserControl
{
    readonly ShellViewModel vm;
    readonly TextBox search = new();
    readonly StackPanel list = new();
    readonly TextBlock count;

    public ChatsPage(ShellViewModel vm)
    {
        this.vm = vm;
        var root = Kit.Page("Чати", "", out var body,
            Kit.Button("Новий чат", "Plus", "Button.Primary", () => vm.Chat.NewChat()));
        search.SetResourceReference(StyleProperty, "TextBox.Search");
        Field.SetPlaceholder(search, "Шукати в чатах…");
        search.Margin = new Thickness(0, 12, 0, 10);
        search.FontSize = 14;
        search.TextChanged += (_, _) => Fill();
        body.Children.Add(search);
        count = Kit.Text("", "Text.Caption", wrap: false);
        count.Margin = new Thickness(2, 0, 0, 8);
        body.Children.Add(count);
        body.Children.Add(list);
        Content = root;
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is not true) return;
            Fill();
            Dispatcher.BeginInvoke(() => search.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        };
        ChatStore.Changed += () => Dispatcher.BeginInvoke(() => { if (IsVisible) Fill(); });
    }

    /// <summary>Поставити курсор у пошук (Ctrl+F).</summary>
    public void FocusSearch() => Dispatcher.BeginInvoke(() => { search.Focus(); search.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);

    void Fill()
    {
        list.Children.Clear();
        var chats = ChatStore.Search(search.Text);
        var projects = ProjectStore.All().ToDictionary(p => p.Id, p => p.Name);
        count.Text = search.Text.Trim().Length > 0
            ? $"Знайдено: {chats.Count}"
            : $"Усього чатів: {chats.Count}";
        if (chats.Count == 0)
        {
            list.Children.Add(Kit.Empty(Tone.Accent, "MessageSquare",
                search.Text.Trim().Length > 0 ? "Нічого не знайдено" : "Ще немає розмов",
                search.Text.Trim().Length > 0 ? "Спробуй інше слово — пошук іде й по тексту повідомлень." : "Натисни «Новий чат» і напиши перше питання."));
            return;
        }
        var stack = new StackPanel();
        for (int i = 0; i < chats.Count && i < 300; i++)
        {
            var c = chats[i];
            if (i > 0) stack.Children.Add(Kit.Divider());
            string when = Ago(c.Updated);
            string detail = c.Project != null && projects.TryGetValue(c.Project, out var pn) ? $"{pn} · останнє повідомлення {when}" : $"Останнє повідомлення {when}";
            var leading = c.Pinned ? Star() : null;
            var row = Kit.Row(c.Title, detail, leading);
            row.Cursor = Cursors.Hand;
            row.Background = System.Windows.Media.Brushes.Transparent;
            string id = c.Id;
            row.MouseLeftButtonUp += (_, _) => vm.Chat.Open(id);
            stack.Children.Add(row);
        }
        list.Children.Add(Kit.Card(stack));
    }

    static UIElement Star()
    {
        var icon = new Icon { Kind = "Star", Size = 15, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(Icon.ForegroundProperty, "Brush.Warning");
        return icon;
    }

    /// <summary>«щойно», «5 хв тому», «3 год тому», «вчора», «12.11.2026».</summary>
    public static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalMinutes < 1) return "щойно";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes} хв тому";
        if (d.TotalHours < 24 && t.Date == DateTime.Today) return $"{(int)d.TotalHours} год тому";
        if (t.Date == DateTime.Today.AddDays(-1)) return "вчора";
        if (d.TotalDays < 7) return $"{(int)Math.Ceiling(d.TotalDays)} дн. тому";
        return t.ToString("dd.MM.yyyy");
    }
}
