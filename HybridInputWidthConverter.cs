using System.Globalization;
using System.Windows.Data;

namespace DDVT.Toolset;

public sealed class HybridInputWidthConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var extraInset = parameter is string text &&
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var inset)
            ? inset : 0d;
        return value is double width && double.IsFinite(width)
            ? Math.Max(0, width - 5 - extraInset) : 0d;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
