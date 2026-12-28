using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset;

internal static class TextShadowSettings
{
    internal static void Apply(int? selected = null)
    {
        int level = selected ?? ColorThemes.GetTextShadow(AppSettings.LoadModule("Options")["ColorTheme"]?.ToString());
        Application.Current.Resources["DdvtTextShadowEnabled"] = level > 0;
        if (level <= 0) return;
        var accent = Application.Current.TryFindResource("AccentColor") is Color color ? color : Colors.Black;
        var effect = level switch
        {
            0 => new DropShadowEffect { Opacity = 0 },
            2 => new DropShadowEffect { Color = Colors.Black, Direction = 315, ShadowDepth = 4, BlurRadius = 6, Opacity = .95 },
            3 => new DropShadowEffect { Color = accent, Direction = 315, ShadowDepth = 0, BlurRadius = 8, Opacity = .85 },
            _ => new DropShadowEffect { Color = Colors.Black, Direction = 315, ShadowDepth = 2, BlurRadius = 3, Opacity = .85 }
        };
        effect.RenderingBias = RenderingBias.Quality;
        effect.Freeze();
        Application.Current.Resources["DdvtTextShadow"] = effect;
    }
}