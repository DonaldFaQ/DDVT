using DDVT.Toolset.Core.Analysis;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private static double? ParseInjectorRate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var match = Regex.Match(value, @"\d+(?:[.,]\d+)?");
        return match.Success && double.TryParse(match.Value.Replace(',', '.'), NumberStyles.Float,
            CultureInfo.InvariantCulture, out double rate) && rate > 0 ? rate : null;
    }

    private static double? ReadInjectorXmlRate(string path)
    {
        try
        {
            using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            var doc = XDocument.Load(reader);
            var element = doc.Descendants().FirstOrDefault(e =>
                e.Name.LocalName.Equals("EditRate", StringComparison.OrdinalIgnoreCase) ||
                e.Name.LocalName.Equals("FrameRate", StringComparison.OrdinalIgnoreCase));
            if (element is null) return null;
            string value = element.HasElements ? string.Join(" ", element.Elements().Select(e => e.Value)) : element.Value;
            var numbers = Regex.Matches(value, @"\d+(?:\.\d+)?").Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
            if (numbers.Length == 0 || numbers[0] <= 0) return null;
            return numbers.Length > 1 && numbers[1] > 0 ? numbers[0] / numbers[1] : numbers[0];
        }
        catch (Exception ex) when (ex is IOException or XmlException or FormatException or OverflowException) { return null; }
    }

    private static long? ParseInjectorFrames(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string digits = new(value.Where(char.IsDigit).ToArray());
        return long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out long frames) ? frames : null;
    }

    private void DisplayInjectorComparisons(VideoAnalysisResult? video, string dv, string? profile,
        double? fps, long? frames, ActiveArea? rpuArea, string? rpuL9)
    {
        InjectorSourceArea.Visibility = video?.DetectedAreaValues is null ? Visibility.Collapsed : Visibility.Visible;
        if (video?.DetectedAreaValues is { } sourceArea)
        {
            DetectedValueBadges.RenderActiveArea(InjectorSourceArea, sourceArea);
            LinkInjectorAreaBadge(InjectorSourceArea);
        }

        InjectorRpuSummary.Inlines.Clear();
        InjectorRpuAreaSummary.Inlines.Clear();
        bool hasRpu = dv.Length > 0 && (!string.IsNullOrWhiteSpace(profile) && profile != "N/A" || frames is not null || rpuArea is not null);
        InjectorRpuSummary.Visibility = hasRpu ? Visibility.Visible : Visibility.Collapsed;
        UpdateMkvToMp4SourceFrame();
        InjectorRpuAreaSummary.Visibility = hasRpu && rpuArea is not null ? Visibility.Visible : Visibility.Collapsed;
        if (!hasRpu) return;
        var orange = DdvtPalette.Get("WarningText");
        void Add(InlineCollection target, string value, bool warning = false)
        {
            if (warning) target.Add(new Run(value) { Foreground = orange });
            else DetectedValueBadges.Add(target, value, DetectedValueBadges.Green);
        }

        var line = InjectorRpuSummary.Inlines;
        if (!string.IsNullOrWhiteSpace(profile) && profile != "N/A") Add(line, T("Dolby Vision Profile {0}", profile) + (string.IsNullOrEmpty(_injectorElType) ? "" : " " + _injectorElType));
        double? sourceFps = ParseInjectorRate(video?.FrameRate);
        long? sourceFrames = ParseInjectorFrames(video?.VideoTracks.FirstOrDefault()?.Fields.GetValueOrDefault("FrameCount"))
            ?? ParseInjectorFrames(video?.FrameCount);
        if (fps is { } rate)
        {
            bool mismatch = sourceFps is { } sourceRate && Math.Abs(sourceRate - rate) > 0.001;
            Add(line, (mismatch ? "⚠ " : "") + rate.ToString("0.###", CultureInfo.InvariantCulture) + " FPS", mismatch);
        }
        if (frames is { } count)
        {
            bool mismatch = sourceFrames is { } sourceCount && sourceCount != count;
            Add(line, (mismatch ? "⚠ " : "") + T("{0} Frames", count), mismatch);
        }
        if (rpuArea is not null)
        {
            DetectedValueBadges.RenderActiveArea(InjectorRpuAreaSummary, DisplayedRpuArea(rpuArea, video?.DetectedAreaValues)!, true, video?.DetectedAreaValues);
            LinkInjectorAreaBadge(InjectorRpuAreaSummary);
        }

    }

    private void LinkInjectorAreaBadge(System.Windows.Controls.TextBlock target)
    {
        if (!HasEditorRpuReference() || target.Inlines.LastInline is not System.Windows.Documents.InlineUIContainer
            { Child: System.Windows.Controls.Border badge }) return;
        badge.Cursor = System.Windows.Input.Cursors.Hand;
        badge.ToolTip = T("Start RPU L5 Editor");
        badge.MouseLeftButtonUp += OpenL5Editor;
    }
}
