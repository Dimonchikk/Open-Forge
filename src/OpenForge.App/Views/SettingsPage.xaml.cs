// Open Forge — сторінка «Налаштування». При кожному відкритті перераховує, скільки місця що займає.
using System.Windows;
using System.Windows.Controls;
using OpenForge.App.Controls;
using OpenForge.App.Shell;
using OpenForge.Core.Ollama;
using OpenForge.Core.Storage;

namespace OpenForge.App.Views;

public partial class SettingsPage : UserControl
{
    public SettingsPage()
    {
        InitializeComponent();
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true && DataContext is ShellViewModel vm) vm.RefreshStorage();
        };
    }

    ShellViewModel? Vm => DataContext as ShellViewModel;

    async void OnMove(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || SheetHost.For(this) is not { } sheets) return;
        await sheets.Show(new StorageSheet(firstRun: false, vm), 560);
    }

    async void OnUninstall(object sender, RoutedEventArgs e) => await UninstallSheet.ShowAsync(this);

    async void OnAdopt(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || sender is not Button button) return;
        button.IsEnabled = false;
        button.Content = "Переношу…";
        // Файли моделей зайняті, поки Ollama працює (зокрема значок у треї, запущений ще з Windows) — зупиняємо завжди.
        bool restart = vm.OllamaRunning || System.Diagnostics.Process.GetProcessesByName("ollama app").Length > 0;
        var progress = new Progress<MoveProgress>(p => button.Content = $"Переношу… {p.Percent:0} %");
        try
        {
            await vm.StopOllamaCommand.ExecuteAsync(null);
            await Task.Run(OllamaService.Stop);
            await Task.Run(() => DataLocation.AdoptOllamaModelsAsync(progress, CancellationToken.None));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            vm.Error = "Не вдалося перенести моделі: " + ex.Message;
        }
        finally
        {
            button.IsEnabled = true;
            // Підпис кнопки знову береться з налаштувань (під час перенесення ми писали в нього відсотки).
            button.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding(nameof(ShellViewModel.OllamaAdoptLabel)));
            if (restart) _ = vm.StartOllamaCommand.ExecuteAsync(null);
            vm.RefreshStorage();
        }
    }
}
