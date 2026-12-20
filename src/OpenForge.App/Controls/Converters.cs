// Open Forge — дрібні конвертери для прив'язок у XAML.
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace OpenForge.App.Controls;

/// <summary>true → Collapsed, false → Visible (протилежність BooleanToVisibilityConverter).</summary>
public sealed class InvertVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Visibility v && v != Visibility.Visible;
}

/// <summary>Порожній рядок або null → Collapsed.</summary>
public sealed class TextVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.IsNullOrEmpty(value as string) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>null → Collapsed, інакше Visible. Invert=True — навпаки (показати, коли значення немає).</summary>
public sealed class NullVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        (value != null) ^ Invert ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}


/// <summary>Повний шлях → лише назва файлу.</summary>
public sealed class FileNameConverter : IValueConverter
{
    public static readonly FileNameConverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string s ? System.IO.Path.GetFileName(s) : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// Опис моделі для меню вибору в чаті: параметр «detail» — «Код · Бачить картинки · сила 8/10»,
/// «tone» — колір крапки «чи потягне ПК» (Success / Warning / Danger / Neutral).
/// </summary>
public sealed class ModelInfoConverter : IValueConverter
{
    public static readonly ModelInfoConverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var m = value is string name ? global::OpenForge.Core.Catalog.ModelCatalog.Find(name) : null;
        if (parameter as string == "tone")
        {
            if (m == null || global::OpenForge.Core.Hardware.HardwareInfo.SpecsIfReady is not { } s) return Tone.Neutral;
            int score = m.FitFor(s.VramGb, s.RamGb).Score;
            return score >= 8 ? Tone.Success : score >= 5 ? Tone.Warning : Tone.Danger;
        }
        if (m == null) return "Встановлена вручну";
        var parts = new List<string>();
        if (m.Uncensored) parts.Add("Без цензури");
        if (m.Coder) parts.Add("Код");
        if (m.Vision) parts.Add("Бачить картинки");
        if (m.Thinks) parts.Add("Міркує");
        parts.Add($"сила {m.Power}/10");
        return string.Join(" · ", parts);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Повний шлях → лише ім'я файлу (для списків файлів).</summary>
public sealed class FileNameConverter : IValueConverter
{
    public static readonly FileNameConverter Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string path ? System.IO.Path.GetFileName(path) : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
