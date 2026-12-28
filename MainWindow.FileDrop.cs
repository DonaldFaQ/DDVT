using System.Windows;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private void FileInput_PreviewDrop(object sender, DragEventArgs e)
    {
        if (_sourceChangesLocked) { e.Handled = true; return; }
        try
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            bool repeatedHybridInput = _currentModule == "Hybrid" && HybridBatchMode &&
                e.Data.GetData(DataFormats.FileDrop) is string[] dropped && dropped.Length > 0 &&
                (sender == InputPath && string.Equals(InputPath.Text.Trim(), dropped[0], StringComparison.OrdinalIgnoreCase) ||
                 sender == HybridSource && string.Equals(HybridSource.Text.Trim(), dropped[0], StringComparison.OrdinalIgnoreCase));
            if (sender == HomeSourcePath || sender == InputPath) Input_Drop(sender, e);
            else if (sender == GenSceneFrame) DropGeneratorScenes(sender, e);
            else if (sender == HybridSource) HybridDrop(sender, e);
            else if (sender == InjectorRpuPath) InjectorRpu_Drop(sender, e);
            else if (sender == InjectorHdr10PlusPath) InjectorHdr_Drop(sender, e);
            else if (sender == InjectorCustomJson) InjectorCustomJson_Drop(sender, e);
            if (repeatedHybridInput)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_currentModule == "Hybrid" && HybridTwoFolders)
                        _ = OpenHybridPairingAsync(reopen: true);
                }));
        }
        finally
        {
            // Prevent the TextBox from inserting the dropped file as plain text.
            e.Handled = true;
        }
    }
}
