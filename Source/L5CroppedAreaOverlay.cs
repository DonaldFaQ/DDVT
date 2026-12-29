using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace DDVT.Toolset;

/// <summary>Marks letterbox/pillarbox space added by the preview renderer.</summary>
internal sealed class L5CroppedAreaOverlay : FrameworkElement
{
    internal static readonly DependencyProperty ImageSourceProperty = DependencyProperty.Register(
        nameof(ImageSource), typeof(ImageSource), typeof(L5CroppedAreaOverlay),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    internal ImageSource? ImageSource
    {
        get => (ImageSource?)GetValue(ImageSourceProperty);
        set => SetValue(ImageSourceProperty, value);
    }

    internal static readonly DependencyProperty VideoAspectProperty = DependencyProperty.Register(
        nameof(VideoAspect), typeof(double), typeof(L5CroppedAreaOverlay),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    internal double VideoAspect
    {
        get => (double)GetValue(VideoAspectProperty);
        set => SetValue(VideoAspectProperty, value);
    }
    private static readonly Brush Hatch = CreateHatch();
    private static Brush CreateHatch()
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(34, 40, 49)), null, new Rect(0, 0, 9, 9));
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(66, 75, 87)), 1.5);
            dc.DrawLine(pen, new Point(-1, 1), new Point(1, -1));
            dc.DrawLine(pen, new Point(0, 9), new Point(9, 0));
            dc.DrawLine(pen, new Point(8, 10), new Point(10, 8));
        }
        var brush = new DrawingBrush(drawing)
        {
            TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 9, 9),
            ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None
        };
        brush.Freeze();
        return brush;
    }

    internal L5CroppedAreaOverlay() { IsHitTestVisible = false; }

    protected override void OnRender(DrawingContext dc) =>
        DrawMargins(dc, new Rect(RenderSize), ImageSource, VisualTreeHelper.GetDpi(this).PixelsPerDip, VideoAspect);

    internal static void DrawMargins(DrawingContext dc, Rect bounds, ImageSource? image, double pixelsPerDip, double videoAspect = 0)
    {
        if (image is null || ReferenceEquals(image, ActiveAreaPreviewService.FallbackImage) ||
            bounds.Width <= 0 || bounds.Height <= 0) return;
        double aspect = videoAspect > 0 ? videoAspect : L5EditSurface.ImageAspect(image, 0);
        if (!double.IsFinite(aspect) || aspect <= 0) return;
        // A 16:9 source has no generated crop bands. Any spare space here
        // comes from the current window layout and must not be labelled.
        if (Math.Abs(aspect - L5PictureFrame.ScreenAspect) < 0.001) return;
        Rect imageRect = L5PictureFrame.Fit(bounds, aspect);
        double w = imageRect.Width, h = imageRect.Height;
        double x = imageRect.X, y = imageRect.Y;
        void DrawBand(Rect band, bool vertical)
        {
            if (band.Width < 1 || band.Height < 1) return;
            dc.DrawRectangle(Hatch, null, band);
            var text = new FormattedText(T("Cropped area"), CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, new Typeface("Segoe UI"), 10,
                new SolidColorBrush(Color.FromRgb(193, 200, 209)), pixelsPerDip);
            if ((vertical ? band.Width : band.Height) < text.Height + 3 ||
                (vertical ? band.Height : band.Width) < text.Width + 6) return;
            dc.PushClip(new RectangleGeometry(band));
            dc.PushTransform(new TranslateTransform(band.X + band.Width / 2, band.Y + band.Height / 2));
            if (vertical) dc.PushTransform(new RotateTransform(-90));
            dc.DrawText(text, new Point(-text.Width / 2, -text.Height / 2));
            if (vertical) dc.Pop();
            dc.Pop(); dc.Pop();
        }
        DrawBand(new Rect(bounds.X, bounds.Y, bounds.Width, Math.Max(0, y - bounds.Y)), false);
        DrawBand(new Rect(bounds.X, y + h, bounds.Width, Math.Max(0, bounds.Bottom - y - h)), false);
        DrawBand(new Rect(bounds.X, y, Math.Max(0, x - bounds.X), h), true);
        DrawBand(new Rect(x + w, y, Math.Max(0, bounds.Right - x - w), h), true);
    }
}
