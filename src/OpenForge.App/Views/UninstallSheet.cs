// Open Forge — аркуш «Видалити Open Forge»: що саме видалити (програму й дані, моделі, Ollama) з розмірами,
// попередження, що це назавжди, і червона кнопка. Після згоди програма закривається, а решту робить скрипт.
using System.Windows;
using System.Windows.Controls;
using OpenForge.App.Controls;
using OpenForge.Core.Storage;

namespace OpenForge.App.Views;

public static class UninstallSheet
{
    public static async Task ShowAsync(FrameworkElement owner)
    {
        if (SheetHost.For(owner) is not { } sheets) return;

        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "Видалити Open Forge", Style = (Style)owner.FindResource("Text.Title") });
        panel.Children.Add(new TextBlock
        {
            Text = "Обери, що прибрати з цього ПК. Видалене не повернеться — збережи потрібні чати заздалегідь.",
            Style = (Style)owner.FindResource("Text.Secondary"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 16),
        });

        var counting = new TextBlock { Text = "Рахую, скільки що займає…", Style = (Style)owner.FindResource("Text.Secondary") };
        panel.Children.Add(counting);

        var app = new ToggleSwitch { Content = "Програма й усі її дані", IsChecked = true, Margin = new Thickness(0, 4, 0, 12) };
        var models = new ToggleSwitch { Content = "Усі моделі", IsChecked = true, Margin = new Thickness(0, 0, 0, 12) };
        var ollama = new ToggleSwitch { Content = "Ollama", IsChecked = true, Margin = new Thickness(0, 0, 0, 12) };
        var options = new StackPanel { Visibility = Visibility.Collapsed };
        options.Children.Add(app);
        options.Children.Add(models);
        options.Children.Add(ollama);
        panel.Children.Add(options);

        var error = new TextBlock
        {
            Style = (Style)owner.FindResource("Text.Secondary"),
            Foreground = (System.Windows.Media.Brush)owner.FindResource("Brush.Danger"),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 12),
        };
        panel.Children.Add(error);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        var cancel = new Button { Content = "Скасувати", Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        var ok = new Button { Content = "Видалити", Style = (Style)owner.FindResource("Button.Destructive"), IsEnabled = false };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);

        UninstallPlan? plan = null;
        void Update()
        {
            bool any = app.IsChecked == true || models.IsChecked == true || ollama.IsChecked == true;
            ok.IsEnabled = plan != null && any;
            ok.Content = app.IsChecked == true && models.IsChecked == true && ollama.IsChecked == true ? "Видалити все" : "Видалити";
        }
        foreach (var t in new[] { app, models, ollama })
        {
            t.Checked += (_, _) => Update();
            t.Unchecked += (_, _) => Update();
        }

        cancel.Click += (_, _) => sheets.Close(false);
        ok.Click += (_, _) =>
        {
            if (plan == null) return;
            if (app.IsChecked == true) Services.Notifier.Uninstall();
            string? fail = Uninstaller.Start(plan, app.IsChecked == true, models.IsChecked == true, ollama.IsChecked == true);
            if (fail != null)
            {
                error.Text = "Не вдалося почати видалення: " + fail;
                error.Visibility = Visibility.Visible;
                return;
            }
            // Скрипт чекає, поки програма закриється, — закриваємо одразу.
            sheets.Close(true);
            Application.Current.Shutdown();
        };

        var shown = sheets.Show(panel, 480);

        plan = await Task.Run(Uninstaller.Plan);
        app.Description = $"{DataLocation.FormatSize(plan.AppBytes)} · чати, налаштування, навички, знання, промти, ярлики й сама програма";
        models.Description = plan.ModelFolders.Count == 0
            ? "Завантажених моделей не знайдено"
            : $"{DataLocation.FormatSize(plan.ModelBytes)} · " + string.Join(", ", plan.ModelFolders);
        ollama.Description = plan.OllamaFolders.Count == 0
            ? "Ollama не знайдено"
            : $"{DataLocation.FormatSize(plan.OllamaBytes)} · програма Ollama, її налаштування й журнали";
        if (plan.ModelFolders.Count == 0) models.IsChecked = false;
        if (plan.OllamaFolders.Count == 0) ollama.IsChecked = false;
        counting.Visibility = Visibility.Collapsed;
        options.Visibility = Visibility.Visible;
        Update();

        await shown;
    }
}
