using System.Windows;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private ToolConsoleWindow? _toolConsoleWindow;

    private void UpdateToolConsoleVisibility()
    {
        ToolConsoleButton.Visibility = ProcessingSettings.DebugLogging ? Visibility.Visible : Visibility.Collapsed;
        ToolConsoleButton.ToolTip = T("Open live tool output");
        UpdateProcessStageWidth();
        if (!ProcessingSettings.DebugLogging)
        {
            _toolConsoleWindow?.Close();
            ToolConsoleLog.Clear();
        }
    }

    private void ToolConsole_Click(object sender, RoutedEventArgs e)
    {
        if (!ProcessingSettings.DebugLogging) return;
        if (_toolConsoleWindow is not null)
        {
            if (_toolConsoleWindow.WindowState == WindowState.Minimized) _toolConsoleWindow.WindowState = WindowState.Normal;
            _toolConsoleWindow.Activate();
            return;
        }
        var window = new ToolConsoleWindow { Owner = this };
        _toolConsoleWindow = window;
        window.Closed += (_, _) => { if (_toolConsoleWindow == window) _toolConsoleWindow = null; };
        window.Show();
    }
}
