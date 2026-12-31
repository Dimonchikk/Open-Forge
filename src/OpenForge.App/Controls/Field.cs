// Open Forge — додаткові властивості для полів вводу: підказка в порожньому полі й іконка ліворуч.
// <TextBox c:Field.Placeholder="Пошук у чатах" c:Field.Icon="Search"/>
using System.Windows;
using System.Windows.Controls;

namespace OpenForge.App.Controls;

public static class Field
{
    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.RegisterAttached(
        "Placeholder", typeof(string), typeof(Field), new PropertyMetadata(""));

    public static string GetPlaceholder(DependencyObject o) => (string)o.GetValue(PlaceholderProperty);
    public static void SetPlaceholder(DependencyObject o, string v) => o.SetValue(PlaceholderProperty, v);

    public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached(
        "Icon", typeof(string), typeof(Field), new PropertyMetadata(""));

    public static string GetIcon(DependencyObject o) => (string)o.GetValue(IconProperty);
    public static void SetIcon(DependencyObject o, string v) => o.SetValue(IconProperty, v);

    /// <summary>Чи поле порожнє — для показу підказки. Оновлюється автоматично.</summary>
    public static readonly DependencyProperty IsEmptyProperty = DependencyProperty.RegisterAttached(
        "IsEmpty", typeof(bool), typeof(Field), new PropertyMetadata(true));

    public static bool GetIsEmpty(DependencyObject o) => (bool)o.GetValue(IsEmptyProperty);

    /// <summary>Підключається стилем TextBox: стежить за текстом і оновлює IsEmpty.</summary>
    public static readonly DependencyProperty TrackProperty = DependencyProperty.RegisterAttached(
        "Track", typeof(bool), typeof(Field), new PropertyMetadata(false, OnTrackChanged));

    public static bool GetTrack(DependencyObject o) => (bool)o.GetValue(TrackProperty);
    public static void SetTrack(DependencyObject o, bool v) => o.SetValue(TrackProperty, v);

    static void OnTrackChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBox box && e.NewValue is true)
        {
            box.TextChanged += (_, _) => box.SetValue(IsEmptyProperty, box.Text.Length == 0);
            box.SetValue(IsEmptyProperty, box.Text.Length == 0);
        }
        else if (d is PasswordBox pass && e.NewValue is true)
        {
            pass.PasswordChanged += (_, _) => pass.SetValue(IsEmptyProperty, pass.Password.Length == 0);
            pass.SetValue(IsEmptyProperty, pass.Password.Length == 0);
        }
    }
}
