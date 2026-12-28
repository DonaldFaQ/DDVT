using DDVT.Toolset.Core.Settings;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private bool _sceneCutNoticeAcknowledged;
    private bool _sceneCutNoticeOpen;

    private bool ConfirmSceneCutNotice()
    {
        if (_sceneCutNoticeAcknowledged) return true;
        if (_sceneCutNoticeOpen) return false;
        if (bool.TryParse(AppSettings.LoadModule("SceneCuts")["HideExperimentalNotice"]?.ToString(), out bool hidden) && hidden)
            return true;

        _sceneCutNoticeOpen = true;
        try
        {
            string message = T("Scene-cut analysis is experimental. Verify the detected delay independently before applying it.")
                + Environment.NewLine + Environment.NewLine
                + T("Edited streams may contain seek errors that can affect the result. DDVT checks for such errors at the start and takes them into account where possible. A completely reliable result cannot be guaranteed.");
            var dialog = new ToolMessageWindow(message, T("Experimental scene-cut analysis"),
                ToolMessageKind.Warning, ToolMessageButtons.Ok, showDismissOption: true) { Owner = this };
            if (dialog.ShowDialog() != true) return false;
            _sceneCutNoticeAcknowledged = true;
            if (dialog.DismissPermanently &&
                AppSettings.SaveModuleValue("SceneCuts", "HideExperimentalNotice", true) is string error)
                OptionsError(error);
            return true;
        }
        finally { _sceneCutNoticeOpen = false; }
    }
}