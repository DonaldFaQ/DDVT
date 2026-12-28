using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private void SetProportionalActiveArea(string resolution, DDVT.Toolset.Core.Analysis.ActiveArea area)
    {
        var match = Regex.Match(resolution ?? "", @"(\d+)\s*[×xX]\s*(\d+)");
        if (!match.Success ||
            !double.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out double width) ||
            !double.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out double height) ||
            width <= 0 || height <= 0)
        {
            ActiveAreaVisualBorder.Width = 90;
            ActiveAreaVisualBorder.Height = 51;
            ActiveAreaMonitorFrame.Width = 98;
            SetShadeProportions(0, 1, 0, 0, 1, 0);
            return;
        }

        const double previewHeight = 51;
        double previewWidth = previewHeight * width / height;
        ActiveAreaVisualBorder.Width = previewWidth;
        ActiveAreaVisualBorder.Height = previewHeight;
        ActiveAreaMonitorFrame.Width = previewWidth + 8;

        // Keep invalid or oversized metadata from producing negative grid sizes.
        double left = Math.Clamp((double)area.Left, 0, width);
        double right = Math.Clamp((double)area.Right, 0, width);
        double top = Math.Clamp((double)area.Top, 0, height);
        double bottom = Math.Clamp((double)area.Bottom, 0, height);
        if (left + right >= width) { left = 0; right = 0; }
        if (top + bottom >= height) { top = 0; bottom = 0; }
        SetShadeProportions(left, width - left - right, right, top, height - top - bottom, bottom);
    }

    private void SetShadeProportions(double left, double centerWidth, double right,
        double top, double centerHeight, double bottom)
    {
        var columns = ActiveAreaShadeGrid.ColumnDefinitions;
        columns[0].Width = new GridLength(left, GridUnitType.Star);
        columns[1].Width = new GridLength(centerWidth, GridUnitType.Star);
        columns[2].Width = new GridLength(right, GridUnitType.Star);
        var rows = ActiveAreaShadeGrid.RowDefinitions;
        rows[0].Height = new GridLength(top, GridUnitType.Star);
        rows[1].Height = new GridLength(centerHeight, GridUnitType.Star);
        rows[2].Height = new GridLength(bottom, GridUnitType.Star);
        ActiveAreaTopShade.Visibility = top > 0 ? Visibility.Visible : Visibility.Collapsed;
        ActiveAreaBottomShade.Visibility = bottom > 0 ? Visibility.Visible : Visibility.Collapsed;
        ActiveAreaLeftShade.Visibility = left > 0 ? Visibility.Visible : Visibility.Collapsed;
        ActiveAreaRightShade.Visibility = right > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
