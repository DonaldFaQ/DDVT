using System.Windows;
using System.Windows.Controls;
using static DDVT.Toolset.Core.Settings.LanguageCatalog;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private void InitializeStartButtonTooltips()
    {
        foreach (Button button in new[] { RunButton, HybridStart, StartInjectorButton })
        {
            ToolTipService.SetShowOnDisabled(button, true);
            void UpdateTooltip() => button.ToolTip = button.IsEnabled ? null : StartDisabledReason(button);
            button.IsEnabledChanged += (_, _) => UpdateTooltip();
            button.ToolTipOpening += (_, _) => UpdateTooltip();
            UpdateTooltip();
        }
    }

    private string StartDisabledReason(Button button)
    {
        if (_activeOperationCount > 0)
            return T("Wait for the current operation to finish.");
        if (button == HybridStart && HybridBatchMode && HybridHasDuplicateNames())
            return T("Pair names and output file names must be unique.");
        if (button == StartInjectorButton && !string.IsNullOrWhiteSpace(InputPath.Text) &&
            string.IsNullOrWhiteSpace(InjectorRpuPath.Text) && string.IsNullOrWhiteSpace(InjectorHdr10PlusPath.Text))
            return T("Select metadata");
        if (button == HybridStart && HybridBatchMode && !Directory.Exists(HybridOutput.Text.Trim()) &&
            HybridAssigned.Any())
            return T("Select output folder");
        return T("Check the required inputs, output location and selected options before starting.");
    }
}
