// Open Forge — вікно встановлення (відкривається, коли запускаєш завантажений файл).
// Одна папка для всього: програма, моделі, чати, навички, знання й промти. Можна змінити папку,
// перенести вже завантажені моделі Ollama сюди й поставити ярлик на робочий стіл.
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenForge.App.Controls;
using OpenForge.App.Services;
using OpenForge.App.Shell;
using OpenForge.Core.Storage;

namespace OpenForge.App.Views;

public sealed class InstallWindow : AppWindow
{
    string folder;
    readonly TextBlock pathText, spaceText, errorText, statusText, heading, lead;
    readonly ToggleSwitch adopt, desktop;
    readonly ProgressBar bar;
    readonly StackPanel progressPanel;
    readonly Button installButton, changeButton, portableButton;
    bool busy;

    public InstallWindow()
    {
        Title = "Встановлення Open Forge";
        Width = 600;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        folder = Setup.SuggestFolder();

        var root = new StackPanel { Margin = new Thickness(32, CaptionHeight, 32, 28) };

        // ── Шапка: іконка, назва, версія ──
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        var icon = new Image
        {
            Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/OpenForge;component/Assets/app.ico")),
            Width = 56, Height = 56, Margin = new Thickness(0, 0, 16, 0),
        };
        DockPanel.SetDock(icon, Dock.Left);
        head.Children.Add(icon);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        heading = new TextBlock { Style = Res<Style>("Text.LargeTitle") };
        lead = new TextBlock { Style = Res<Style>("Text.Secondary"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
        titles.Children.Add(heading);
        titles.Children.Add(lead);
        head.Children.Add(titles);
        root.Children.Add(head);

        // ── Папка ──
        root.Children.Add(new TextBlock { Text = "Куди встановити", Style = Res<Style>("Text.Headline"), Margin = new Thickness(0, 0, 0, 4) });
        root.Children.Add(new TextBlock
        {
            Text = "У цій папці житимуть програма, усі моделі, чати, навички, знання й промти. Моделі займають багато місця — обирай диск, де його вдосталь.",
            Style = Res<Style>("Text.Secondary"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10),
        });
        var card = new Card { Padding = new Thickness(14, 10, 10, 10) };
        var row = new DockPanel();
        changeButton = new Button { Content = "Змінити…", Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Ui.SetIcon(changeButton, "FolderOpen");
        changeButton.Click += (_, _) => Pick();
        DockPanel.SetDock(changeButton, Dock.Right);
        row.Children.Add(changeButton);
        pathText = new TextBlock { Style = Res<Style>("Text.Body"), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        row.Children.Add(pathText);
        card.Content = row;
        root.Children.Add(card);
        spaceText = new TextBlock { Style = Res<Style>("Text.Caption"), Margin = new Thickness(2, 6, 0, 0) };
        root.Children.Add(spaceText);
        errorText = new TextBlock
        {
            Style = Res<Style>("Text.Secondary"), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(2, 6, 0, 0),
        };
        errorText.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Danger");
        root.Children.Add(errorText);

        // ── Параметри ──
        adopt = new ToggleSwitch { Content = "Перенести вже завантажені моделі сюди", IsChecked = true, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 18, 0, 0) };
        desktop = new ToggleSwitch { Content = "Ярлик на робочому столі", IsChecked = true, Margin = new Thickness(0, 14, 0, 0) };
        root.Children.Add(adopt);
        root.Children.Add(desktop);

        // ── Прогрес ──
        progressPanel = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 20, 0, 0) };
        statusText = new TextBlock { Style = Res<Style>("Text.Secondary"), TextTrimming = TextTrimming.CharacterEllipsis };
        bar = new ProgressBar { Maximum = 100, Height = 6, Margin = new Thickness(0, 8, 0, 0) };
        progressPanel.Children.Add(statusText);
        progressPanel.Children.Add(bar);
        root.Children.Add(progressPanel);

        // ── Кнопки ──
        var buttons = new DockPanel { Margin = new Thickness(0, 26, 0, 0), LastChildFill = false };
        portableButton = new Button { Content = "Запустити без встановлення", Style = Res<Style>("Button.Plain") };
        portableButton.Click += (_, _) => RunPortable();
        DockPanel.SetDock(portableButton, Dock.Left);
        buttons.Children.Add(portableButton);
        installButton = new Button { Style = Res<Style>("Button.Primary"), IsDefault = true, MinWidth = 140 };
        installButton.Click += async (_, _) => await InstallAsync();
        DockPanel.SetDock(installButton, Dock.Right);
        buttons.Children.Add(installButton);
        root.Children.Add(buttons);

        var surface = new Border { Child = root };
        surface.SetResourceReference(Border.BackgroundProperty, "Brush.ContentBg");
        // Кнопки вікна поверх вмісту: згорнути й закрити.
        var layers = new Grid();
        layers.Children.Add(surface);
        layers.Children.Add(new CaptionButtons(canMaximize: false));
        Content = layers;

        Closing += (_, e) => { if (busy) e.Cancel = true; };   // не переривати перенесення на півдорозі
        ShowFolder();
        _ = DescribeModelsAsync();
    }

    T Res<T>(string key) where T : class => (T)FindResource(key);

    void ShowFolder()
    {
        bool update = Setup.IsUpdate(folder);
        heading.Text = update ? "Оновлення Open Forge" : "Open Forge";
        lead.Text = update
            ? $"Буде встановлено версію {Setup.Version}. Чати, моделі й налаштування залишаться на місці."
            : $"Версія {Setup.Version} · нейромережі прямо на твоєму ПК, без хмари й підписок.";
        installButton.Content = update ? "Оновити" : "Встановити";

        pathText.Text = folder;
        pathText.ToolTip = folder;
        long free = DataLocation.FreeSpace(folder);
        spaceText.Text = free < 0 ? "" : "Вільно на диску: " + DataLocation.FormatSize(free);
        string? error = DataLocation.Validate(folder);
        errorText.Text = error ?? "";
        errorText.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
        installButton.IsEnabled = error == null && !busy;
    }

    async Task DescribeModelsAsync()
    {
        var (from, bytes) = await Task.Run(DataLocation.ForeignModelsSize);
        if (from == null || bytes <= 0) return;
        adopt.Description = $"{DataLocation.FormatSize(bytes)} зараз лежать у {from}. Їх буде перенесено, щоб усе було в одній папці.";
        adopt.Visibility = Visibility.Visible;
    }

    void Pick()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Куди встановити Open Forge" };
        try
        {
            string? parent = Path.GetDirectoryName(folder);
            if (parent != null && Directory.Exists(parent)) dialog.InitialDirectory = parent;
        }
        catch (ArgumentException) { }
        if (dialog.ShowDialog(this) != true) return;
        folder = DataLocation.Resolve(dialog.FolderName);
        ShowFolder();
    }

    async Task InstallAsync()
    {
        if (busy || DataLocation.Validate(folder) != null) return;
        busy = true;
        installButton.IsEnabled = changeButton.IsEnabled = portableButton.IsEnabled = adopt.IsEnabled = desktop.IsEnabled = false;
        progressPanel.Visibility = Visibility.Visible;
        errorText.Visibility = Visibility.Collapsed;
        var progress = new Progress<(string Status, double Percent)>(p =>
        {
            statusText.Text = p.Status;
            bar.Value = p.Percent;
        });

        try
        {
            string exe = await Setup.InstallAsync(folder, adopt.Visibility == Visibility.Visible && adopt.IsChecked == true,
                desktop.IsChecked == true, progress, CancellationToken.None);
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = folder })?.Dispose();
            busy = false;
            Application.Current.Shutdown();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            busy = false;
            errorText.Text = "Не вдалося встановити: " + ex.Message + " Файли, які вже були на місці, не зачеплено.";
            errorText.Visibility = Visibility.Visible;
            progressPanel.Visibility = Visibility.Collapsed;
            installButton.IsEnabled = changeButton.IsEnabled = portableButton.IsEnabled = adopt.IsEnabled = desktop.IsEnabled = true;
        }
    }

    /// <summary>Просто запустити цей файл як програму, нічого не встановлюючи.</summary>
    void RunPortable()
    {
        if (Environment.ProcessPath is { } self)
            Process.Start(new ProcessStartInfo(self, "/portable") { UseShellExecute = false })?.Dispose();
        Application.Current.Shutdown();
    }
}
