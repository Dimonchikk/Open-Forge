// Open Forge — демовікно дизайн-системи: перемикач теми, зразки кольорів, сітка іконок, меню й аркуш.
using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OpenForge.App.Controls;
using IconView = OpenForge.App.Controls.Icon;
using OpenForge.App.Shell;
using OpenForge.App.Theme;
using OpenForge.Core.Storage;

namespace OpenForge.App.Views;

public partial class DesignGallery : AppWindow
{
    static readonly string[] SwatchNames =
    {
        "Accent", "Success", "Danger", "Warning", "Purple", "Teal",
        "WindowBg", "CardBg", "TextPrimary", "TextSecondary", "Separator", "Sidebar",
    };

    public DesignGallery()
    {
        InitializeComponent();
        ThemePicker.SelectedIndex = (int)SettingsStore.Current.Theme;
        BuildSwatches();
        BuildIcons();
        ShowFontCheck();
    }

    void OnThemePicked(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        ThemeService.SetMode((ThemeMode)ThemePicker.SelectedIndex);
    }

    void BuildSwatches()
    {
        foreach (var name in SwatchNames)
        {
            var chip = new Border
            {
                Width = 120, Height = 64, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1),
            };
            chip.SetResourceReference(Border.BackgroundProperty, "Brush." + name);
            chip.SetResourceReference(Border.BorderBrushProperty, "Brush.CardStroke");
            var label = new TextBlock { Text = name, Margin = new Thickness(2, 6, 0, 0) };
            label.SetResourceReference(StyleProperty, "Text.Caption");
            var panel = new StackPanel { Margin = new Thickness(0, 0, 12, 12) };
            panel.Children.Add(chip);
            panel.Children.Add(label);
            Swatches.Children.Add(panel);
        }
    }

    void BuildIcons()
    {
        // Беремо всі іконки зі словника Icons.xaml — заодно перевіряємо, що кожна геометрія коректна.
        var icons = Application.Current.Resources.MergedDictionaries
            .SelectMany(d => d.Keys.Cast<object>().Select(k => k as string))
            .Where(k => k != null && k.StartsWith("Icon.", StringComparison.Ordinal))
            .Select(k => k!["Icon.".Length..])
            .OrderBy(k => k, StringComparer.Ordinal);
        foreach (var kind in icons)
        {
            var icon = new IconView { Kind = kind, Size = 20, HorizontalAlignment = HorizontalAlignment.Center };
            icon.SetResourceReference(IconView.ForegroundProperty, "Brush.TextPrimary");
            var label = new TextBlock { Text = kind, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 6, 0, 0) };
            label.SetResourceReference(StyleProperty, "Text.Caption");
            var cell = new StackPanel { Width = 96, Margin = new Thickness(0, 0, 4, 16) };
            cell.Children.Add(icon);
            cell.Children.Add(label);
            cell.ToolTip = "Icon." + kind;
            IconGrid.Children.Add(cell);
        }
    }

    // Показує, яким шрифтом насправді малюється текст (перевірка, що Inter вбудовано й підхопився).
    void ShowFontCheck()
    {
        var family = (FontFamily)FindResource("Font.Sans");
        var typeface = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        string used = typeface.TryGetGlyphTypeface(out var glyphs)
            ? glyphs.FamilyNames.Values.Cast<string>().FirstOrDefault() ?? "?"
            : "запасний системний шрифт";
        FontCheck.Text = "Шрифт інтерфейсу: " + used;
    }

    void OnShowMenu(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }

    async void OnShowSheet(object sender, RoutedEventArgs e)
    {
        var name = new TextBox { Margin = new Thickness(0, 16, 0, 0) };
        Field.SetPlaceholder(name, "Наприклад, «Переклад листів»");
        var cancel = new Button { Content = "Скасувати", Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        var save = new Button { Content = "Зберегти", IsDefault = true };
        save.SetResourceReference(StyleProperty, "Button.Primary");

        var title = new TextBlock { Text = "Новий шаблон промту" };
        title.SetResourceReference(StyleProperty, "Text.Title");
        var hint = new TextBlock { Text = "Шаблон з'явиться в полі вводу, коли напишеш «/». Змінні — у фігурних дужках: {мова}, {текст}.", Margin = new Thickness(0, 6, 0, 0) };
        hint.SetResourceReference(StyleProperty, "Text.Secondary");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 24, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        var view = new StackPanel();
        view.Children.Add(title);
        view.Children.Add(hint);
        view.Children.Add(name);
        view.Children.Add(buttons);

        cancel.Click += (_, _) => Sheets.Close();
        save.Click += (_, _) => Sheets.Close(name.Text);
        var result = await Sheets.Show(view, 460);
        SheetResult.Text = result is string s && s.Length > 0 ? "Збережено: " + s : "Скасовано";
    }
}
