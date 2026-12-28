using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DDVT.Toolset;

public sealed class DdvtModuleIcon : Control
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(DdvtModuleIcon),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    private static Geometry Shape(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }

    private static readonly Geometry Film = Shape("F0 M5 8h33l-4 27H1z M9 14l-2 15h23l2-15z " +
        "M7 10l-.5 2h4l.5-2z M15 10l-.5 2h4l.5-2z M23 10l-.5 2h4l.5-2z M31 10l-.5 2h4l.5-2z " +
        "M4 31l-.4 2h4l.4-2z M12 31l-.4 2h4l.4-2z M20 31l-.4 2h4l.4-2z M28 31l-.4 2h4l.4-2z");
    private static readonly Geometry Hybrid = Shape("M21 7H3 M8 2L3 7l5 5 M3 18h18 M16 13l5 5-5 5");
    private static readonly Geometry Out = Shape("M3 12h18 M14 5l7 7-7 7");
    private static readonly Geometry In = Shape("M21 12H3 M10 5l-7 7 7 7");
    private static readonly Geometry Chip = Shape("M6 6h12v12H6z M9 2v4 M15 2v4 M9 18v4 M15 18v4 M2 9h4 M2 15h4 M18 9h4 M18 15h4");
    private static readonly Geometry Cross = Shape("M5 5l14 14 M19 5L5 19");
    private static readonly Geometry File = Shape("M8 3h20l8 8v33H8z M28 3v9h8 M14 20h15 M14 26h15 M14 32h10");
    private static readonly Geometry Info = Shape("M12 10v9 M12 5v1");
    private static readonly Geometry Convert = Shape("M3 8h12l5 5v25H3z M15 8v6h5 M29 10h11l5 5v25H29z M40 10v6h5 M18 25h13 M26 20l5 5-5 5");

    private static Pen Line(Brush brush, double width) => new(brush, width)
    {
        StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
    };

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        double scale = Math.Min(ActualWidth, ActualHeight) * .94 / 48;
        dc.PushTransform(new TranslateTransform((ActualWidth - 48 * scale) / 2, (ActualHeight - 48 * scale) / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        var pen = Line(Foreground, 2.6);
        var halo = Line(DdvtPalette.Get("IconHalo"), 7);
        if (Kind == "MediaInfo")
        {
            dc.PushTransform(new TranslateTransform(-2, 0));
            dc.PushTransform(new ScaleTransform(.9, .9));
            dc.DrawGeometry(null, pen, File);
            dc.Pop(); dc.Pop();
            dc.DrawEllipse(DdvtPalette.Get("IconHalo"), pen, new Point(35, 35), 11, 11);
            dc.PushTransform(new TranslateTransform(23, 23));
            dc.DrawGeometry(null, pen, Info);
            dc.Pop();
        }
        else if (Kind == "MKVtoMP4")
            dc.DrawGeometry(null, pen, Convert);
        else
        {
            dc.DrawGeometry(Foreground, null, Film);
            var symbol = Kind switch
            {
                "Hybrid" => Hybrid, "Demuxer" => Out, "Injector" => In,
                "Generator" => Chip, "Remover" => Cross, _ => null
            };
            if (symbol != null)
            {
                dc.PushTransform(new TranslateTransform(23, 24));
                dc.PushTransform(new ScaleTransform(.95, .95));
                dc.DrawGeometry(null, halo, symbol);
                dc.DrawGeometry(null, pen, symbol);
                dc.Pop(); dc.Pop();
            }
        }
        dc.Pop(); dc.Pop();
    }
}