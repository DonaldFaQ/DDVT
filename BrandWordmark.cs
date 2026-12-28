using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DDVT.Toolset;

public sealed class BrandWordmark : FrameworkElement
{
    internal double Saturation { get; init; } = 1;
    internal bool ShowDolbyMark { get; init; } = false;
    internal string TitleText { get; init; } = "DDVT";
    private Brush AdjustColor(Brush original)
    {
        if (Saturation >= 1) return original;
        Color Adjust(Color color)
        {
            double gray = .2126 * color.R + .7152 * color.G + .0722 * color.B;
            byte Mix(byte channel) => (byte)Math.Clamp(Math.Round(gray + (channel - gray) * Math.Clamp(Saturation, 0, 1)), 0, 255);
            return Color.FromArgb(color.A, Mix(color.R), Mix(color.G), Mix(color.B));
        }
        if (original is SolidColorBrush solid) return new SolidColorBrush(Adjust(solid.Color));
        if (original is GradientBrush gradient)
        {
            var copy = gradient.Clone();
            foreach (var stop in copy.GradientStops) stop.Color = Adjust(stop.Color);
            return copy;
        }
        return original;
    }
    private Brush TitleBrush => AdjustColor((Brush)Application.Current.FindResource("TextMain"));
    private readonly BitmapImage _mark = LoadMark();
    private static BitmapImage LoadMark()
    {
        var mark = new BitmapImage(new Uri("pack://application:,,,/Assets/DolbyMark.png"));
        mark.Freeze();
        return mark;
    }

    private FormattedText Title => new(TitleText, CultureInfo.CurrentUICulture,
        FlowDirection.LeftToRight,
        new Typeface(new FontFamily("Arial"), FontStyles.Italic, FontWeights.Bold, FontStretches.Normal),
        54, TitleBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private FormattedText Subtitle => new("Dolby Vision Toolset", CultureInfo.CurrentUICulture,
        FlowDirection.LeftToRight,
        new Typeface(new FontFamily("Bahnschrift"), FontStyles.Italic, FontWeights.Normal, FontStretches.Normal),
        22, AdjustColor(ColorThemes.WordmarkBrush),
        VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override Size MeasureOverride(Size availableSize)
    {
        var title = Title;
        var subtitle = Subtitle;
        double height = title.Height + subtitle.Height;
        double markWidth = height * .83 * _mark.PixelWidth / _mark.PixelHeight;
        return new Size((ShowDolbyMark ? markWidth + 18 : 0) + Math.Max(title.Width * 1.09, subtitle.Width), height);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var title = Title;
        var subtitle = Subtitle;
        double height = title.Height + subtitle.Height;
        double markHeight = height * .83;
        double markWidth = markHeight * _mark.PixelWidth / _mark.PixelHeight;
        // Center the visible lettering on the logo, excluding font line spacing.
        Rect lettering = title.BuildGeometry(new Point()).Bounds;
        lettering.Union(subtitle.BuildGeometry(new Point(0, title.Height)).Bounds);
        double textOffset = (height - lettering.Top - lettering.Bottom) / 2;
        if (ShowDolbyMark)
        {
            dc.PushOpacityMask(new ImageBrush(_mark) { Stretch = Stretch.Fill });
            dc.DrawRectangle(TitleBrush, null, new Rect(0, (height - markHeight) / 2, markWidth, markHeight));
            dc.Pop();
        }
        double textX = ShowDolbyMark ? markWidth + 18 : 0;
        dc.PushTransform(new ScaleTransform(1.09, 1, textX, 0));
        dc.DrawText(title, new Point(textX, textOffset));
        dc.Pop();
        dc.DrawText(subtitle, new Point(textX + 2, title.Height + textOffset));
    }
}
