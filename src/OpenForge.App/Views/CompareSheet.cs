// Open Forge — аркуш порівняння 2–3 моделей поруч: шкали, розмір, цензура, уміння й опис.
// Найкраще значення в кожному рядку позначено зеленим. Кнопка «Отримати» під моделлю повертає її як результат.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenForge.App.Controls;
using OpenForge.App.Models;

namespace OpenForge.App.Views;

public sealed class CompareSheet : UserControl
{
    public CompareSheet(IReadOnlyList<ModelItem> models)
    {
        var root = new StackPanel();
        root.Children.Add(new TextBlock { Text = "Порівняння моделей", Style = (Style)FindResource("Text.Title"), Margin = new Thickness(0, 0, 0, 16) });

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        foreach (var _ in models) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        int row = 0;
        void AddRow(string label, Func<ModelItem, UIElement> cell, double gap = 14)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var caption = new TextBlock { Text = label, Style = (Style)FindResource("Text.Secondary"), FontSize = 12, Margin = new Thickness(0, 0, 12, gap) };
            Grid.SetRow(caption, row);
            grid.Children.Add(caption);
            for (int i = 0; i < models.Count; i++)
            {
                var element = cell(models[i]);
                if (element is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 16, gap);
                Grid.SetRow(element, row);
                Grid.SetColumn(element, i + 1);
                grid.Children.Add(element);
            }
            row++;
        }

        int bestPower = models.Max(m => m.Power), bestFit = models.Max(m => m.FitValue);
        double smallest = models.Min(m => m.Model.SizeGb);

        AddRow("", m => Header(m));
        // Зеленим — лише справжній лідер рядка (якщо всі рівні, нікого не виділяємо).
        bool powerDiffers = models.Any(m => m.Power != bestPower);
        bool fitDiffers = models.Any(m => m.FitValue != bestFit);
        bool sizeDiffers = models.Any(m => m.Model.SizeGb != smallest);
        AddRow("Потужність", m => Scale(m.Power, Tone.Accent, m.PowerLabel, powerDiffers && m.Power == bestPower));
        AddRow("Твій ПК", m => Scale(m.FitValue, m.FitTone, m.FitLabel, fitDiffers && m.FitValue == bestFit));
        AddRow("Розмір", m => Text($"{m.Model.SizeGb:0.#} ГБ (+≈1 ГБ під час роботи)", sizeDiffers && m.Model.SizeGb == smallest));
        AddRow("Цензура", m => Text(m.Model.Uncensored ? "Без цензури" : "Є вбудовані обмеження", false));
        AddRow("Уміє", m => Text(Skills(m), false));
        AddRow("Опис", m => Text(m.Description, false));
        AddRow("", m => Action(m), 0);

        root.Children.Add(grid);
        var close = new Button { Content = "Закрити", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        close.Click += (_, _) => SheetHost.For(this)?.Close(null);
        root.Children.Add(close);
        Content = root;
    }

    static string Skills(ModelItem m)
    {
        var list = new List<string> { m.PurposeText.ToLowerInvariant() };
        if (m.Model.Thinks) list.Add("міркує");
        if (m.Model.Vision) list.Add("бачить картинки");
        if (m.Model.Tools) list.Add("інструменти");
        if (m.Model.Coder && m.PurposeText != "Код") list.Add("код");
        if (m.Model.Moe) list.Add("MoE (швидша за розмір)");
        return string.Join(", ", list);
    }

    UIElement Header(ModelItem m)
    {
        var panel = new DockPanel();
        var tile = new ToneTile { Tone = m.Tone, Icon = m.Icon, Size = 32, Margin = new Thickness(0, 0, 10, 0) };
        DockPanel.SetDock(tile, Dock.Left);
        panel.Children.Add(tile);
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        names.Children.Add(new TextBlock { Text = m.Name, Style = (Style)FindResource("Text.Headline"), FontSize = 14, TextWrapping = TextWrapping.Wrap });
        names.Children.Add(new TextBlock { Text = m.Subtitle, Style = (Style)FindResource("Text.Caption") });
        panel.Children.Add(names);
        return panel;
    }

    UIElement Scale(int value, Tone tone, string label, bool best)
    {
        var panel = new StackPanel();
        var line = new DockPanel();
        var number = new TextBlock { Text = $"{value}/10", Style = (Style)FindResource("Text.Numeric"), FontSize = 12, Margin = new Thickness(8, 0, 0, 0) };
        if (best) number.Foreground = (Brush)FindResource("Brush.Success");
        DockPanel.SetDock(number, Dock.Right);
        line.Children.Add(number);
        line.Children.Add(new ScoreBar { Value = value, Tone = tone, VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(line);
        panel.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Text.Caption"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
        return panel;
    }

    UIElement Text(string text, bool best)
    {
        var block = new TextBlock { Text = text, Style = (Style)FindResource("Text.Body"), FontSize = 13, TextWrapping = TextWrapping.Wrap };
        if (best) block.Foreground = (Brush)FindResource("Brush.Success");
        return block;
    }

    UIElement Action(ModelItem m)
    {
        if (m.Installed) return new Pill { Tone = Tone.Success, Icon = "Check", Text = "Встановлено", HorizontalAlignment = HorizontalAlignment.Left };
        if (m.Downloading) return new Pill { Tone = Tone.Accent, Icon = "Download", Text = "Завантажується", HorizontalAlignment = HorizontalAlignment.Left };
        var get = new Button { Content = "ОТРИМАТИ", Style = (Style)FindResource("Button.Get"), HorizontalAlignment = HorizontalAlignment.Left };
        get.Click += (_, _) => SheetHost.For(this)?.Close(m);
        return get;
    }
}
