using System.Windows;
using System.Windows.Media;

namespace DDVT.Toolset;

internal static class DdvtPalette
{
    internal static Brush Get(string key) => (Brush)Application.Current.FindResource(key);
}