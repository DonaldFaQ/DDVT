using System.Windows;
using System.Windows.Controls;

namespace DDVT.Toolset;

/// <summary>Progress visibility is controlled by the owning operation.</summary>
public sealed class StatusProgressBar : ProgressBar
{
    static StatusProgressBar()
    {
        VisibilityProperty.OverrideMetadata(typeof(StatusProgressBar),
            new FrameworkPropertyMetadata(Visibility.Collapsed));
    }
}