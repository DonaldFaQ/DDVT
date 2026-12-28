using System.Windows;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

public partial class MainWindow
{


    private void RefreshModulePrerequisites()
    {
        if (ModuleOptionsPanel is null) return;
        ModuleOptionsPanel.Visibility = _currentModule is "Home" or "Options" or "Logs" or "About"
            ? Visibility.Collapsed : Visibility.Visible;
    }
}