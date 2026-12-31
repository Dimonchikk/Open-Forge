// Open Forge — палітра команд. Пошук без урахування регістру по назві, групі й ключових словах.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using OpenForge.App.Controls;

namespace OpenForge.App.Views;

/// <summary>Одна команда палітри.</summary>
public sealed record PaletteCommand(string Title, string Group, string Icon, Tone Tone, string Shortcut, string Keywords, Action Run);

public partial class CommandPalette : UserControl
{
    readonly IReadOnlyList<PaletteCommand> all;

    public CommandPalette(IReadOnlyList<PaletteCommand> commands)
    {
        all = commands;
        InitializeComponent();
        Filter("");
        Loaded += (_, _) => Query.Focus();
    }

    void OnQueryChanged(object sender, TextChangedEventArgs e) => Filter(Query.Text);

    void Filter(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = all.Where(c => words.All(w =>
            c.Title.Contains(w, StringComparison.CurrentCultureIgnoreCase) ||
            c.Group.Contains(w, StringComparison.CurrentCultureIgnoreCase) ||
            c.Keywords.Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
        Results.ItemsSource = found;
        Results.SelectedIndex = found.Count > 0 ? 0 : -1;
        Nothing.Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void OnQueryKey(object sender, KeyEventArgs e)
    {
        int count = Results.Items.Count;
        switch (e.Key)
        {
            case Key.Down when count > 0:
                Results.SelectedIndex = (Results.SelectedIndex + 1) % count;
                Results.ScrollIntoView(Results.SelectedItem);
                e.Handled = true;
                break;
            case Key.Up when count > 0:
                Results.SelectedIndex = (Results.SelectedIndex - 1 + count) % count;
                Results.ScrollIntoView(Results.SelectedItem);
                e.Handled = true;
                break;
            case Key.Enter:
                RunSelected();
                e.Handled = true;
                break;
        }
    }

    void OnResultClick(object sender, MouseButtonEventArgs e) => RunSelected();

    void RunSelected()
    {
        if (Results.SelectedItem is not PaletteCommand command) return;
        SheetHost.For(this)?.Close(command);
    }
}
