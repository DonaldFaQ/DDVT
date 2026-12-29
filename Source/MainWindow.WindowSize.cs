using System.Windows;
using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private void SaveMainWindowSize()
    {
        if (!IsInitialized || AdaptiveWindowSizing.SkipMainSizeSave) return;
        Rect bounds = _mediaInfoViewState?.Bounds ?? RestoreBounds;
        if (bounds.IsEmpty || !double.IsFinite(bounds.Width) || !double.IsFinite(bounds.Height) ||
            bounds.Width < 100 || bounds.Height < 100) return;

        string? error = AppSettings.SaveModuleValues("Window", new Dictionary<string, object>
        {
            ["Width"] = bounds.Width,
            ["Height"] = bounds.Height
        });
        if (error is not null) System.Diagnostics.Debug.WriteLine(error);
    }
}