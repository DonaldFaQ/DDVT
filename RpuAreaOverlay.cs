using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using DDVT.Toolset.Core.Analysis;

namespace DDVT.Toolset;

/// <summary>Displays each RPU border with its own comparison color.</summary>
public sealed class RpuAreaOverlay : FrameworkElement
{
    private static Brush MatchBrush => DdvtPalette.Get("AreaMatchOverlay");
    private static Brush DifferenceBrush => DdvtPalette.Get("AreaMismatchOverlay");
    private double _width, _height;
    private ActiveArea? _video, _rpu;

    public void CopyAreasTo(RpuAreaOverlay target)
    {
        (target._width, target._height, target._video, target._rpu) = (_width, _height, _video, _rpu);
        target.InvalidateVisual();
    }

    public Action CaptureAreas()
    {
        var state = (_width, _height, _video, _rpu);
        return () =>
        {
            (_width, _height, _video, _rpu) = state;
            InvalidateVisual();
        };
    }

    public void SetAreas(string resolution, ActiveArea video, ActiveArea? rpu)
    {
        _video = video;
        _rpu = rpu;
        var match = Regex.Match(resolution ?? "", @"(\d+)\s*[×xX]\s*(\d+)");
        _width = match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var w) ? w : 0;
        _height = match.Success && double.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var h) ? h : 0;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_width <= 0 || _height <= 0 || ActualWidth <= 0 || ActualHeight <= 0 || _video is null) return;

        var target = _rpu ?? _video;
        double X(int value) => Math.Clamp(value / _width, 0, 1) * ActualWidth;
        double Y(int value) => Math.Clamp(value / _height, 0, 1) * ActualHeight;
        double top = Y(target.Top), bottom = Y(target.Bottom);
        double left = X(target.Left), right = X(target.Right);
        if (top + bottom > ActualHeight)
        {
            double factor = ActualHeight / (top + bottom);
            top *= factor;
            bottom *= factor;
        }
        if (left + right > ActualWidth)
        {
            double factor = ActualWidth / (left + right);
            left *= factor;
            right *= factor;
        }

        void Bar(double measured, double requested, Rect rect, Point edgeStart, Point edgeEnd)
        {
            if (requested <= 0 || rect.IsEmpty) return;
            bool matches = measured == requested;
            Brush fill = matches ? MatchBrush : DifferenceBrush;
            var edge = new Pen(DdvtPalette.Get(matches ? "SuccessText" : "WarningText"), 1.5);
            dc.DrawRectangle(fill, null, rect);
            dc.DrawLine(edge, edgeStart, edgeEnd);
        }
        // Horizontal bars own the corners. Side bars occupy only the remaining
        // center, so translucent fills never accumulate at the intersections.
        double middleHeight = Math.Max(0, ActualHeight - top - bottom);
        Bar(Y(_video.Top), Y(target.Top), new Rect(0, 0, ActualWidth, top),
            new Point(0, top), new Point(ActualWidth, top));
        Bar(Y(_video.Bottom), Y(target.Bottom), new Rect(0, ActualHeight - bottom, ActualWidth, bottom),
            new Point(0, ActualHeight - bottom), new Point(ActualWidth, ActualHeight - bottom));
        Bar(X(_video.Left), X(target.Left), new Rect(0, top, left, middleHeight),
            new Point(left, top), new Point(left, ActualHeight - bottom));
        Bar(X(_video.Right), X(target.Right), new Rect(ActualWidth - right, top, right, middleHeight),
            new Point(ActualWidth - right, top), new Point(ActualWidth - right, ActualHeight - bottom));
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        InvalidateVisual();
    }
}
