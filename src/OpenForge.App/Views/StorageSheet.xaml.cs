// Open Forge — вибір і перенесення папки даних. При першому запуску пропонує диск з найбільшим запасом місця.
// Під час перенесення моделей Ollama зупиняється (файли моделей зайняті), а потім запускається знову.
using System.IO;
using System.Windows;
using System.Windows.Controls;
using OpenForge.App.Controls;
using OpenForge.App.Shell;
using OpenForge.Core.Ollama;
using OpenForge.Core.Storage;

namespace OpenForge.App.Views;

public partial class StorageSheet : UserControl
{
    readonly bool firstRun;
    readonly ShellViewModel vm;
    string folder;

    /// <param name="firstRun">true — перший запуск (вибір), false — перенесення з «Налаштувань».</param>
    public StorageSheet(bool firstRun, ShellViewModel vm)
    {
        this.firstRun = firstRun;
        this.vm = vm;
        InitializeComponent();

        folder = firstRun ? Suggest() : DataLocation.Current;
        if (firstRun)
        {
            CancelButton.Content = "Залишити як є";
            CancelButton.ToolTip = DataLocation.Default;
        }
        else
        {
            Heading.Text = "Перенести дані в іншу папку";
            Lead.Text = "Усе, що зараз лежить у папці даних, буде перенесено в нову. Старі файли видаляються лише після того, як усе скопійовано.";
            OkButton.Content = "Перенести";
        }
        ShowFolder();
        _ = DescribeOllamaAsync();
    }

    /// <summary>Не системний диск з найбільшим вільним місцем — якщо на ньому помітно просторіше, ніж на C:.</summary>
    static string Suggest()
    {
        string fallback = DataLocation.Default;
        try
        {
            string systemRoot = Path.GetPathRoot(Environment.SystemDirectory)!;
            long systemFree = DataLocation.FreeSpace(systemRoot);
            var best = DriveInfo.GetDrives()
                .Where(d => d.DriveType == DriveType.Fixed && d.IsReady &&
                            !d.Name.Equals(systemRoot, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(d => d.AvailableFreeSpace)
                .FirstOrDefault();
            if (best != null && best.AvailableFreeSpace > Math.Max(systemFree * 3 / 2, 40L << 30))
                return Path.Combine(best.RootDirectory.FullName, "Open Forge");
        }
        catch (IOException)
        {
            // Диск відпав під час перевірки — лишаємо папку за замовчуванням.
        }
        return fallback;
    }

    void ShowFolder()
    {
        PathText.Text = folder;
        PathText.ToolTip = folder;
        long free = DataLocation.FreeSpace(folder);
        SpaceText.Text = free < 0 ? "" : $"Вільно на диску: {DataLocation.FormatSize(free)}";
        string? error = DataLocation.Validate(folder);
        ErrorText.Text = error ?? "";
        ErrorText.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
        OkButton.IsEnabled = error == null && (firstRun || !SameFolder(folder, DataLocation.Current));
    }

    static bool SameFolder(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    async Task DescribeOllamaAsync()
    {
        var (foreign, size) = await Task.Run(DataLocation.ForeignModelsSize);
        if (foreign == null && DataLocation.OllamaUsesDataFolder) return;
        string from = foreign ?? DataLocation.OllamaModelsFolder;
        AdoptModels.Content = size > 0
            ? $"Перенести вже завантажені моделі Ollama ({DataLocation.FormatSize(size)}) у цю папку"
            : "Нові моделі Ollama зберігати в цій папці";
        AdoptModels.ToolTip = "Зараз вони в " + from;
        AdoptModels.Visibility = Visibility.Visible;
    }

    void OnPick(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "Папка для даних Open Forge" };
        try
        {
            string? parent = Path.GetDirectoryName(folder);
            if (parent != null && Directory.Exists(parent)) dialog.InitialDirectory = parent;
        }
        catch (ArgumentException) { }
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        folder = DataLocation.Resolve(dialog.FolderName);
        ShowFolder();
    }

    async void OnCancel(object sender, RoutedEventArgs e)
    {
        if (firstRun)
        {
            // «Залишити як є» — запам'ятати папку за замовчуванням, щоб більше не питати.
            await RunAsync(DataLocation.Default, adopt: false);
            return;
        }
        SheetHost.For(this)?.Close(false);
    }

    async void OnOk(object sender, RoutedEventArgs e) =>
        await RunAsync(folder, AdoptModels.Visibility == Visibility.Visible && AdoptModels.IsChecked == true);

    async Task RunAsync(string target, bool adopt)
    {
        SetBusy(true);
        // Сама Ollama теж може жити в папці даних — тоді її файли зайняті, поки вона працює.
        bool movesOllama = !firstRun && OllamaInstaller.InstalledInDataFolder;
        string oldOllamaDir = OllamaInstaller.DataDir;
        bool touchesModels = adopt || movesOllama || (!firstRun && DataLocation.OllamaUsesDataFolder);
        bool restart = touchesModels && vm.OllamaRunning;
        var progress = new Progress<MoveProgress>(p =>
        {
            Progress.Value = p.Percent;
            ProgressValue.Text = $"{DataLocation.FormatSize(p.Done)} з {DataLocation.FormatSize(p.Total)}";
            ProgressFile.Text = p.File;
        });

        try
        {
            if (restart) await vm.StopOllamaCommand.ExecuteAsync(null);
            if (movesOllama) await Task.Run(OllamaService.Stop);   // і значок у треї, навіть якщо сервер не відповідав
            await Task.Run(async () =>
            {
                if (firstRun)
                    await DataLocation.ChooseAsync(target, adopt, progress, CancellationToken.None);
                else
                {
                    await DataLocation.MoveAsync(target, progress, CancellationToken.None);
                    if (adopt) await DataLocation.AdoptOllamaModelsAsync(progress, CancellationToken.None);
                }
            });
            if (movesOllama) OllamaInstaller.RepointAfterMove(oldOllamaDir);
            SettingsStore.Save();   // налаштування в пам'яті — записуємо вже в нову папку
            vm.RefreshStorage();
            SheetHost.For(this)?.Close(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ErrorText.Text = "Не вдалося перенести: " + ex.Message + " Старі файли залишилися на місці.";
            ErrorText.Visibility = Visibility.Visible;
            SetBusy(false);
        }
        finally
        {
            if (restart) _ = vm.StartOllamaCommand.ExecuteAsync(null);
        }
    }

    void SetBusy(bool busy)
    {
        SheetHost.SetCanDismiss(this, !busy);
        ProgressPanel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        OkButton.IsEnabled = !busy;
        CancelButton.IsEnabled = !busy;
        ChangeButton.IsEnabled = !busy;
        AdoptModels.IsEnabled = !busy;
    }
}
