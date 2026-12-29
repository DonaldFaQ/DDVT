using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Plots the actual Level 5 blocks exported by dovi_tool.</summary>
internal static class L5PlotRenderer
{
    private sealed record Block(
        [property: JsonPropertyName("frame")] long Frame,
        [property: JsonPropertyName("active_area_top_offset")] int? Top,
        [property: JsonPropertyName("active_area_bottom_offset")] int? Bottom,
        [property: JsonPropertyName("active_area_left_offset")] int? Left,
        [property: JsonPropertyName("active_area_right_offset")] int? Right);
    private sealed record Segment(long Start, long End, int[] Values);

    internal static async Task RenderAsync(string json, string output, string title, long frameCount, CancellationToken token)
    {
        var segments = new List<Segment>();
        long count = 0, changes = 0;
        using (var stream = File.OpenRead(json))
        {
            await foreach (var block in JsonSerializer.DeserializeAsyncEnumerable<Block>(stream, cancellationToken: token))
            {
                if (block?.Top is not int top || block.Bottom is not int bottom ||
                    block.Left is not int left || block.Right is not int right ||
                    top < 0 || bottom < 0 || left < 0 || right < 0 || block.Frame < 0) continue;
                int[] values = [top, bottom, left, right];
                if (segments.Count > 0 && segments[^1].End == block.Frame &&
                    segments[^1].Values.SequenceEqual(values))
                    segments[^1] = segments[^1] with { End = block.Frame + 1 };
                else
                {
                    if (segments.Count > 0 && segments[^1].End == block.Frame) changes++;
                    segments.Add(new(block.Frame, block.Frame + 1, values));
                }
                count++;
            }
        }
        if (segments.Count == 0) throw new InvalidDataException(T("No Level 5 metadata was found in the RPU."));
        frameCount = Math.Max(frameCount, segments[^1].End);
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            const int width = 3000;
            int columns = segments.Count <= 12 ? 1 : 4;
            int rows = (segments.Count + columns - 1) / columns;
            int tableHeight = 38 + rows * 24;
            int height = 1200 + tableHeight;
            if (height > 16000)
                throw new InvalidDataException(T("Too many L5 ranges to fit in a single plot."));
            const double x0 = 120, x1 = 2940;
            double y0 = 200 + tableHeight, y1 = 1100 + tableHeight;
            int[] min = Enumerable.Range(0, 4).Select(i => segments.Min(s => s.Values[i])).ToArray();
            int[] max = Enumerable.Range(0, 4).Select(i => segments.Max(s => s.Values[i])).ToArray();
            double ceiling = Math.Max(1, max.Max());
            double step = Math.Pow(10, Math.Floor(Math.Log10(ceiling)));
            if (ceiling / step <= 2) step /= 5;
            else if (ceiling / step <= 5) step /= 2;
            ceiling = Math.Ceiling(ceiling / step) * step;
            double X(long frame) => x0 + (x1 - x0) * frame / Math.Max(1, frameCount);
            double Y(int value) => y1 - (y1 - y0) * value / ceiling;
            Brush BrushFor(string key) => ColorThemes.PlotBrush(key);
            var visual = new DrawingVisual();
            using (var d = visual.RenderOpen())
            {
                d.DrawRectangle(BrushFor("PlotPaper"), null, new Rect(0, 0, width, height));
                void Text(string text, double x, double y, double size = 20, bool bold = false, double maxWidth = 1000, TextAlignment align = TextAlignment.Left)
                {
                    var f = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface(new FontFamily("Arial"), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
                        size, BrushFor("PlotInk"), 1.0)
                    { MaxTextWidth = maxWidth, TextAlignment = align, Trimming = TextTrimming.CharacterEllipsis, MaxLineCount = 1 };
                    d.DrawText(f, new Point(x, y));
                }
                string Range(int i) => min[i] == max[i] ? min[i].ToString(CultureInfo.InvariantCulture) : $"{min[i]}..{max[i]}";
                Text(PlotText.Format("RPU Frames: {0}", frameCount), 120, 5, bold: true);
                Text(PlotText.Format("L5 frames: {0}   |   Changes: {1}", count, changes), 120, 29);
                Text(PlotText.Format("Top: {0}   Bottom: {1}", Range(0), Range(1)), 120, 53);
                Text(PlotText.Format("Left: {0}   Right: {1}", Range(2), Range(3)), 120, 77);
                Text(title, 980, 32, 25, true, 1040, TextAlignment.Center);
                Text("(Dolby Vision L5 Plot)", 980, 64, 24, false, 1040, TextAlignment.Center);
                // Each row describes an inclusive, contiguous range with identical L5 offsets.
                double columnWidth = columns == 1 ? 1320 : 700;
                double[] offsets = columns == 1 ? [0, 300, 540, 780, 1020] : [0, 190, 310, 440, 560];
                string[] headings = ["Frame", "Top (px)", "Bottom (px)", "Left (px)", "Right (px)"];
                for (int col = 0; col < columns; col++)
                {
                    double left = 120 + col * columnWidth;
                    d.DrawRectangle(BrushFor("PlotBlue"), null, new Rect(left, 112, columnWidth - 16, 28));
                    for (int j = 0; j < headings.Length; j++)
                        Text(headings[j], left + offsets[j] + 8, 114, 18, true, j == 0 ? 180 : 118);
                    for (int row = 0; row < rows; row++)
                    {
                        int index = col * rows + row;
                        if (index >= segments.Count) break;
                        var segment = segments[index];
                        string range = segment.End == segment.Start + 1
                            ? segment.Start.ToString(CultureInfo.InvariantCulture)
                            : $"{segment.Start}-{segment.End - 1}";
                        double y = 142 + row * 24;
                        Text(range, left + 8, y, 18, false, offsets[1] - 12);
                        for (int j = 0; j < 4; j++)
                            Text(segment.Values[j].ToString(CultureInfo.InvariantCulture), left + offsets[j + 1] + 8,
                                y, 18, false, 110);
                    }
                }
                // Fill the envelope once so overlapping offsets never darken it.
                var fill = new StreamGeometry();
                using (var g = fill.Open())
                {
                    foreach (var segment in segments)
                    {
                        double left = X(segment.Start), right = X(segment.End);
                        double top = Y(segment.Values.Max());
                        if (top >= y1) continue;
                        g.BeginFigure(new Point(left, y1), true, true);
                        g.LineTo(new Point(left, top), true, false);
                        g.LineTo(new Point(right, top), true, false);
                        g.LineTo(new Point(right, y1), true, false);
                    }
                }
                fill.Freeze();
                d.DrawGeometry(BrushFor("PlotBlue"), null, fill);
                var grid = new Pen(BrushFor("PlotHdrGrid"), 1);
                var axis = new Pen(BrushFor("PlotHdrAxis"), 2);
                for (int i = 0; i <= 10; i++)
                {
                    double y = y1 - (y1 - y0) * i / 10;
                    d.DrawLine(grid, new Point(x0, y), new Point(x1, y));
                    Text((ceiling * i / 10).ToString("0.#", CultureInfo.InvariantCulture), 10, y - 12, 19, false, 100, TextAlignment.Right);
                }
                for (int i = 0; i <= 10; i++)
                {
                    long frame = frameCount * i / 10;
                    double x = X(frame);
                    d.DrawLine(grid, new Point(x, y0), new Point(x, y1));
                    Text(frame.ToString(CultureInfo.InvariantCulture), Math.Clamp(x - 70, 0, width - 140), y1 + 12, 18, false, 140, TextAlignment.Center);
                }
                // A short mark at the top identifies each change without obscuring the curves.
                var changePen = new Pen(BrushFor("PlotHdrAxis"), 1);
                var markedPixels = new HashSet<int>();
                for (int i = 1; i < segments.Count; i++)
                {
                    if (segments[i - 1].End != segments[i].Start) continue;
                    double x = X(segments[i].Start);
                    if (markedPixels.Add((int)x))
                        d.DrawLine(changePen, new Point(x, y0), new Point(x, y0 + 14));
                }
                string[] colors = ["PlotBitrateLine", "PlotPurpleLine", "PlotMean", "PlotHdrAxis"];
                string[] labels = ["Top", "Bottom", "Left", "Right"];
                for (int i = 0; i < 4; i++)
                {
                    var pen = new Pen(BrushFor(colors[i]), i < 2 ? 2 : 1.6);
                    if (i == 1 || i == 3) pen.DashStyle = DashStyles.Dash;
                    var geometry = new StreamGeometry();
                    using (var g = geometry.Open())
                    {
                        long end = -1;
                        double lastY = 0;
                        foreach (var s in segments)
                        {
                            double y = Y(s.Values[i]);
                            if (s.Start != end) g.BeginFigure(new Point(X(s.Start), y), false, false);
                            else if (y != lastY) g.LineTo(new Point(X(s.Start), y), true, false);
                            g.LineTo(new Point(X(s.End), y), true, false);
                            end = s.End;
                            lastY = y;
                        }
                    }
                    geometry.Freeze();
                    d.DrawGeometry(null, pen, geometry);
                    double lx = 2300 + (i % 2) * 300, ly = 16 + (i / 2) * 30;
                    d.DrawLine(pen, new Point(lx, ly + 12), new Point(lx + 40, ly + 12));
                    Text(labels[i], lx + 50, ly, 20, false, 210);
                }
                d.DrawLine(axis, new Point(x0, y0), new Point(x0, y1));
                d.DrawLine(axis, new Point(x0, y1), new Point(x1, y1));
                Text("Frame", 1300, 1160, 22, false, 400, TextAlignment.Center);
                Text("Offset (px)", 12, 150, 19, false, 180);
            }
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
            using var file = File.Create(output);
            encoder.Save(file);
        });
    }
}
