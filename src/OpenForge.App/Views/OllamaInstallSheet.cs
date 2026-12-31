// Open Forge — аркуш «Встановити Ollama»: що це, куди стане (папку й диск можна обрати), скільки місця;
// потім прогрес завантаження, перевірка підпису й тихе встановлення без прав адміністратора.
// Якщо Ollama вже встановлена — той самий аркуш переносить її в іншу папку чи на інший диск.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenForge.App.Controls;
using OpenForge.Core.Ollama;
using OpenForge.Core.Storage;

namespace OpenForge.App.Views;

public sealed class OllamaInstallSheet : UserControl
{
    readonly StackPanel progressPanel = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 16, 0, 0) };
    readonly ProgressBar bar = new() { Maximum = 100, Margin = new Thickness(0, 6, 0, 4) };
    readonly TextBlock status = new();
    readonly TextBlock amount = new();
    readonly TextBlock error = new() { Visibility = Visibility.Collapsed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
    readonly Button install = new() { Content = "Встановити" };
    readonly Button cancel = new() { Content = "Пізніше", Margin = new Thickness(0, 0, 8, 0) };
    CancellationTokenSource? work;
    string target = OllamaInstaller.TargetDir;
    readonly TextBlock targetText = new();
    readonly TextBlock spaceText = new();
    readonly string? currentDir = OllamaInstaller.CurrentDir;

    public OllamaInstallSheet()
    {
        var root = new StackPanel();

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var tile = new ToneTile { Tone = Tone.Success, Icon = "Download", Size = 40, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(tile, Dock.Left);
        head.Children.Add(tile);
        var titles = new StackPanel();
        titles.Children.Add(new TextBlock { Text = currentDir == null ? "Встановити Ollama" : "Перевстановити чи перенести Ollama", Style = (Style)FindResource("Text.Title") });
        titles.Children.Add(new TextBlock
        {
            Text = currentDir == null
                ? "Ollama — безкоштовна програма, яка запускає моделі на твоєму ПК. Без неї чат і завантаження моделей не працюють. " +
                  "Open Forge завантажить офіційний інсталятор з ollama.com, перевірить його цифровий підпис і встановить без прав адміністратора."
                : "Ollama зараз стоїть у «" + currentDir + "». Обери нову папку чи диск — Open Forge встановить свіжу версію туди, " +
                  "переведе автозапуск і прибере стару копію програми. Моделі лишаються на місці.",
            Style = (Style)FindResource("Text.Secondary"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0),
        });
        head.Children.Add(titles);
        root.Children.Add(head);

        // Подробиці: куди, скільки місця, де будуть моделі.
        var card = new Card { Padding = new Thickness(14, 10, 14, 10) };
        var rows = new StackPanel();
        if (currentDir != null && string.Equals(target, currentDir, StringComparison.OrdinalIgnoreCase))
            target = OllamaInstaller.DataDir;   // для перенесення одразу пропонуємо папку даних
        var change = new Button { Content = "Змінити…", Style = (Style)FindResource("Button.Plain"), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        change.Click += (_, _) => PickFolder();
        if (currentDir != null) rows.Children.Add(Row("FolderOpen", "Зараз", currentDir));
        rows.Children.Add(Row("Folder", "Куди", targetText, change));
        rows.Children.Add(Row("HardDrive", "Місце", spaceText, null));
        ShowTarget();
        rows.Children.Add(Row("Package", "Моделі", DataLocation.OllamaUsesDataFolder
            ? "у папці даних Open Forge"
            : DataLocation.OllamaModelsFolder));
        rows.Children.Add(Row("Shield", "Безпека", "запускається лише файл, підписаний Ollama"));
        card.Content = rows;
        root.Children.Add(card);

        status.Style = (Style)FindResource("Text.Secondary");
        amount.Style = (Style)FindResource("Text.Numeric");
        amount.FontSize = 12;
        var line = new DockPanel();
        DockPanel.SetDock(amount, Dock.Right);
        line.Children.Add(amount);
        line.Children.Add(status);
        progressPanel.Children.Add(line);
        progressPanel.Children.Add(bar);
        root.Children.Add(progressPanel);

        error.Style = (Style)FindResource("Text.Secondary");
        error.Foreground = (Brush)FindResource("Brush.Danger");
        root.Children.Add(error);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var manual = new Button { Content = "Встановити вручну…", Style = (Style)FindResource("Button.Plain"), Margin = new Thickness(0, 0, 12, 0) };
        manual.Click += (_, _) => Launcher.Open(OllamaService.DownloadUrl);
        cancel.Click += (_, _) =>
        {
            if (work != null) work.Cancel();
            else SheetHost.For(this)?.Close(false);
        };
        install.Style = (Style)FindResource("Button.Primary");
        install.IsDefault = true;
        install.Click += async (_, _) => await RunAsync();
        buttons.Children.Add(manual);
        buttons.Children.Add(cancel);
        buttons.Children.Add(install);
        root.Children.Add(buttons);
        Content = root;
        // Аркуш ставить фокус на перший елемент — переносимо на головну кнопку, щоб Enter одразу встановлював.
        Loaded += (_, _) => Dispatcher.BeginInvoke(() => install.Focus(), System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    UIElement Row(string icon, string label, string value) => Row(icon, label, new TextBlock { Text = value, ToolTip = value }, null);

    UIElement Row(string icon, string label, TextBlock text, Button? action)
    {
        var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
        var glyph = new Icon { Kind = icon, Size = 15, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        glyph.SetResourceReference(Icon.ForegroundProperty, "Brush.TextSecondary");
        DockPanel.SetDock(glyph, Dock.Left);
        row.Children.Add(glyph);
        var name = new TextBlock { Text = label, Width = 70, Style = (Style)FindResource("Text.Secondary"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(name, Dock.Left);
        row.Children.Add(name);
        if (action != null)
        {
            DockPanel.SetDock(action, Dock.Right);
            row.Children.Add(action);
        }
        text.Style = (Style)FindResource("Text.Body");
        text.FontSize = 13;
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(text);
        return row;
    }

    /// <summary>Обрати папку чи диск для Ollama (у вибраній папці з'явиться підпапка «Ollama»).</summary>
    void PickFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Куди встановити Ollama (можна обрати диск, наприклад D:\\)" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        string folder = dialog.FolderName.TrimEnd('\\');
        target = System.IO.Path.GetFileName(folder).Equals("Ollama", StringComparison.OrdinalIgnoreCase)
            ? folder
            : System.IO.Path.Combine(folder.Length == 2 ? folder + "\\" : folder, "Ollama");
        ShowTarget();
    }

    void ShowTarget()
    {
        targetText.Text = target;
        targetText.ToolTip = target;
        spaceText.Text = $"≈ 4 ГБ · вільно на {System.IO.Path.GetPathRoot(target)} {DataLocation.FormatSize(DataLocation.FreeSpace(target))}";
        error.Visibility = Visibility.Collapsed;
        if (OllamaInstaller.CheckSpace(target) is { } space) ShowError(space);
        install.Content = currentDir == null ? "Встановити" : "Встановити сюди";
    }

    void ShowError(string text)
    {
        error.Text = text;
        error.Visibility = Visibility.Visible;
    }

    async Task RunAsync()
    {
        error.Visibility = Visibility.Collapsed;
        progressPanel.Visibility = Visibility.Visible;
        install.IsEnabled = false;
        cancel.Content = "Скасувати";
        SheetHost.SetCanDismiss(this, false);
        work = new CancellationTokenSource();

        var progress = new Progress<PullProgress>(p =>
        {
            status.Text = p.Status + "…";
            bar.IsIndeterminate = p.Total <= 0;
            bar.Value = p.Percent;
            amount.Text = p.Total > 0 ? $"{DataLocation.FormatSize(p.Completed)} з {DataLocation.FormatSize(p.Total)}" : "";
            // Сам інсталятор зупинити посередині не можна — лише завантаження.
            cancel.IsEnabled = p.Status.StartsWith("Завантажую", StringComparison.Ordinal) || p.Status.StartsWith("Перевіряю", StringComparison.Ordinal);
        });

        bool ok = false;
        try
        {
            string dir = target;
            await Task.Run(() => OllamaInstaller.InstallAsync(dir, progress, work.Token));
            ok = true;
        }
        catch (OperationCanceledException)
        {
            ShowError("Завантаження зупинено. Наступного разу воно продовжиться з того ж місця.");
        }
        catch (FriendlyException e)
        {
            ShowError(e.Message);
        }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            ShowError("Не вдалося встановити: " + e.Message);
        }
        finally
        {
            work.Dispose();
            work = null;
            SheetHost.SetCanDismiss(this, true);
            install.IsEnabled = true;
            cancel.IsEnabled = true;
            cancel.Content = "Пізніше";
            if (!ok) progressPanel.Visibility = Visibility.Collapsed;
        }
        if (ok) SheetHost.For(this)?.Close(true);
    }
}
