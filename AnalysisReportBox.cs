using System.Windows.Controls;
using System.Windows.Input;

namespace DDVT.Toolset;

// Plain text keeps each MediaInfo field on one line. Scroll horizontally
// when the available viewport is narrower than the report.
public sealed class AnalysisReportBox : TextBox
{
    public AnalysisReportBox()
    {
        TextWrapping = System.Windows.TextWrapping.NoWrap;
        AcceptsReturn = true;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;

        var menu = new ContextMenu();
        var copy = new MenuItem { Command = ApplicationCommands.Copy, CommandTarget = this };
        var selectAll = new MenuItem { Command = ApplicationCommands.SelectAll, CommandTarget = this };
        menu.Items.Add(copy);
        menu.Items.Add(selectAll);
        menu.Opened += (_, _) =>
        {
            copy.Header = T("Copy");
            selectAll.Header = T("Select all");
        };
        ContextMenu = menu;
    }
}