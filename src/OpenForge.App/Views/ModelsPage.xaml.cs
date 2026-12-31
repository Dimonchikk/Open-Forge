// Open Forge — сторінка каталогу: кількість колонок під ширину вікна, дії з картками, порівняння й додавання за назвою.
using System.Windows;
using System.Windows.Controls;
using OpenForge.App.Controls;
using OpenForge.App.Models;

namespace OpenForge.App.Views;

public partial class ModelsPage : UserControl
{

    public ModelsPage()
    {
        InitializeComponent();
        IsVisibleChanged += async (_, e) =>
        {
            if (e.NewValue is true && Vm is { } vm) await vm.RefreshInstalledAsync();
        };
    }

    ModelsViewModel? Vm => DataContext as ModelsViewModel;

    static ModelItem? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as ModelItem;

    void OnGet(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) Vm?.GetCommand.Execute(item);
    }

    void OnCancel(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item) Vm?.CancelDownloadCommand.Execute(item);
    }

    async void OnDelete(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is not { } item || Vm is not { } vm) return;
        bool ok = await ConfirmSheet.AskAsync(this, $"Видалити «{item.Name}»?",
            $"Модель зникне з диска й звільнить ≈ {item.Model.SizeGb:0.#} ГБ. Потім її можна завантажити знову.", "Видалити", destructive: true);
        if (ok) await vm.DeleteAsync(item);
    }

    void OnMore(object sender, RoutedEventArgs e)
    {
        if (MoreButton.ContextMenu is not { } menu) return;
        menu.PlacementTarget = MoreButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>Назад — туди, звідки відкрили каталог.</summary>
    void OnLeave(object sender, RoutedEventArgs e) => (Window.GetWindow(this)?.DataContext as Shell.ShellViewModel)?.LeaveCommand.Execute(null);

    async void OnFind(object sender, RoutedEventArgs e)
    {
        if (SheetHost.For(this) is not { } sheets || Window.GetWindow(this)?.DataContext is not Shell.ShellViewModel shell) return;
        if (await sheets.Show(new FindModelsSheet(shell), 680) is true && Vm is { } vm) await vm.RefreshInstalledAsync();
    }

    async void OnAdd(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm || SheetHost.For(this) is not { } sheets) return;
        if (await sheets.Show(new AddModelSheet(), 520) is string name && name.Length > 0)
            await vm.AddByNameAsync(name);
    }
}
