namespace DDVT.Toolset;

public partial class MainWindow
{
    private static string StatusBadgeErrorText() => T("Error");
    private static bool IsStatusBadgeWarning(string message) =>
        string.Equals(message.Trim().TrimStart('⚠', '●', ' ').TrimStart(), T("Injector failed."), StringComparison.Ordinal);

    private static bool IsStatusBadgeInfo(string message)
    {
        string clean = message.Trim().TrimStart('●', ' ').TrimStart();
        return StatusBadgeInfoMessages().Any(text => string.Equals(text, clean, StringComparison.Ordinal))
            || clean.StartsWith(T("Analyzing video scene cuts …") + " · ", StringComparison.Ordinal);
    }

    private static IEnumerable<string> StatusBadgeInfoMessages()
    {
        yield return T("Check input or output");
        yield return T("Check the file path");
        yield return T("Select metadata");
        yield return T("Ready to remove metadata");
        yield return T("Ready to extract");
        yield return T("Choose or drop a file or folder");
        yield return T("One file saved");
        yield return T("Folder processing complete");
        yield return T("Reading folder …");
        yield return T("Injector running …");
        yield return T("Cancelled");
        yield return T("Counting RAW frames and determining duration …");
        yield return T("Counting video frames...");
        yield return T("Analyzing Scene cuts …");
        yield return T("Analyzing video scene cuts …");
        yield return T("Exporting scene cuts …");
        yield return T("Extracting RPU scene cuts …");
        yield return T("Reading RPU scene cuts …");
        yield return T("Analyzing donor video scene cuts …");
        yield return T("Preparing Active Area preview …");
        yield return T("Analyzing HDR10+ JSON …");
        yield return T("Analyzing HDR10+ scenes …");
        yield return T("Extracting RPU …");
        yield return T("Extracting video layers …");
        yield return T("Extracting video …");
        yield return T("Extracting timestamps …");
        yield return T("Extracting chapters …");
        yield return T("Reading container tracks …");
        yield return T("Converting Dolby Vision …");
        yield return T("Editing RPU …");
        yield return T("Exporting RPU metadata …");
        yield return T("Plotting Dolby Vision …");
        yield return T("Injecting Dolby Vision …");
        yield return T("Injecting HDR10+ …");
        yield return T("Removing Dolby Vision …");
        yield return T("Removing HDR10+ …");
        yield return T("Removing HDR10+ and Dolby Vision …");
        yield return T("Processing video …");
        yield return T("Muxing output …");
    }

    private void ApplyStatusBadgeInfoStyle(string message)
    {
        if (IsStatusBadgeWarning(message))
        {
            ReadyBadge.Text = "⚠ " + T("Injector failed.");
            ReadyBadge.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "WarningText");
            ReadyBadgeBorder.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "WarningBackground");
            ReadyBadgeBorder.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "WarningBorder");
            return;
        }
        if (!IsStatusBadgeInfo(message)) return;
        ReadyBadge.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "SuccessText");
        ReadyBadgeBorder.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "SuccessBackground");
        ReadyBadgeBorder.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, "SuccessBorder");
    }
}
