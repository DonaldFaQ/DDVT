using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private static bool _hybridBatchNoticeShown;
    private bool _hybridBatchNoticeOpen;
    private (string Source, string Metadata) _hybridNoticeFolders;

    private void ResetHybridBatchNoticeTracking() => _hybridNoticeFolders = default;

    private void CheckHybridBatchNotice(bool newSelection = false)
    {
        if (!IsInitialized || _currentModule != "Hybrid" || _hybridBatchNoticeOpen || _hybridBatchNoticeShown) return;
        string source = InputPath.Text.Trim().Trim('"');
        string metadata = HybridSource.Text.Trim().Trim('"');
        var folders = (Source: Directory.Exists(source) ? source : "", Metadata: Directory.Exists(metadata) ? metadata : "");
        var previous = _hybridNoticeFolders;
        _hybridNoticeFolders = folders;
        if (folders.Source.Length == 0 && folders.Metadata.Length == 0) return;
        if (!newSelection && folders == previous) return;
        if (bool.TryParse(AppSettings.LoadModule("Hybrid")["HideBatchNotice"]?.ToString(), out bool hidden) && hidden) return;
        _hybridBatchNoticeShown = true;
        _hybridBatchNoticeOpen = true;
        try
        {
            string message = T("In batch mode, all Hybrid options are available for selection, regardless of whether they apply to every video pair.")
                + Environment.NewLine + Environment.NewLine
                + T("Before processing, DDVT checks the selected options for each pair. If any selected option cannot be executed, the pair is skipped.")
                + Environment.NewLine + Environment.NewLine
                + T("Adjustments and skipped pairs are recorded in the Hybrid log.");
            var dialog = new ToolMessageWindow(message, T("Hybrid batch processing"), ToolMessageKind.Information,
                ToolMessageButtons.Ok, showDismissOption: true) { Owner = this };
            if (dialog.ShowDialog() == true && dialog.DismissPermanently)
            {
                string? error = AppSettings.SaveModuleValue("Hybrid", "HideBatchNotice", true);
                if (error is not null) OptionsError(error);
            }
        }
        finally { _hybridBatchNoticeOpen = false; }
    }
}