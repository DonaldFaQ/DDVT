using System.Windows;
using System.Windows.Input;

namespace DDVT.Toolset;

public static class DdvtInfoCursor
{
    public static Cursor Instance => Cursors.Help;
    private static readonly Lazy<Cursor> InfoArrow = new(() =>
    {
        using var stream = System.Windows.Application.GetResourceStream(
            new Uri("pack://application:,,,/Assets/InfoYellow.cur"))!.Stream;
        return new Cursor(stream);
    });
    public static Cursor Info => InfoArrow.Value;
}
