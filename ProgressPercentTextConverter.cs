using System.Globalization;
using System.Windows.Data;

namespace DDVT.Toolset;

public sealed class ProgressPercentTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        string text = value as string ?? "";
        bool percent = text.TrimEnd().EndsWith("%", StringComparison.Ordinal);
        return (string)parameter == "Suffix" ? (percent ? " · " + text.Trim() : "") : (percent ? "" : text);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}