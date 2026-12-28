#if DDVT_BADGE_PREVIEW
using System.Windows;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private bool ShowBadgeCombinationPreview(string key)
    {
        if (Environment.GetEnvironmentVariable("DDVT_BADGE_COMBINATIONS") != "1") return false;
        if (key is not ("Injector" or "Hybrid" or "Demuxer" or "Generator")) return false;
        const string first = "3840 × 2160    ·    HEVC    ·    HDR10+";
        const string second = "23.976 FPS    ·    1444 Frames";
        string warning = T("Please select a supported input ({0}).", "MKV / MP4");
        PreviewSourceBadges.Visibility = PreviewSourceArea.Visibility = Visibility.Collapsed;
        InjectorSummary.Visibility = InjectorSourceArea.Visibility = Visibility.Collapsed;
        InjectorRpuSummary.Visibility = InjectorRpuAreaSummary.Visibility = InjectorHdrSummary.Visibility = Visibility.Collapsed;
        HybridSourceVideoSummary.Visibility = HybridSourceArea.Visibility = Visibility.Collapsed;
        HybridSourceSummary.Visibility = HybridRpuAreaSummary.Visibility = Visibility.Collapsed;
        SetInputWarning(SourceInputWarning, null);
        SetInputWarning(HybridSourceWarning, null);
        SetInputWarning(InjectorRpuWarning, null);
        SetInputWarning(InjectorHdrWarning, null);
        if (key == "Injector")
        {
            SetInputWarning(SourceInputWarning, warning, allowFolder: true);
            RenderInjectorSourceBadges(first);
            InjectorSummary.Visibility = Visibility.Visible;
            DetectedValueBadges.Render(InjectorSourceArea, second);
            InjectorSourceArea.Visibility = Visibility.Visible;
        }
        else if (key == "Hybrid")
        {
            SetInputWarning(SourceInputWarning, warning, allowFolder: true);
            DetectedValueBadges.Render(HybridSourceVideoSummary, first);
            HybridSourceVideoSummary.Visibility = Visibility.Visible;
        }
        else if (key == "Demuxer") SetInputWarning(SourceInputWarning, warning, allowFolder: true);
        else
        {
            DetectedValueBadges.Render(PreviewSourceBadges, first);
            DetectedValueBadges.Render(PreviewSourceArea, second);
            PreviewSourceBadges.Visibility = PreviewSourceArea.Visibility = Visibility.Visible;
        }
        SharedInputFrame.Visibility = Visibility.Visible;
        UpdateMkvToMp4SourceFrame();
        return true;
    }

    // Test-only samples in each module's source area.
    private void ShowModuleInputBadgePreview(string key)
    {
        if (_currentModule == key && ShowBadgeCombinationPreview(key)) return;
        if (Environment.GetEnvironmentVariable("DDVT_PREVIEW_CLEAN") == "1") return;
        if (_currentModule != key || key is not ("Injector" or "Hybrid" or "Demuxer" or "Generator" or "Remover" or "MKVtoMP4" or "MediaInfo")) return;
        if (key == "MediaInfo" && Environment.GetEnvironmentVariable("DDVT_BLRAY_INFO_PREVIEW") == "1")
        {
            SetInputWarning(SourceInputWarning, null);
            InvalidBluRayFolderInfo.Visibility = Visibility.Collapsed;
            DetectedValueBadges.Render(MediaInfoSourceBadges, "3840 × 2160    ·    HEVC    ·    HDR10+    ·    23.976 FPS");
            MediaInfoSourceBadges.Visibility = Visibility.Visible;
            SharedInputFrame.Visibility = Visibility.Visible;
            return;
        }
        if (Environment.GetEnvironmentVariable("DDVT_INFO_ONLY_PREVIEW") == "1")
        {
            ShowInfoOnlyPreview(key);
            return;
        }
        if (Environment.GetEnvironmentVariable("DDVT_WARNING_ONLY_PREVIEW") == "1")
        {
            ShowWarningsOnlyPreview(key);
            return;
        }
        PreviewSourceArea.Visibility = Visibility.Collapsed;
        const string sample = "3840 × 2160    ·    HEVC    ·    HDR10+    ·    23.976 FPS";
        string warning = T("Please select a supported input ({0}).", "MKV / MP4");
        if (key == "Hybrid")
        {
            PreviewSourceBadges.Visibility = Visibility.Collapsed;
            SetInputWarning(SourceInputWarning, warning, allowFolder: true);
            DetectedValueBadges.Render(HybridSourceVideoSummary, sample);
            HybridSourceVideoSummary.Visibility = Visibility.Visible;
            DetectedValueBadges.Render(HybridSourceArea, T("Active Area") + ": 0 / 0 / 0 / 0 px");
            HybridSourceArea.Visibility = Visibility.Visible;
            SetInputWarning(HybridSourceWarning, warning, allowFolder: true);
            DetectedValueBadges.Render(HybridSourceSummary, "Dolby Vision Profile 8    ·    23.976 FPS    ·    1444 Frames");
            HybridSourceSummary.Visibility = Visibility.Visible;
            DetectedValueBadges.Render(HybridRpuAreaSummary, T("RPU Active Area") + ": 0 / 0 / 0 / 0 px");
            HybridRpuAreaSummary.Visibility = Visibility.Visible;
            UpdateMkvToMp4SourceFrame();
        }
        else
        {
            SetInputWarning(SourceInputWarning, warning, allowFolder: true);
            if (key == "Injector") PreviewSourceBadges.Visibility = Visibility.Collapsed;
            else
            {
                DetectedValueBadges.Render(PreviewSourceBadges, sample);
                PreviewSourceBadges.Visibility = Visibility.Visible;
                if (key == "Demuxer")
                {
                    DetectedValueBadges.Render(PreviewSourceArea, T("Active Area") + ": 0 / 0 / 0 / 0 px");
                    PreviewSourceArea.Visibility = Visibility.Visible;
                    Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() =>
                    {
                        var line = MkvToMp4WarningInfoDivider;
                        var p = line.TranslatePoint(new Point(line.ActualWidth, 0), this);
                        var grid = SharedInputGrid.TranslatePoint(new Point(SharedInputGrid.ActualWidth, 0), this);
                        System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ddvt-demux-line.txt"),
                            $"margin={line.Margin}; width={line.ActualWidth}; right={p.X}; gridRight={grid.X}; difference={grid.X-p.X}");
                    }));
                }
            }
            SharedInputFrame.Visibility = Visibility.Visible;
            UpdateMkvToMp4SourceFrame();
        }
        StatusFooter_OverflowChanged(null, true);
    }
    private void ShowInfoOnlyPreview(string key)
    {
        const string sample = "3840 × 2160";
        SetInputWarning(SourceInputWarning, null);
        PreviewSourceArea.Visibility = Visibility.Collapsed;
        InjectorSourceArea.Visibility = InjectorRpuAreaSummary.Visibility = Visibility.Collapsed;
        HybridSourceArea.Visibility = HybridRpuAreaSummary.Visibility = Visibility.Collapsed;
        if (key == "Injector")
        {
            PreviewSourceBadges.Visibility = Visibility.Collapsed;
            RenderInjectorSourceBadges(sample);
            InjectorSummary.Visibility = Visibility.Visible;
            SetInputWarning(InjectorRpuWarning, null);
            SetInputWarning(InjectorHdrWarning, null);
            DetectedValueBadges.Render(InjectorRpuSummary, "Dolby Vision Profile 8");
            InjectorRpuSummary.Visibility = Visibility.Visible;
            DetectedValueBadges.Render(InjectorHdrSummary, "HDR10+ Profile A");
            InjectorHdrSummary.Visibility = Visibility.Visible;
        }
        else if (key == "Hybrid")
        {
            PreviewSourceBadges.Visibility = Visibility.Collapsed;
            SetInputWarning(HybridSourceWarning, null);
            DetectedValueBadges.Render(HybridSourceVideoSummary, sample);
            HybridSourceVideoSummary.Visibility = Visibility.Visible;
            DetectedValueBadges.Render(HybridSourceSummary, "Dolby Vision Profile 8");
            HybridSourceSummary.Visibility = Visibility.Visible;
        }
        else
        {
            DetectedValueBadges.Render(PreviewSourceBadges, sample);
            PreviewSourceBadges.Visibility = Visibility.Visible;
        }
        UpdateMkvToMp4SourceFrame();
    }

    private void ShowWarningsOnlyPreview(string key)
    {
        string warning = T("Please select a supported input ({0}).", "MKV / MP4");
        PreviewSourceBadges.Visibility = PreviewSourceArea.Visibility = Visibility.Collapsed;
        InjectorSummary.Visibility = InjectorSourceArea.Visibility = Visibility.Collapsed;
        InjectorRpuSummary.Visibility = InjectorRpuAreaSummary.Visibility = Visibility.Collapsed;
        InjectorHdrSummary.Visibility = Visibility.Collapsed;
        HybridSourceVideoSummary.Visibility = HybridSourceArea.Visibility = Visibility.Collapsed;
        HybridSourceSummary.Visibility = HybridRpuAreaSummary.Visibility = Visibility.Collapsed;
        SetInputWarning(SourceInputWarning, warning, allowFolder: true);
        if (key == "Hybrid") SetInputWarning(HybridSourceWarning, warning, allowFolder: true);
        if (key == "Injector")
        {
            SetInputWarning(InjectorRpuWarning, T("Please select a supported input ({0}).",
                "Dolby Vision · BIN / HEVC / H265 / XML"));
            SetInputWarning(InjectorHdrWarning, T("Please select a supported input ({0}).", "HDR10+ · JSON"));
        }
        UpdateMkvToMp4SourceFrame();
    }

    // Test-build only. Uses the real Injector badge and warning controls.
    private void ShowInjectorBadgePreview()
    {
        if (_currentModule != "Injector") return;
        if (ShowBadgeCombinationPreview("Injector")) return;
        if (Environment.GetEnvironmentVariable("DDVT_PREVIEW_CLEAN") == "1") return;
        if (Environment.GetEnvironmentVariable("DDVT_INFO_ONLY_PREVIEW") == "1") { ShowInfoOnlyPreview("Injector"); return; }
        if (Environment.GetEnvironmentVariable("DDVT_WARNING_ONLY_PREVIEW") == "1") { ShowWarningsOnlyPreview("Injector"); return; }

        RenderInjectorSourceBadges(
            "3840 × 2160    ·    HEVC    ·    Display P3    ·    HDR10+    ·    23.976 (24000/1001) FPS    ·    78607 Frames");
        InjectorSummary.Visibility = Visibility.Visible;
        DetectedValueBadges.Render(InjectorSourceArea, T("Active Area") + ": 0 / 0 / 0 / 0 px");
        InjectorSourceArea.Visibility = Visibility.Visible;
        SetInputWarning(SourceInputWarning, T("Please select a supported input ({0}).", "MKV / MP4"));
        DetectedValueBadges.Render(InjectorRpuSummary,
            "Dolby Vision Profile 8    ·    23.976 FPS    ·    1444 Frames");
        InjectorRpuSummary.Visibility = Visibility.Visible;
        DetectedValueBadges.Render(InjectorHdrSummary, "HDR10+ Profile A");
        InjectorHdrSummary.Visibility = Visibility.Visible;

        SetInputWarning(InjectorRpuWarning, T("Please select a supported input ({0}).",
            "Dolby Vision · BIN / HEVC / H265 / XML"));
        SetInputWarning(InjectorHdrWarning, T("Please select a supported input ({0}).", "HDR10+ · JSON"));
        UpdateMkvToMp4SourceFrame();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            var lines = new System.Collections.Generic.List<string>();
            foreach (var row in new[] { InjectorSummary, InjectorSourceArea })
            {
                lines.Add($"{row.Name}: size={row.ActualWidth},{row.ActualHeight} padding={row.Padding}");
                foreach (var inline in row.Inlines.OfType<System.Windows.Documents.InlineUIContainer>())
                {
                    if (inline.Child is not FrameworkElement badge) continue;
                    try
                    {
                        var bounds = badge.TransformToAncestor(this).TransformBounds(new Rect(badge.RenderSize));
                        lines.Add($"  bounds={bounds} margin={badge.Margin}");
                    }
                    catch (InvalidOperationException) { }
                }
            }
            System.IO.File.WriteAllLines(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ddvt-badge-geometry.txt"), lines);
        }));
    }
}
#endif
