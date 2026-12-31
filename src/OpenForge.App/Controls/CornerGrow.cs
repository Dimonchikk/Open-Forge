// Open Forge — збільшує заокруглення на 3 px: рамка фокуса навколо кнопки має повторювати її форму.
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace OpenForge.App.Controls;

public sealed class CornerGrow : IValueConverter
{
    public static readonly CornerGrow Instance = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        double by = parameter is string s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 3;
        return value is CornerRadius r
            ? new CornerRadius(r.TopLeft + by, r.TopRight + by, r.BottomRight + by, r.BottomLeft + by)
            : new CornerRadius(by);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
