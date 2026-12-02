// Open Forge — «Знання»: папки з документами (PDF, Word, нотатки, код), у яких модель шукає відповіді.
// Підключити / прибрати папку, оновити індекс з прогресом, увімкнути пошук у чаті й перевірити пошук запитом.
using System.Windows;
using System.Windows.Controls;
using OpenForge.App.Controls;
using OpenForge.App.Services;
using OpenForge.App.Shell;
using OpenForge.Core.Knowledge;
using OpenForge.Core.Storage;

namespace OpenForge.App.Views;

public sealed class KnowledgePage : UserControl
{
    readonly StackPanel folders = new(), results = new();
    readonly ToggleSwitch use;
    readonly ProgressBar bar = new() { Maximum = 100, Height = 6, Margin = new Thickness(0, 8, 0, 0) };
    readonly TextBlock status;
    readonly StackPanel progress = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 0) };
    readonly Button refresh;
    readonly TextBox query = new();
    CancellationTokenSource? indexing;

    public KnowledgePage(ShellViewModel vm)
    {
        refresh = Kit.Button("Оновити індекс", "RefreshCw", click: () => _ = RefreshAsync());
        var root = Kit.Page("Знання",
            "Підключи папки з документами — модель шукатиме в них відповіді й показуватиме, з якого файлу взяла. Усе працює без інтернету.",
            out var body, refresh, Kit.Button("Підключити папку", "FolderOpen", "Button.Primary", () => _ = AddAsync()));

        use = new ToggleSwitch
        {
            Content = "Шукати в знаннях під час розмови",
            Description = "Перед відповіддю модель отримує кілька найближчих уривків з твоїх документів.",
            IsChecked = SettingsStore.Current.UseKnowledge,
            Margin = new Thickness(16, 12, 16, 12),
        };
        use.Checked += (_, _) => SettingsStore.Update(s => s.UseKnowledge = true);
        use.Unchecked += (_, _) => SettingsStore.Update(s => s.UseKnowledge = false);
        body.Children.Add(Kit.Section("Як користуватись", Tone.Success, "BookOpen"));
        body.Children.Add(Kit.Card(use));

        status = Kit.Text("", "Text.Secondary", wrap: false);
        progress.Children.Add(status);
        progress.Children.Add(bar);
        body.Children.Add(progress);

        body.Children.Add(folders);

        // Перевірка пошуку: що знайде модель за цим запитом.
        body.Children.Add(Kit.Section("Перевірити пошук", Tone.Accent, "Search"));
        query.SetResourceReference(StyleProperty, "TextBox.Search");
        Field.SetPlaceholder(query, "Напиши питання й натисни Enter — побачиш, які уривки отримає модель");
        query.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Search(); };
        body.Children.Add(query);
        results.Margin = new Thickness(0, 10, 0, 0);
        body.Children.Add(results);

        Content = root;
        Loaded += (_, _) => FillFolders();
    }

    void FillFolders()
    {
        folders.Children.Clear();
        var list = KnowledgeIndex.Folders();
        folders.Children.Add(Kit.Section(list.Count == 0 ? "Папки" : $"Папки · {list.Count}", Tone.Success, "Folder"));
        if (list.Count == 0)
        {
            folders.Children.Add(Kit.Empty(Tone.Success, "BookOpen", "Ще немає жодної папки",
                "Підключи папку з конспектами, книжками, документацією чи кодом — і питай про них у чаті.",
                Kit.Button("Підключити папку", "FolderOpen", "Button.Primary", () => _ = AddAsync())));
            return;
        }
        var stack = new StackPanel();
        for (int i = 0; i < list.Count; i++)
        {
            var f = list[i];
            if (i > 0) stack.Children.Add(Kit.Divider());
            string name = System.IO.Path.GetFileName(f.Folder.TrimEnd('\\')) is { Length: > 0 } n ? n : f.Folder;
            string detail = !f.Exists
                ? "Папку не знайдено — можливо, диск відключено. " + f.Folder
                : f.Files == 0
                    ? "Ще не проіндексовано — натисни «Оновити індекс». " + f.Folder
                    : $"{f.Files} файлів · {f.Chunks} уривків · {DataLocation.FormatSize(f.Bytes)} · {f.Folder}";
            var tile = new ToneTile { Tone = f.Exists ? Tone.Success : Tone.Danger, Icon = f.Exists ? "Folder" : "TriangleAlert", Size = 32 };
            stack.Children.Add(Kit.Row(name, detail, tile,
                Kit.IconButton("FolderOpen", "Відкрити папку", () => Launcher.Open(f.Folder)),
                Kit.IconButton("Trash2", "Прибрати зі знань (файли на диску не видаляються)", () => _ = RemoveAsync(f.Folder))));
        }
        folders.Children.Add(Kit.Card(stack));
    }

    async Task AddAsync()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Папка з документами для «Знань»" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        KnowledgeIndex.AddFolder(dialog.FolderName);
        FillFolders();
        await RefreshAsync();
    }

    async Task RemoveAsync(string folder)
    {
        if (!await ConfirmSheet.AskAsync(this, "Прибрати папку зі знань?",
                "Модель більше не шукатиме в ній. Самі файли на диску залишаться.", "Прибрати", destructive: true)) return;
        indexing?.Cancel();
        await Task.Run(() => KnowledgeIndex.RemoveFolder(folder));
        FillFolders();
    }

    async Task RefreshAsync()
    {
        if (indexing != null) { indexing.Cancel(); return; }   // друге натискання — зупинити
        indexing = new CancellationTokenSource();
        refresh.Content = "Зупинити";
        progress.Visibility = Visibility.Visible;
        bar.Value = 0;
        status.Text = "Шукаю документи…";
        var p = new Progress<IndexProgress>(x =>
        {
            bar.Value = x.Total == 0 ? 100 : x.Done * 100.0 / x.Total;
            status.Text = x.Total == 0 ? "Шукаю документи…" : $"Читаю {x.Done} з {x.Total}: {System.IO.Path.GetFileName(x.File)}";
        });
        try
        {
            await Task.Run(() => KnowledgeIndex.RefreshAsync(p, indexing.Token));
            status.Text = "Індекс оновлено.";
        }
        catch (OperationCanceledException)
        {
            status.Text = "Зупинено. Уже прочитані файли збережено.";
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException)
        {
            status.Text = "Не вдалося оновити: " + e.Message;
        }
        finally
        {
            indexing.Dispose();
            indexing = null;
            refresh.Content = "Оновити індекс";
            FillFolders();
        }
    }

    void Search()
    {
        results.Children.Clear();
        string q = query.Text.Trim();
        if (q.Length == 0) return;
        var hits = KnowledgeIndex.Search(q, 5);
        if (hits.Count == 0)
        {
            results.Children.Add(Kit.Text(KnowledgeIndex.HasDocuments
                ? "Нічого схожого не знайшлося. Спробуй інші слова — пошук іде за словами з документів."
                : "Знань ще немає — підключи папку й онови індекс.", "Text.Secondary"));
            return;
        }
        foreach (var h in hits)
        {
            var s = new StackPanel { Margin = new Thickness(16, 12, 16, 12) };
            var head = new DockPanel();
            var open = Kit.IconButton("ExternalLink", "Відкрити файл", () => Launcher.Open(h.File));
            DockPanel.SetDock(open, Dock.Right);
            head.Children.Add(open);
            head.Children.Add(Kit.Text(h.Name, "Text.Headline", wrap: false));
            s.Children.Add(head);
            var text = Kit.Text(h.Text.Length > 400 ? h.Text[..400] + "…" : h.Text, "Text.Secondary");
            text.Margin = new Thickness(0, 4, 0, 0);
            s.Children.Add(text);
            results.Children.Add(Kit.Card(s));
        }
    }
}
