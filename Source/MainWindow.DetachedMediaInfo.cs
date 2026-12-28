using System.Windows;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Media;
using System.Windows.Controls;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private void RenderCompactDynamicRangeBadges(VideoAnalysisResult video)
    {
        CompactDynamicRangeBadges.Inlines.Clear();
        string format = video.DetectedFormat + " " + video.HdrFormat;
        if (format.Contains("HDR10+", StringComparison.OrdinalIgnoreCase))
            DetectedValueBadges.Add(CompactDynamicRangeBadges.Inlines,
                DemuxPanel.Hdr10PlusBadgeText(format), DetectedValueBadges.Green);
        if (video.HasDolbyVision)
        {
            int.TryParse(video.RpuProfile, out int profile);
            string label = video.DolbyVisionProfile.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase) || profile > 0
                ? DemuxPanel.DolbyVisionBadgeText(video, profile) : "Dolby Vision";
            DetectedValueBadges.Add(CompactDynamicRangeBadges.Inlines,
                label, DetectedValueBadges.Green);
        }
        CompactDynamicRangeBadges.Visibility = CompactDynamicRangeBadges.Inlines.Count > 0
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CompactMediaInfoHeader_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (CompactDynamicRangeHost is null) return;
        bool stacked = e.NewSize.Width < 620;
        Grid.SetRow(CompactDynamicRangeHost, stacked ? 1 : 0);
        Grid.SetColumn(CompactDynamicRangeHost, stacked ? 0 : 1);
        Grid.SetColumnSpan(CompactDynamicRangeHost, stacked ? 3 : 1);
    }

    private int _mediaInfoReportGeneration;

    private async Task RefreshLocalizedMediaInfoReportAsync(string path, string nativeReport)
    {
        int generation = ++_mediaInfoReportGeneration;
        string? language = MediaInfoReportLanguage.SelectedCode;
        if (language is null)
        {
            AnalysisResults.Text = nativeReport;
            return;
        }
        AnalysisResults.Text = string.Empty;
        bool IsCurrent() => generation == _mediaInfoReportGeneration && _currentModule == "MediaInfo" &&
            string.Equals(InputPath.Text.Trim(), path, StringComparison.OrdinalIgnoreCase) &&
            MediaInfoReportLanguage.SelectedCode == language;
        try
        {
            using var access = BluRayIsoMounts.Acquire(path);
            string? report = await MediaInfoReportLanguage.ReadAsync(access.Path, language, CancellationToken.None);
            if (IsCurrent())
                AnalysisResults.Text = string.IsNullOrWhiteSpace(report) ? nativeReport : report;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Net.Http.HttpRequestException or
                                   TaskCanceledException or DllNotFoundException or
                                   BadImageFormatException or EntryPointNotFoundException)
        {
            if (IsCurrent()) AnalysisResults.Text = nativeReport;
        }
    }

    private sealed record MediaInfoViewState(Rect Bounds, WindowState State, double MinWidth, double MinHeight);
    private MediaInfoViewState? _mediaInfoViewState;

    private void DetachMediaInfo_Click(object sender, RoutedEventArgs e)
    {
        if (_mediaInfoViewState is not null) RestoreFullMediaInfoView();
        else EnterCompactMediaInfoView();
    }

    private void EnterCompactMediaInfoView(bool allowEmpty = false)
    {
        if (_mediaInfoViewState is not null || (!allowEmpty && string.IsNullOrWhiteSpace(AnalysisResults.Text))) return;
        Rect bounds = WindowState == WindowState.Normal
            ? new Rect(double.IsFinite(Left) ? Left : (SystemParameters.WorkArea.Left + (SystemParameters.WorkArea.Width - Width) / 2),
                double.IsFinite(Top) ? Top : (SystemParameters.WorkArea.Top + (SystemParameters.WorkArea.Height - Height) / 2),
                ActualWidth > 0 ? ActualWidth : Width, ActualHeight > 0 ? ActualHeight : Height)
            : RestoreBounds;
        _mediaInfoViewState = new(bounds, WindowState, MinWidth, MinHeight);
        MainBrandHeader.Visibility = MainWorkspace.Visibility = Visibility.Collapsed;
        CompactMediaInfoTitle.Text = T("MediaInfo");
        CompactVideoLabel.Text = "○  " + T("VIDEO");
        CompactRpuLabel.Text = "○  " + T("RPU");
        CompactVideoBadge.Background = CompactRpuBadge.Background = DdvtPalette.Get("ClearSurface");
        CompactRestoreButton.ToolTip = OptionTooltips.Text("CompactRestoreButton");
        CompactMediaInfoView.Visibility = Visibility.Visible;
        SetCompactWindowCorners(true);
        if (_commandLineMediaInfoPending)
        {
            SetCompactStep(0, false, false);
            CompactAnalysisProgress.IsIndeterminate = true;
            CompactAnalysisStatus.Visibility = Visibility.Visible;
        }
        WindowState = WindowState.Normal;
        MinWidth = 660; MinHeight = 420;
        Width = 760; Height = 1000;
        Left = Math.Clamp(bounds.Left + (bounds.Width - Width) / 2,
            SystemParameters.VirtualScreenLeft, Math.Max(SystemParameters.VirtualScreenLeft,
                SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width));
        Top = Math.Clamp(bounds.Top + (bounds.Height - Height) / 2,
            SystemParameters.VirtualScreenTop, Math.Max(SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height));
    }

    private void RestoreFullMediaInfoView()
    {
        if (_mediaInfoViewState is not { } state) return;
        _mediaInfoViewState = null;
        SetCompactWindowCorners(false);
        CompactMediaInfoView.Visibility = CompactAnalysisStatus.Visibility = Visibility.Collapsed;
        MainBrandHeader.Visibility = MainWorkspace.Visibility = Visibility.Visible;
        WindowState = WindowState.Normal;
        MinWidth = state.MinWidth; MinHeight = state.MinHeight;
        Left = state.Bounds.Left; Top = state.Bounds.Top;
        Width = state.Bounds.Width; Height = state.Bounds.Height;
        WindowState = state.State;
        if (_currentModule == "MediaInfo")
        {
            BrowseButton.Content = T("File …");
            ClearButton.Content = T("Reset");
        }
        UpdateDetachMediaInfoButton();
    }

    private void UpdateCompactAnalysisProgress(DDVT.Toolset.Core.Analysis.AnalysisUpdate update)
    {
        if (_mediaInfoViewState is null || !_commandLineMediaInfoPending ||
            !string.Equals(update.Path, InputPath.Text.Trim(), StringComparison.OrdinalIgnoreCase)) return;
        if (update.Kind is DDVT.Toolset.Core.Analysis.AnalysisKind.Video or DDVT.Toolset.Core.Analysis.AnalysisKind.Rpu)
            SetCompactStep(update.Kind == DDVT.Toolset.Core.Analysis.AnalysisKind.Video ? 0 : 1, update.Finished, update.Failed);
        if (update.Kind == DDVT.Toolset.Core.Analysis.AnalysisKind.Rpu && update.Skipped)
        {
            CompactRpuLabel.Text = "○  " + T("RPU");
            CompactRpuLabel.Foreground = CompactRpuBadge.BorderBrush = DdvtPalette.Get("TextMuted");
            CompactRpuBadge.Background = DdvtPalette.Get("ClearSurface");
        }
        if (!update.Finished)
        {
            CompactAnalysisStatus.Visibility = Visibility.Visible;
            CompactAnalysisProgress.IsIndeterminate = update.Progress is null;
            CompactAnalysisProgress.Value = update.Progress ?? 0;
            if (update.Progress is null)
            {
                var label = update.Kind == DDVT.Toolset.Core.Analysis.AnalysisKind.Video ? CompactVideoLabel : CompactRpuLabel;
                label.Text = "●  " + AnalysisKindText(update.Kind);
            }
        }
    }

    private void SetCompactStep(int step, bool finished, bool failed)
    {
        var label = step == 0 ? CompactVideoLabel : CompactRpuLabel;
        var badge = step == 0 ? CompactVideoBadge : CompactRpuBadge;
        string name = step == 0 ? T("VIDEO") : T("RPU");
        label.Text = (failed ? "!  " : finished ? "✓  " : "●  ") + name;
                var key = failed ? "WarningText" : finished ? "SuccessText" : "Accent";
        label.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, key);
        badge.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, key);
        badge.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty,
            failed ? "WarningBackground" : finished ? "SuccessBackground" : "ActiveStatusBackground");
    }
    private void CompactReportChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(AnalysisResults.Text))
            CompactAnalysisStatus.Visibility = Visibility.Collapsed;
    }

    private void UpdateDetachMediaInfoButton()
    {
        if (DetachMediaInfoButton is null) return;
        DetachMediaInfoButton.ToolTip = OptionTooltips.Text("DetachMediaInfoButton");
        DetachMediaInfoButton.IsEnabled = !string.IsNullOrWhiteSpace(AnalysisResults.Text);
    }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private void SetCompactWindowCorners(bool compact)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)) return;
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        int preference = compact ? 2 : 0;
        DwmSetWindowAttribute(handle, 33, ref preference, sizeof(int));
    }}
