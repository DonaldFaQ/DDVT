using DDVT.Toolset.Core.Analysis;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace DDVT.Toolset;

public partial class MainWindow
{


    private void FitFooterDetectionBadges()
    {
        foreach (var inline in AnalysisDetectionStatus.Inlines.OfType<InlineUIContainer>())
            if (inline.Child is Border badge)
                badge.Margin = new Thickness(InfoBadgeMetrics.Standard.Spacing / 2, 0,
                    InfoBadgeMetrics.Standard.Spacing / 2, 0);
    }

    private static bool IsExplicitSdr(VideoAnalysisResult analysis)
    {
        var fields = analysis.VideoTracks.FirstOrDefault()?.Fields;
        string transfer = fields?.GetValueOrDefault("transfer_characteristics", "") ?? "";
        return VideoAnalyzer.IsSdrTransfer(transfer);
    }

    private void ShowUnsupportedVideoWarning()
    {
        if (_commandLineMediaInfoPending)
        {
            _commandLineMediaInfoPending = false;
            Dispatcher.BeginInvoke(new Action(() => ShowCommandLineInvalidMediaInfoAndExit(_commandLineExitOnInvalidMediaInfo)));
            return;
        }
        ShowInlineUnsupportedVideoWarning();
    }

    private void ShowInlineUnsupportedVideoWarning()
    {
        string message = T("This file is not supported by DDVT and is not a valid video file.");
        SetInputWarning(_currentModule == "Home" ? HomeSourceWarning : SourceInputWarning, message);
    }

    private void SetErrorBadge()
    {
        _badgeError = true;
        ReadyBadge.Text = "⚠ " + StatusBadgeErrorText();
        ReadyBadge.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "WarningText");
        ReadyBadgeBorder.SetResourceReference(Border.BackgroundProperty, "WarningBackground");
        ReadyBadgeBorder.SetResourceReference(Border.BorderBrushProperty, "WarningBorder");
        ReadyBadge.Visibility = Visibility.Visible;
    }

    private void ResetBadgeColors()
    {
        _badgeError = false;
        if (HybridHeaderWarning is not null) HybridHeaderWarning.Visibility = Visibility.Collapsed;
        ReadyBadge.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "SuccessText");
        ReadyBadgeBorder.SetResourceReference(Border.BackgroundProperty, "SuccessBackground");
        ReadyBadgeBorder.SetResourceReference(Border.BorderBrushProperty, "SuccessBorder");
    }

    private static string WarningKey(string? text) =>
        (text ?? "").Trim().TrimStart('⚠', '\uFE0F', ' ').Trim();

    private bool HasMatchingInputWarning(string message)
    {
        string key = WarningKey(message);
        if (key.Length == 0) return false;
        TextBlock?[] warnings = [SourceInputWarning, MkvToMp4SourceWarning, HybridSourceWarning, InjectorRpuWarning,
            InjectorHdrWarning, InjectorAreaWarning, DolbyVisionProfile5Notice, ActiveAreaMismatchNotice,
            HybridManualWarning, InjectorManualWarning, GeneratorManualWarning, RemovalOutputWarning,
            HybridOutputWarning, InjectorOutputWarning, InjectorCustomWarning];
        return warnings.Any(w => w?.Visibility == Visibility.Visible && !Equals(w.Tag, "Info") &&
            string.Equals(WarningKey(w.Text), key, StringComparison.Ordinal));
    }

    private void RemoveDuplicateStatusWarning(string message)
    {
        string key = WarningKey(message);
        if (key.Length == 0) return;
        if (WorkflowInfoText is not null && string.Equals(WarningKey(WorkflowInfoText.Text), key, StringComparison.Ordinal))
        {
            WorkflowInfoText.Text = string.Empty;
            WorkflowInfoText.Visibility = Visibility.Collapsed;
        }
        if (SourceFailureMessage is not null && string.Equals(WarningKey(SourceFailureMessage.Text), key, StringComparison.Ordinal))
        {
            SourceFailureMessage.Text = string.Empty;
            SourceFailureStatus.Visibility = Visibility.Collapsed;
        }
    }
    private void ShowSessionLogHeaderWarning(string message)
    {
        HybridHeaderWarningText.Text = message.Length == 0 ? "" : "⚠ " + message.TrimStart('⚠', ' ');
        HybridHeaderWarning.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (message.Length > 0) AnalysisStatusHeaderContent.Visibility = Visibility.Visible;
    }

    private void ShowMediaInfoFailureStatus(string message)
    {
        SetMediaInfoFooterCompleted(false);
        _analysisFooterFinalized = true;
        AnalysisStatusHeaderContent.Visibility = Visibility.Visible;
        AnalysisDetectionStatus.Visibility = Visibility.Collapsed;
        AnalysisStagesPanel.Visibility = Visibility.Collapsed;
        CompletedLetterboxPanel.Visibility = Visibility.Collapsed;
        ActiveAreaVisualPanel.Visibility = Visibility.Collapsed;
        StatusProgressPanel.Visibility = Visibility.Collapsed;
        RpuProgressBar.IsIndeterminate = false;
        RpuProgressBar.Visibility = Visibility.Collapsed;
        RpuProgressText.Visibility = Visibility.Collapsed;
        StatusProgressText.Text = string.Empty;
        SetErrorBadge();
        if (IsStatusBadgeWarning(message)) ApplyStatusBadgeInfoStyle(message);
        if (_currentModule == "Hybrid" && HybridBatchView.Visibility == Visibility.Visible)
        {
            HybridHeaderWarningText.Text = "⚠ " + message.TrimStart('⚠', ' ');
            HybridHeaderWarning.Visibility = Visibility.Visible;
            ReadyBadge.Visibility = Visibility.Collapsed;
        }
        bool duplicate = (_currentModule == "Hybrid" && HybridBatchView.Visibility == Visibility.Visible) || HasMatchingInputWarning(message);
        WorkflowInfoText.Text = duplicate ? string.Empty : message;
        Grid.SetRow(WorkflowInfoText, 0);
        Grid.SetRowSpan(WorkflowInfoText, 5);
        WorkflowInfoText.VerticalAlignment = VerticalAlignment.Center;
        WorkflowInfoText.TextAlignment = TextAlignment.Left;
        WorkflowInfoText.HorizontalAlignment = HorizontalAlignment.Stretch;
        WorkflowInfoText.SetResourceReference(TextBlock.ForegroundProperty, "WarningText");
        WorkflowInfoText.Visibility = duplicate ? Visibility.Collapsed : Visibility.Visible;
    }
    private void RenderDetectionBadges(IReadOnlyList<string> detections, VideoAnalysisResult analysis)
    {
        var labels = detections.ToList();
        if (labels.Count == 0 && IsExplicitSdr(analysis)) labels.Add("SDR");
        if (VideoAnalyzer.IsUnknownVideoCodec(analysis.VideoTracks.FirstOrDefault(), analysis.Codec))
            labels.Add(T("Video codec unknown"));
        AnalysisDetectionStatus.Inlines.Clear();
        if (analysis.DetectedFormat == VideoAnalyzer.UnrecognizedFormat)
        {
            string codec = VideoAnalyzer.GetVideoCodecName(analysis.Codec);
            if (codec != "N/A") DetectedValueBadges.Add(AnalysisDetectionStatus.Inlines, codec, DetectedValueBadges.Green);
        }
        foreach (string label in labels)
        {
            bool isDolby = label.StartsWith("Dolby Vision", StringComparison.OrdinalIgnoreCase);


            DetectedValueBadges.Add(AnalysisDetectionStatus.Inlines,
                label + (isDolby && analysis.IsEnhancementLayer ? " (Enhancement Layer)" : ""), DetectedValueBadges.Green);
        }
        FitFooterDetectionBadges();
    }
}

