using System.Windows;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private void StatusFooter_OverflowChanged(object? sender, bool overflow)
    {
        string message = T("⚠ Status information exceeds the available space.");
        StatusOverflowNotice.Text = "⚠ " + message.TrimStart(' ', '⚠', (char)0xFE0F);
        StatusOverflowNotice.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
    }
}