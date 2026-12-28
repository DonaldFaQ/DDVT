using System.Globalization;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>English labels for exported plots, independent of the UI language.</summary>
internal static class PlotText
{
    internal static string Format(string text, params object?[] values) =>
        string.Format(CultureInfo.InvariantCulture, text, values);
}