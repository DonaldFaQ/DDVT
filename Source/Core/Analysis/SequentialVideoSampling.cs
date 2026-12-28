using System.Globalization;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>VC-1 transport streams may decode incorrectly after an input seek.</summary>
internal static class SequentialVideoSampling
{
    internal static bool IsVc1(string? codec) => codec is not null &&
        (codec.Contains("VC-1", StringComparison.OrdinalIgnoreCase) ||
         codec.Contains("VC1", StringComparison.OrdinalIgnoreCase) ||
         codec.Contains("WMV3", StringComparison.OrdinalIgnoreCase));

    internal static string SelectTimes(IEnumerable<double> times)
    {
        var terms = times.OrderBy(t => t).Select(t =>
        {
            string value = Math.Max(0, t).ToString("0.######", CultureInfo.InvariantCulture);
            return $"gte(t,{value})*(isnan(prev_selected_t)+lt(prev_selected_t,{value}))";
        });
        return "setpts=PTS-STARTPTS,select='" + string.Join("+", terms) + "'";
    }
}
