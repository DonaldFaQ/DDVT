using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Draws the HDR measurement using the same canvas and visual language as the DV L1 plot.</summary>
internal static class HdrPlotRenderer
{
    private static readonly double[] Levels = [0.01, 0.1, 0.5, 1, 2.5, 5, 10, 25, 50, 100,
        200, 400, 600, 1000, 2000, 4000, 10000];

    internal static async Task RenderAsync(HdrFrameMeasurements measurements, string intermediate,
        string output, string title, IReadOnlyList<string> details, CancellationToken token)
    {
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            const int width = 3000, height = 1200;
            const double left = 120, right = 2937, top = 162, bottom = 1110;
            var frames = measurements.Frames;
            bool pixelPeak = DDVT.Toolset.Core.Settings.ProcessingSettings.HdrPlotPixelPeak;
            bool legacy = DDVT.Toolset.Core.Settings.ProcessingSettings.HdrPlotLegacyComparison;
            double peak = legacy ? frames.Max(f => Math.Max(f.LegacyAverage, f.Average)) : pixelPeak ? frames.Max(f => Math.Max(f.Peak, f.Average)) : frames.Max(f => f.Average);
            double ceiling = Levels.FirstOrDefault(v => v >= Math.Max(0.01, peak));
            if (ceiling == 0) ceiling = 10000;
            double floor = Math.Min(0.008, ceiling / 2);
            double lowLog = Math.Log10(floor), highLog = Math.Log10(ceiling);
            double Y(double nits) => bottom - (Math.Log10(Math.Clamp(nits, floor, ceiling)) - lowLog)
                / (highLog - lowLog) * (bottom - top);
            double X(double index) => left + index / Math.Max(1, frames.Count - 1) * (right - left);
            var blue = ColorThemes.PlotBrush("PlotBlue");
            var blueLine = new Pen(ColorThemes.PlotBrush("PlotBlueLine"), 1);
            var purple = ColorThemes.PlotBrush("PlotPurple");
            var purpleLine = new Pen(ColorThemes.PlotBrush("PlotPurpleLine"), 1);
            var grid = new Pen(ColorThemes.PlotBrush("PlotHdrGrid"), 0.7);
            var axis = new Pen(ColorThemes.PlotBrush("PlotHdrAxis"), 1);
            var font = new Typeface("Arial");
            FormattedText Text(string text, double size = 20) =>
                new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, font, size, ColorThemes.PlotBrush("PlotInk"), 1.0);
            var visual = new DrawingVisual();
            using (var d = visual.RenderOpen())
            {
                d.DrawRectangle(ColorThemes.PlotBrush("PlotPaper"), null, new Rect(0,0,width,height));
                // Bound geometry size while retaining peaks for long videos.
                int points = Math.Min(frames.Count, 6000);
                (double x, double peak, double avg, double min, double legacy)[] reduced = new (double,double,double,double,double)[points];
                for (int i = 0; i < points; i++)
                {
                    int a = (int)((long)i * frames.Count / points);
                    int b = (int)((long)(i+1) * frames.Count / points);
                    double p = 0, avg = 0, old = 0, min = double.MaxValue;
                    for (int j = a; j < b; j++)
                    {
                        p = Math.Max(p, frames[j].Peak);
                        avg += frames[j].Average;
                        if (legacy) old += frames[j].LegacyAverage;
                        min = Math.Min(min, frames[j].Minimum);
                    }
                    reduced[i] = (X(a), p, avg / (b-a), min, old / (b-a));
                }
                void Area(Func<int, double> value, Brush fill, Pen line)
                {
                    var g = new StreamGeometry();
                    using (var c = g.Open())
                    {
                        c.BeginFigure(new Point(left,bottom), true, true);
                        c.LineTo(new Point(left,Y(value(0))), true, false);
                        for (int i=1; i<points; i++) c.LineTo(new Point(reduced[i].x,Y(value(i))), true, false);
                        c.LineTo(new Point(right,Y(value(points-1))), true, false);
                        c.LineTo(new Point(right,bottom), true, false);
                    }
                    g.Freeze(); d.DrawGeometry(fill, null, g);
                    var path = new StreamGeometry();
                    using (var c = path.Open())
                    {
                        c.BeginFigure(new Point(left,Y(value(0))), false, false);
                        for (int i=1; i<points; i++) c.LineTo(new Point(reduced[i].x,Y(value(i))), true, false);
                        c.LineTo(new Point(right,Y(value(points-1))), true, false);
                    }
                    path.Freeze(); d.DrawGeometry(null, line, path);
                }
                if (legacy) Area(i => reduced[i].legacy, blue, blueLine);
                if (pixelPeak) Area(i => reduced[i].peak, blue, blueLine);
                Area(i => reduced[i].avg, purple, purpleLine);
                foreach (double n in Levels.Where(v => v >= floor && v <= ceiling))
                {
                    double y = Y(n);
                    d.DrawLine(grid, new Point(left,y), new Point(right,y));
                    var label = Text(n.ToString("0.##", CultureInfo.InvariantCulture));
                    d.DrawText(label, new Point(left - 10 - label.Width, y - label.Height/2));
                }
                double rawStep = Math.Max(1, frames.Count / 14.0);
                double magnitude = Math.Pow(10, Math.Floor(Math.Log10(rawStep)));
                int step = Math.Max(1, (int)(new[] {1d,2,5,10}.First(v => v*magnitude >= rawStep) * magnitude));
                for (long f=0; f<frames.Count; f+=step)
                {
                    double x = X(f);
                    d.DrawLine(grid, new Point(x,top), new Point(x,bottom));
                    var label = Text(f.ToString(CultureInfo.InvariantCulture));
                    d.DrawText(label, new Point(x-label.Width/2,bottom+7));
                }
                d.DrawLine(axis,new Point(left,top),new Point(left,bottom));
                d.DrawLine(axis,new Point(left,bottom),new Point(right,bottom));
                var frameLabel = Text("frames");
                d.DrawText(frameLabel,new Point((left+right-frameLabel.Width)/2,1150));
                var nits = Text("nits (cd/m²)");
                d.PushTransform(new RotateTransform(-90, 45, (top+bottom)/2));
                d.DrawText(nits,new Point(45-nits.Width/2,(top+bottom)/2-nits.Height/2));
                d.Pop();
                double mean = frames.Average(f => f.Average), maxAvg = frames.Max(f => f.Average);
                string metric = measurements.Backend == HdrAnalysisBackend.CmAnalyze
                    ? "HDR10 BDA frame average" : "Frame average luminance";
                string[] legend = legacy ?
                [
                    "MaxRGB frame average (max: " + frames.Max(f => f.LegacyAverage).ToString("F2", CultureInfo.InvariantCulture) + " nits, mean: " + frames.Average(f => f.LegacyAverage).ToString("F2", CultureInfo.InvariantCulture) + " nits)",
                    metric + " (peak: " + maxAvg.ToString("F2", CultureInfo.InvariantCulture) + " nits, mean: " + mean.ToString("F2", CultureInfo.InvariantCulture) + " nits)"
                ] : pixelPeak ?
                [
                    "Pixel peak luminance (max: " + frames.Max(f => f.Peak).ToString("F2", CultureInfo.InvariantCulture) + " nits)",
                    metric + " (peak: " + maxAvg.ToString("F2", CultureInfo.InvariantCulture) + " nits, mean: " + mean.ToString("F2", CultureInfo.InvariantCulture) + " nits)"
                ] :
                [metric + " (peak: " + maxAvg.ToString("F2", CultureInfo.InvariantCulture) + " nits, mean: " + mean.ToString("F2", CultureInfo.InvariantCulture) + " nits)"];
                double legendWidth = legend.Max(l => Text(l).Width) + 52;
                double ly = bottom - 36 * legend.Length;
                d.DrawRectangle(ColorThemes.PlotBrush("PlotPaper"), axis, new Rect(left+5,ly,legendWidth,36 * legend.Length - 4));
                for (int i=0; i<legend.Length; i++)
                {
                    var pen = (pixelPeak || legacy) && i == 0 ? blueLine : purpleLine;
                    d.DrawLine(pen,new Point(left+15,ly+19+i*29),new Point(left+34,ly+19+i*29));
                    d.DrawText(Text(legend[i]),new Point(left+43,ly+6+i*29));
                }
            }
            var bitmap = new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(intermediate);
            encoder.Save(file);
        });
        var statistics = measurements.Statistics();
        if ((Core.Settings.AppSettings.LoadModule("Options")["PlotDesign"]?.ToString() ?? "DDVT") == "DDVT")
            await PlotHeaderRenderer.RenderAsync(intermediate, output, title, PlotText.Format("HDR Plot"), details, token, statistics, measuredFrames: true);
        else
            await PlotHeaderRenderer.RenderCenteredTitleAsync(intermediate, output, title, PlotText.Format("HDR Plot"), token,
                headerNote: PlotText.Format("Analysis tool: {0}", measurements.BackendLabel));
    }
}
