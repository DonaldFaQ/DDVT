using System.Windows;
using DDVT.Toolset.Core.Analysis;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private void RenderVideoDetection(VideoAnalysisResult a)
    {
        if (_currentModule == "Generator")
        {
            AnalysisDetectionStatus.Inlines.Clear();
            AnalysisDetectionStatus.Visibility = Visibility.Collapsed;
            UpdateDolbyVisionWarning(a);
            return;
        }
        if (_currentModule == "Injector")
        {
            AnalysisDetectionStatus.Inlines.Clear();
            AnalysisDetectionStatus.Visibility = Visibility.Collapsed;
            UpdateDolbyVisionWarning(a);
            return;
        }
        if (_currentModule == "Hybrid")
        {
            AnalysisDetectionStatus.Inlines.Clear();
            AnalysisDetectionStatus.Visibility = Visibility.Collapsed;
            if (IsHybridProfile5(a)) ShowHybridProfile5Warning(); else UpdateDolbyVisionWarning(a);
            return;
        }
        if (_currentModule == "MediaInfo")
        {
            RenderCompactDynamicRangeBadges(a);
            int.TryParse(a.RpuProfile, out int profile);
            string summary = DemuxPanel.FormatVideoSummary(a, profile, a.HasDolbyVision && profile > 0,
                a.DetectedFormat.Contains("HDR10+", StringComparison.OrdinalIgnoreCase));
            MediaInfoSourceBadges.Inlines.Clear();
            DetectedValueBadges.Render(MediaInfoSourceBadges, summary);
            MediaInfoSourceBadges.Visibility = MediaInfoSourceBadges.Inlines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateMkvToMp4SourceFrame();
            AnalysisDetectionStatus.Inlines.Clear();
            AnalysisDetectionStatus.Visibility = Visibility.Collapsed;
            UpdateDolbyVisionWarning(a);
            return;
        }
        var detections = new List<string>();
        string baseHdr = a.DetectedFormat;
        int dvSeparator = baseHdr.IndexOf(" & Dolby Vision", StringComparison.OrdinalIgnoreCase);
        if (dvSeparator >= 0) baseHdr = baseHdr[..dvSeparator];
        if (baseHdr.Contains("HDR10+", StringComparison.OrdinalIgnoreCase)) detections.Add(DemuxPanel.Hdr10PlusBadgeText(baseHdr));
        else if (baseHdr.Contains("HDR10", StringComparison.OrdinalIgnoreCase)) detections.Add("HDR10");
        else if (baseHdr.Contains("HLG", StringComparison.OrdinalIgnoreCase)) detections.Add("HLG");
        else if (a.HasPqSignal && !a.IsEnhancementLayer) detections.Add("PQ");
        if (a.DolbyVisionProfile.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase))
            detections.Add("Dolby Vision " + a.DolbyVisionProfile);
        else if (a.DolbyVisionProfile.Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase))
            detections.Add(a.DolbyVisionProfile);
        AnalysisDetectionStatus.Inlines.Clear();
        AnalysisDetectionStatus.Visibility = Visibility.Visible;
        if (baseHdr.Equals("SDR", StringComparison.OrdinalIgnoreCase)) detections.Add("SDR");
        RenderDetectionBadges(detections, a);
        UpdateDolbyVisionWarning(a);
    }

    private bool RenderModuleResults()
    {
        if (_finishedStatusModule == _currentModule) return true;
        if (_currentModule is not ("Hybrid" or "Injector" or "Generator") ||
            _activeOperationCount != 0 || L5CurrentVideo() is not { } video ||
            !File.Exists(InputPath.Text.Trim())) return false;
        if (GetModuleCutInputs() is { } pair && _moduleCutJobs.TryGetValue(pair.Key, out var job) && !job.IsCompleted)
            return true;

        SetMediaInfoFooterCompleted(true);
        ReadyBadge.Visibility = RpuProgressBar.Visibility = AnalysisStagesPanel.Visibility = Visibility.Collapsed;
        ReadyBadge.Text = RpuProgressText.Text = StatusProgressText.Text = WorkflowInfoText.Text = string.Empty;
        ReadyBadge.ToolTip = null;
        RpuProgressBar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
        RpuProgressBar.IsIndeterminate = false;
        RpuProgressBar.Value = 0;
        RenderVideoDetection(video);
        ActiveAreaVisualPanel.Visibility = ActiveAreaMismatchNotice.Visibility = Visibility.Collapsed;
        if (video.DetectedAreaValues is not null)
        {
            if (_currentModule == "Generator" && !GeneratorHdrMode) RefreshGeneratorL5Visual();

            else UpdateActiveAreaVisual(video);
        }
        CompletedLetterboxPanel.Visibility = ActiveAreaVisualPanel.Visibility;
        RefreshSceneCutStatus();
        return true;
    }
}
