// Open Forge — аркуш «Додати модель за назвою»: будь-яка модель з ollama.com або посилання Hugging Face.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OpenForge.App.Controls;
using OpenForge.App.Models;

namespace OpenForge.App.Views;

public sealed class AddModelSheet : UserControl
{
    readonly TextBox input = new();
    readonly TextBlock preview = new();
    readonly Button ok = new() { Content = "Отримати", IsDefault = true, IsEnabled = false };

    public AddModelSheet()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "Додати модель за назвою", Style = (Style)FindResource("Text.Title") });
        panel.Children.Add(new TextBlock
        {
            Text = "Встав назву з ollama.com або посилання на модель GGUF з Hugging Face. Можна просто скопіювати команду «ollama pull …».",
            Style = (Style)FindResource("Text.Secondary"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 14),
        });

        Field.SetPlaceholder(input, "Наприклад: qwen3:8b або hf.co/bartowski/…-GGUF:Q4_K_M");
        input.TextChanged += (_, _) => Update();
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && ok.IsEnabled) Submit();
        };
        panel.Children.Add(input);

        preview.Style = (Style)FindResource("Text.Caption");
        preview.Margin = new Thickness(2, 6, 0, 0);
        panel.Children.Add(preview);

        var examples = new TextBlock
        {
            Style = (Style)FindResource("Text.Caption"),
            Foreground = (System.Windows.Media.Brush)FindResource("Brush.TextTertiary"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(2, 12, 0, 0),
            Text = "Для Hugging Face потрібен репозиторій з файлами .gguf. Варіант стиснення пишеться після двокрапки (Q4_K_M — звичайний вибір). " +
                   "Шкали для такої моделі програма оцінить за її розміром після завантаження.",
        };
        panel.Children.Add(examples);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        var cancel = new Button { Content = "Скасувати", Margin = new Thickness(0, 0, 8, 0) };
        cancel.Click += (_, _) => SheetHost.For(this)?.Close(null);
        ok.Style = (Style)FindResource("Button.Primary");
        ok.Click += (_, _) => Submit();
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);
        panel.Children.Add(buttons);
        Content = panel;
        Update();
    }

    void Update()
    {
        string name = ModelsViewModel.NormalizeName(input.Text);
        bool valid = name.Length >= 2 && !name.Contains(' ') && !name.Contains('\\');
        ok.IsEnabled = valid;
        preview.Text = !valid ? "" : name.StartsWith("hf.co/", StringComparison.OrdinalIgnoreCase)
            ? $"Завантажу з Hugging Face: {name}"
            : $"Завантажу з Ollama: {name}";
    }

    void Submit() => SheetHost.For(this)?.Close(ModelsViewModel.NormalizeName(input.Text));
}
