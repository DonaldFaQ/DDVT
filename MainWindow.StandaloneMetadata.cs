using System.Globalization;
using System.Text.Json;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private sealed record StandaloneMetadata(string Path, RpuAnalysis? Rpu, string? JsonProfile, bool IsJson)
    {
        public DolbyVisionXmlSummary? DolbyXml { get; init; }
        public bool IsDolbyJson { get; init; }
    }
    private StandaloneMetadata? _standaloneMetadata;

    private static string FormatStandaloneMetadata(StandaloneMetadata metadata)
    {
        static string Field(string label, object? value) =>
            $"{label.PadRight(MediaInfoLabelWidth)} : {value ?? "N/A"}";
        var rows = new List<string> { T("Source"), Field(T("File"), metadata.Path),
            Field(T("Container"), Path.GetExtension(metadata.Path).TrimStart('.').ToUpperInvariant()), "" };
        if (metadata.Rpu is { } r)
        {
            var sourceXml = metadata.DolbyXml;
            if (sourceXml is not null)
            {
                if (sourceXml.XmlVersion is not null) rows.Add(Field(T("XML version"), sourceXml.XmlVersion));
                if (sourceXml.Author is not null) rows.Add(Field(T("Author"), sourceXml.Author));
                if (sourceXml.Software is not null) rows.Add(Field(T("Software"), sourceXml.Software));
                if (sourceXml.SoftwareVersion is not null) rows.Add(Field(T("Software version"), sourceXml.SoftwareVersion));
                rows.Add("");
            }
            bool HasLevel(string level) => sourceXml is null || sourceXml.Levels.Contains(level);
            rows.Add("Dolby Vision");
            rows.Add(Field(T("RPU Profile"), sourceXml is null ? r.ProfileDescription ?? r.Profile : sourceXml.Profile ?? "N/A"));
            rows.Add(Field(T("RPU DM Version"), sourceXml is not null && sourceXml.DmVersion is null ? "N/A" : r.DmVersion));
            rows.Add(Field(T("RPU Frames"), r.FrameCount));
            static string Light(string? text, string name)
            {
                var match = System.Text.RegularExpressions.Regex.Match(text ?? "", @"\b" + name + @"\s*:\s*(\d+(?:\.\d+)?)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                return match.Success ? match.Groups[1].Value + " cd/m2" : "N/A";
            }
            rows.Add(Field(T("RPU L1 Mastering Display Luminance"), r.MasteringDisplay));
            rows.Add(Field(T("RPU L1 Maximum Content Light Level"), HasLevel("L1") ? Light(r.L1ContentLightLevel, "MaxCLL") : "N/A"));
            rows.Add(Field(T("RPU L1 Average Content Light Level"), HasLevel("L1") ? Light(r.L1ContentLightLevel, "MaxFALL") : "N/A"));
            rows.Add(Field(T("RPU L2 Trims"), HasLevel("L2") ? r.L2Trims : "N/A"));
            rows.Add(Field(T("RPU L5 Offsets"), sourceXml is not null ? "N/A" : r.L5Offsets));
            rows.Add(Field(T("RPU L6 Mastering Display Luminance"), HasLevel("L6") ? r.L6Metadata : "N/A"));
            rows.Add(Field(T("RPU L6 Maximum Content Light Level"), HasLevel("L6") ? Light(r.L6Metadata, "MaxCLL") : "N/A"));
            rows.Add(Field(T("RPU L6 Average Content Light Level"), HasLevel("L6") ? Light(r.L6Metadata, "MaxFALL") : "N/A"));
            rows.Add(Field(T("RPU L9 Mastering Primaries"), HasLevel("L9") ? r.L9MasteringDcp : "N/A"));

        }
        else if (metadata.DolbyXml is { } xml)
        {
            rows.Add("Dolby Vision");
            rows.Add(Field(T("RPU Profile"), xml.Profile ?? "N/A"));
            if (xml.DmVersion is not null) rows.Add(Field(T("RPU DM Version"), xml.DmVersion));
            if (xml.CmVersion is not null) rows.Add(Field(T("RPU CM Version"), xml.CmVersion.Replace(' ', '.')));
            if (xml.Frames is not null) rows.Add(Field(T("RPU Frames"), xml.Frames));
            if (xml.Shots > 0) rows.Add(Field(T("RPU shots"), xml.Shots));
            if (xml.EditRate is not null) rows.Add(Field(T("Frame rate"), xml.EditRate.Replace(' ', '/')));
            if (xml.Levels.Count > 0) rows.Add(Field(T("RPU levels"), string.Join(", ", xml.Levels)));
            if (xml.XmlVersion is not null) rows.Add(Field(T("XML version"), xml.XmlVersion));
            if (xml.Author is not null) rows.Add(Field(T("Author"), xml.Author));
            if (xml.Software is not null) rows.Add(Field(T("Software"), xml.Software));
            if (xml.SoftwareVersion is not null) rows.Add(Field(T("Software version"), xml.SoftwareVersion));
            foreach (var field in xml.Fields.Where(f => !f.Key.StartsWith("L254 ·", StringComparison.Ordinal)))
                rows.Add(Field(field.Key, field.Value));
        }
        else
        {
            rows.Add("JSON");
            if (metadata.JsonProfile is not null)
                rows.Add(Field(T("HDR10+ JSON"), T("HDR10+ Profile {0}", metadata.JsonProfile)));
        }
        return string.Join(Environment.NewLine, rows);
    }

    private async Task AnalyzeStandaloneMetadataAsync(string path)
    {
        using var cancellation = _fileAnalysisCancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        void ReportReadProgress(double percent) => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (token.IsCancellationRequested || _currentModule != "MediaInfo" ||
                !string.Equals(InputPath.Text.Trim(), path, StringComparison.OrdinalIgnoreCase)) return;
            RpuProgressBar.IsIndeterminate = false;
            RpuProgressBar.Value = percent;
            StatusProgressText.Text = $"{percent:0} %";
        }));
        _standaloneMetadata = null;
        _currentVideoAnalysis = null;
        _mediaInfoAnalysisPath = path;
        AnalysisResults.Clear();
        SaveMediaInfoButton.IsEnabled = false;
        ActiveAreaVisualPanel.Visibility = ActiveAreaMismatchNotice.Visibility = System.Windows.Visibility.Collapsed;
        try
        {
            SetOperationRunning(true);
            SetMediaInfoInputBusy(true);
            InputPath.IsEnabled = BrowseButton.IsEnabled = true;
            AnalyzeVideoButton.IsEnabled = false;
            SetMediaInfoFooterCompleted(false);
            RpuProgressBar.Visibility = System.Windows.Visibility.Visible;
            StatusProgressPanel.Visibility = System.Windows.Visibility.Visible;
            RpuProgressBar.IsIndeterminate = true;
            bool json = FileInputRules.IsJson(path);
            bool xml = FileInputRules.IsXml(path);
            SetMediaInfoProgressBadge(json ? T("Analyzing HDR10+ JSON …") : xml ? T("Analyzing XML …") : T("Analyzing RPU …"));
            StandaloneMetadata result;
            if (json)
            {
                using var file = File.OpenRead(path);
                using var stream = new ProgressReadStream(file, ReportReadProgress);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token);
                RpuProgressBar.IsIndeterminate = true;
                StatusProgressText.Text = "";
                var dolby = await Task.Run(() => DolbyVisionRpuJsonReader.Read(document.RootElement, path, token), token);
                if (dolby is not null)
                {
                    SetMediaInfoProgressBadge(T("Analyzing RPU …"));
                    result = new(path, dolby, null, true) { IsDolbyJson = true };
                }
                else
                {
                    var hdr = await Hdr10PlusJsonValidator.AnalyzeAsync(path, token);
                    result = new(path, null, hdr.IsValid ? hdr.Profile : null, true);
                }
            }
            else if (xml)
            {
                var dolby = await Task.Run(() => DolbyVisionXmlReader.Read(path, token, ReportReadProgress), token);
                RpuProgressBar.IsIndeterminate = true;
                StatusProgressText.Text = "";
                using var temp = TempArtifactRegistry.BeginOperation();
                string rpuPath = Path.Combine(temp.DirectoryPath, "xml-rpu.bin");
                var tools = new ToolLocator();
                var runner = new ProcessRunner();
                TrackToolProgress(runner, null, token);
                string dovi = tools.Find("dovi_tool.exe")
                    ?? throw new FileNotFoundException(T("dovi_tool.exe was not found in the external tools directory."));
                var generated = await runner.RunAsync(dovi, new[] { "generate", "--xml", Path.GetFullPath(path), "-o", rpuPath },
                    cancellationToken: token);
                if (!RpuAnalyzer.IsValidXmlGeneration(generated, rpuPath))
                    throw new InvalidDataException(T("dovi_tool did not generate an RPU from the XML."));
                var rpu = await new RpuAnalyzer(tools, runner).AnalyzeAsync(rpuPath, token, trackActivity: false);
                result = new(path, rpu, null, false) { DolbyXml = dolby };
            }
            else
            {
                var runner = new ProcessRunner();
                TrackToolProgress(runner, null, token);
                var analyzer = new RpuAnalyzer(new ToolLocator(), runner);
                var rpu = await _videoSession.GetRpuAsync(analyzer, path, token);
                result = new(path, rpu, null, false);
            }
            if (_currentModule != "MediaInfo" || !string.Equals(InputPath.Text.Trim(), path, StringComparison.OrdinalIgnoreCase)) return;
            _commandLineMediaInfoPending = false;
            CompactAnalysisStatus.Visibility = System.Windows.Visibility.Collapsed;
            _standaloneMetadata = result;
            AnalysisResults.Text = FormatStandaloneMetadata(result);
            AnalysisDetectionStatus.Inlines.Clear();
            if (result.DolbyXml is { } xmlInfo)
            {
                DetectedValueBadges.Add(AnalysisDetectionStatus.Inlines,
                    xmlInfo.Profile is null ? "Dolby Vision" : "Dolby Vision Profile " + xmlInfo.Profile, DetectedValueBadges.Green);
                foreach (string level in xmlInfo.Levels) DetectedValueBadges.Add(AnalysisDetectionStatus.Inlines, level, DetectedValueBadges.Green);
                AnalysisDetectionStatus.Visibility = System.Windows.Visibility.Visible;
            }
            else if (result.IsDolbyJson && result.Rpu is { } jsonRpu)
            {
                DetectedValueBadges.Add(AnalysisDetectionStatus.Inlines,
                    jsonRpu.Profile is null ? "Dolby Vision" : "Dolby Vision Profile " + jsonRpu.Profile, DetectedValueBadges.Green);
                AnalysisDetectionStatus.Visibility = System.Windows.Visibility.Visible;
            }
            else AnalysisDetectionStatus.Visibility = System.Windows.Visibility.Collapsed;
            FitFooterDetectionBadges();
            UpdateDetachMediaInfoButton();
            SaveMediaInfoButton.IsEnabled = true;
            SetMediaInfoFooterCompleted(true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or InvalidOperationException or System.Xml.XmlException)
        {
            if (_currentModule == "MediaInfo" && InputPath.Text.Trim() == path)
                SetInputWarning(SourceInputWarning, FileInputRules.IsXml(path) ? T("The XML file could not be read.") : FileInputRules.IsJson(path)
                    ? T("The file could not be recognized as HDR10+ JSON.")
                    : T("The file could not be recognized as a Dolby Vision RPU."));
        }
        finally
        {
            if (_fileAnalysisCancellation == cancellation) _fileAnalysisCancellation = null;
            RpuProgressBar.IsIndeterminate = false;
            RpuProgressBar.Visibility = System.Windows.Visibility.Collapsed;
            SetOperationRunning(false);
            SetMediaInfoInputBusy(false);
        }
    }
}
