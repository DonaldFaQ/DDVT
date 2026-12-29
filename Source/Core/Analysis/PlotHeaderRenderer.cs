using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Renders plot headers and PNGs using WPF's native drawing and imaging APIs.</summary>
public static class PlotHeaderRenderer
{
    // Locate the full-width horizontal grid line at the top of the chart.
    // The title area in dovi_tool PNGs varies with version and text metrics.
    private static int FindPlotTop(BitmapSource source)
    {
        int width = source.PixelWidth, height = source.PixelHeight;
        if (width < 200 || height < 200) return Math.Min(150, height / 5);
        var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int start = Math.Max(60, height / 12);
        int end = Math.Min(height / 3, 400);
        int stride = width * 4;
        var pixels = new byte[stride * (end - start)];
        converted.CopyPixels(new Int32Rect(0, start, width, end - start), pixels, stride, 0);
        var background = new byte[4];
        converted.CopyPixels(new Int32Rect(0, 0, 1, 1), background, 4, 0);
        int left = width / 10, right = width - left;
        int required = (int)((right - left) * .70);
        for (int y = start; y < end; y++)
        {
            int count = 0, row = (y - start) * stride;
            for (int x = left; x < right; x++)
            {
                int i = row + x * 4;
                if (pixels[i] + pixels[i + 1] + pixels[i + 2] <
                    background[0] + background[1] + background[2] - 12) count++;
            }
            if (count >= required) return y;
        }
        return Math.Min(170, height / 5);
    }
    public static async Task RenderAsync(string source, string destination, string title,
        string? subtitle, IReadOnlyList<string>? details, CancellationToken token, L1PlotStatistics? statistics = null, bool measuredFrames = false)
    {
        token.ThrowIfCancellationRequested();
        var dispatcher = Application.Current.Dispatcher;
        await dispatcher.InvokeAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            using var stream = File.OpenRead(source);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();

            int width = image.PixelWidth;
            int originalHeight = image.PixelHeight;
            bool detailed = details is { Count: > 0 };
            int crop = detailed ? FindPlotTop(image) : 0;
            int header = detailed ? Math.Max(162, 9 + details!.Count * 24) : 54;
            if (detailed) width = 3000;
            int height = detailed ? 1200 : originalHeight - crop + header;
            BitmapSource plot = crop > 0
                ? new CroppedBitmap(image, new Int32Rect(0, crop, image.PixelWidth, originalHeight - crop))
                : image;
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
            {
                drawing.DrawRectangle(ColorThemes.PlotBrush("PlotPaper"), null, new Rect(0, 0, width, height));
                drawing.DrawImage(plot, new Rect(0, header, width, height - header));
                if (detailed && crop > 0)
                {
                    // The top Y-axis tick label straddles the first grid line.
                    // Restore its upper half from the source margin only, keeping
                    // old title text out of the new header.
                    int stripHeight = Math.Min(20, crop);
                    int stripWidth = Math.Max(1, (int)Math.Round(image.PixelWidth * .04));
                    var tick = new CroppedBitmap(image,
                        new Int32Rect(0, crop - stripHeight, stripWidth, stripHeight));
                    double tickHeight = stripHeight * (height - header) / (double)(originalHeight - crop);
                    double tickWidth = stripWidth * width / (double)image.PixelWidth;
                    drawing.DrawImage(tick, new Rect(0, header - tickHeight, tickWidth, tickHeight));
                }
                double scale = Math.Min(1, width / 1000.0);
                double margin = detailed ? Math.Min(120, width * .08) : 20;
                FormattedText Text(string text, double size, bool bold, double maxWidth)
                {
                    var formatted = new FormattedText(text, CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight,
                        new Typeface(new FontFamily("Arial"), FontStyles.Normal,
                            bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
                        Math.Max(10, size * scale), ColorThemes.PlotBrush("PlotInk"), 1.0);
                    formatted.MaxTextWidth = Math.Max(1, maxWidth);
                    formatted.Trimming = TextTrimming.CharacterEllipsis;
                    formatted.MaxLineCount = 1;
                    return formatted;
                }
                if (detailed)
                {
                    double y = 5;
                    int detailIndex = 0;
                    foreach (string line in details!)
                    {
                        if (y + 24 > header - 4) break;
                        drawing.DrawText(Text(line, 20, detailIndex++ == 0, 1000), new Point(120, y));
                        y += 24;
                    }
                    if (statistics is { SampleCount: > 0 })
                    {
                        void DrawStatistics(double x, string titleLine, IReadOnlyList<string> lines)
                        {
                            drawing.DrawText(Text(titleLine, 20, true, 350), new Point(x, 5));
                            for (int i = 0; i < lines.Count; i++)
                                drawing.DrawText(Text(lines[i], 20, false, 350), new Point(x, 29 + i * 24));
                        }
                        DrawStatistics(2290, statistics.LegacyComparison ? PlotText.Format("Peak MaxRGB average frame: {0}", statistics.MaxCllFrame) : statistics.LegacyComparison ? PlotText.Format("Peak MaxRGB average frame: {0}", statistics.MaxCllFrame) : statistics.PixelPeak ? PlotText.Format("Pixel peak frame: {0}", statistics.MaxCllFrame) : statistics.FrameLuminance ? PlotText.Format("Peak average frame: {0}", statistics.MaxCllFrame) : measuredFrames ? PlotText.Format("MaxCLL frame: {0}", statistics.MaxCllFrame) : PlotText.Format("MaxCLL scene frame start: {0}", statistics.MaxCllFrame), statistics.MaxCllLines);
                        if (statistics.PixelPeak || statistics.LegacyComparison)
                            DrawStatistics(2640, PlotText.Format("Peak average frame: {0}", statistics.MaxFallFrame), statistics.MaxFallLines);
                        else if (!statistics.FrameLuminance)
                            DrawStatistics(2640, measuredFrames ? PlotText.Format("MaxFALL frame: {0}", statistics.MaxFallFrame) : PlotText.Format("MaxFALL scene frame start: {0}", statistics.MaxFallFrame), statistics.MaxFallLines);
                    }
                    var heading = Text(title, 25, true, 1040);
                    heading.TextAlignment = TextAlignment.Center;
                    drawing.DrawText(heading, new Point((width - 1040) / 2.0, 32));
                    if (subtitle is not null)
                    {
                        var sub = Text("(" + subtitle + ")", 24, false, 1040);
                        sub.TextAlignment = TextAlignment.Center;
                        drawing.DrawText(sub, new Point((width - 1040) / 2.0, 64));
                    }
                }
                else
                {
                    var heading = Text(title, 22, true, width - 2 * margin);
                    heading.TextAlignment = TextAlignment.Center;
                    drawing.DrawText(heading, new Point(margin, 14));
                }
            }
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
            using var output = File.Create(destination);
            encoder.Save(output);
        });
    }

    /// <summary>Replaces only the center of the original plot header.</summary>
    public static async Task RenderCenteredTitleAsync(string source, string destination,
        string title, string subtitle, CancellationToken token, L1PlotStatistics? statistics = null, bool measuredFrames = false, string? headerNote = null)
    {
        token.ThrowIfCancellationRequested();
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            token.ThrowIfCancellationRequested();
            using var input = File.OpenRead(source);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = input;
            image.EndInit();
            int width = image.PixelWidth, height = image.PixelHeight;
            double scale = width / 3000.0;
            var pixels = new byte[4];
            var bgImage = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            bgImage.CopyPixels(new Int32Rect(width / 2, 0, 1, 1), pixels, 4, 0);
            var background = new SolidColorBrush(Color.FromRgb(pixels[2], pixels[1], pixels[0]));
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
            {
                drawing.DrawImage(image, new Rect(0, 0, width, height));
                drawing.DrawRectangle(background, null,
                    new Rect(980 * scale, 0, 1040 * scale, 112 * scale));
                void CenterText(string value, double size, FontWeight weight, double y)
                {
                    var text = new FormattedText(value, CultureInfo.InvariantCulture,
                        FlowDirection.LeftToRight,
                        new Typeface(new FontFamily("Arial"), FontStyles.Normal, weight, FontStretches.Normal),
                        size * scale, ColorThemes.PlotBrush("PlotInk"), 1.0)
                    {
                        MaxTextWidth = 1040 * scale,
                        TextAlignment = TextAlignment.Center,
                        Trimming = TextTrimming.CharacterEllipsis,
                        MaxLineCount = 1
                    };
                    drawing.DrawText(text, new Point(980 * scale, y * scale));
                }
                CenterText(title, 25, FontWeights.Bold, 32);
                CenterText("(" + subtitle + ")", 24, FontWeights.Normal, 64);
                if (headerNote is not null) CenterText(headerNote, 18, FontWeights.Normal, 91);
                if (statistics is { SampleCount: > 0 })
                {
                    drawing.DrawRectangle(background, null,
                        new Rect(2280 * scale, 0, 720 * scale, 157 * scale));
                    void DrawColumn(double x, string heading, IReadOnlyList<string> lines)
                    {
                        void DrawLine(string value, double y, FontWeight weight)
                        {
                            var text = new FormattedText(value, CultureInfo.InvariantCulture,
                                FlowDirection.LeftToRight,
                                new Typeface(new FontFamily("Arial"), FontStyles.Normal, weight, FontStretches.Normal),
                                20 * scale, ColorThemes.PlotBrush("PlotInk"), 1.0)
                            {
                                MaxTextWidth = 350 * scale,
                                Trimming = TextTrimming.CharacterEllipsis,
                                MaxLineCount = 1
                            };
                            drawing.DrawText(text, new Point(x * scale, y * scale));
                        }
                        DrawLine(heading, 5, FontWeights.Bold);
                        for (int i = 0; i < lines.Count; i++)
                            DrawLine(lines[i], 29 + i * 24, FontWeights.Normal);
                    }
                    DrawColumn(2290, statistics.FrameLuminance ? PlotText.Format("Peak average frame: {0}", statistics.MaxCllFrame) : measuredFrames ? PlotText.Format("MaxCLL frame: {0}", statistics.MaxCllFrame) : PlotText.Format("MaxCLL scene frame start: {0}", statistics.MaxCllFrame + 1), statistics.MaxCllLines);
                    if (statistics.PixelPeak || statistics.LegacyComparison)
                        DrawColumn(2640, PlotText.Format("Peak average frame: {0}", statistics.MaxFallFrame), statistics.MaxFallLines);
                    else if (!statistics.FrameLuminance)
                        DrawColumn(2640, measuredFrames ? PlotText.Format("MaxFALL frame: {0}", statistics.MaxFallFrame) : PlotText.Format("MaxFALL scene frame start: {0}", statistics.MaxFallFrame + 1), statistics.MaxFallLines);
                }
            }
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
            using var output = File.Create(destination);
            encoder.Save(output);
        });
    }}
