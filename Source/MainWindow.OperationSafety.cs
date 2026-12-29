using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Processes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private CancellationTokenSource? _operationCancellation;
    private readonly Dictionary<UIElement, (bool Enabled, double Opacity)> _temporarilyDisabledInputs = [];
    private bool _sourceChangesLocked;

    private void SetProcessingInteractionLock(bool locked)
    {
        _sourceChangesLocked = locked;
        if (!locked)
        {
            foreach (var (input, state) in _temporarilyDisabledInputs)
            {
                if (state.Enabled) input.SetCurrentValue(UIElement.IsEnabledProperty, true);
                input.SetCurrentValue(UIElement.OpacityProperty, state.Opacity);
            }
            _temporarilyDisabledInputs.Clear();
            return;
        }

        // Only fields inside the outlined input grids are locked.
        var visited = new HashSet<DependencyObject>();
        var frames = new HashSet<Grid>();
        void FindFrames(DependencyObject node)
        {
            if (!visited.Add(node)) return;
            if (node is SteppedInputOutline { TargetGrid: { } grid }) frames.Add(grid);
            foreach (object child in LogicalTreeHelper.GetChildren(node))
                if (child is DependencyObject dependency) FindFrames(dependency);
        }
        FindFrames(ModuleScroll);
        visited.Clear();
        void DimInput(UIElement input)
        {
            if (!_temporarilyDisabledInputs.TryAdd(input, (input.IsEnabled, input.Opacity))) return;
            if (input.IsEnabled) input.SetCurrentValue(UIElement.IsEnabledProperty, false);
            input.SetCurrentValue(UIElement.OpacityProperty, input.Opacity * 0.55);
        }
        void LockFields(DependencyObject node)
        {
            if (!visited.Add(node)) return;
            if (node is UIElement input && input is TextBox or Button)
            {
                DimInput(input);
                return;
            }
            foreach (object child in LogicalTreeHelper.GetChildren(node))
                if (child is DependencyObject dependency) LockFields(dependency);
        }
        foreach (var frame in frames) LockFields(frame);
        // Pickers and reset buttons can sit beside, rather than inside, an
        // outlined input grid. They must not change a source during processing.
        void LockResetButtons(DependencyObject node)
        {
            if (node is FileResetButton reset) DimInput(reset);
            foreach (object child in LogicalTreeHelper.GetChildren(node))
                if (child is DependencyObject dependency) LockResetButtons(dependency);
        }
        LockResetButtons(ModuleScroll);
        LockResetButtons(HomeSourceFileResetButton);
        LockResetButtons(ModuleSourceFileResetButton);
        foreach (var picker in new UIElement[] { HomeBrowseButton, BrowseButton, HybridBrowse,
            HybridBrowseFolder, BrowseRemoverFolder, BrowseRpuButton, BrowseHdrButton,
            GenSceneBrowse, InjectorCustomBrowse, BrowseOutputButton, HybridSourceFolder,
            HybridBrowseOutput, HybridOutputFolder, GenTrimBrowse, GenOriginalBrowse,
            GenOutputBrowse, GenOutputFolder, HdrLabOutputBrowse, HdrLabOutputFolder,
            ClearButton, HybridReset, InjectorResetButton, MediaInfoResetButton })
        {
            DimInput(picker);
        }
    }
    private bool CheckOperationSpace(IEnumerable<string> outputs, params string?[] inputs) =>
        CheckOperationSpaceForVideo(outputs, null, inputs);

    private bool CheckOperationSpaceForVideo(IEnumerable<string> outputs, VideoAnalysisResult? videoAnalysis, params string?[] inputs)
    {
        string? source = inputs.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));
        if (source is null) return true;
        try
        {
            var analysis = videoAnalysis ?? (_currentModule == "Generator" ? _generatorVideo : (_currentModule is "Remover" or "MKVtoMP4") ? _removalVideoForSpace : _injectorVideo ?? _currentVideoAnalysis ?? _videoSession.Result);
            long video = DiskSpaceCheck.VideoBytes(source, analysis);
            long sourceSize = new FileInfo(source).Length;
            string[] targets = outputs.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            // Container outputs retain audio and subtitles. Elementary streams use
            // video size. Metadata and plots use a bounded estimate where possible.
            long Estimate(string path)
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                return ext switch
                {
                    ".mkv" or ".mp4" or ".m2ts" or ".ts" => checked(sourceSize + (long)Math.Ceiling(video * .10)),
                    ".hevc" or ".h265" or ".265" or ".h264" => checked((long)Math.Ceiling(video * 1.10)),
                    ".png" => 32L * 1024 * 1024,
                    ".txt" or ".xml" or ".json" or ".bin" => Math.Min(sourceSize, Math.Max(64L * 1024 * 1024, video / 10)),
                    _ => sourceSize
                };
            }
            // Check each destination with its own estimate; include the temp
            // reserve on the same volume in every check.
            long tempVideo = _currentModule == "Demuxer" && targets.Length > 0 &&
                (Path.GetExtension(source).ToLowerInvariant() is ".mkv" or ".mp4" || (Demux.Options.Bl && Demux.Options.Rpu && !Path.GetExtension(source).Equals(".hevc", StringComparison.OrdinalIgnoreCase)))
                ? checked(video * 2) : video;
            if (_currentModule == "Generator" && analysis != null && targets.Length > 0)
            {
                // ProRes HQ intermediate, approximately 4 bits per pixel per frame.
                var size = System.Text.RegularExpressions.Regex.Match(analysis.Resolution, @"(\d+)\s*×\s*(\d+)");
                if (size.Success && long.TryParse(analysis.FrameCount, out long frames))
                    tempVideo = Math.Max(tempVideo, checked(frames * int.Parse(size.Groups[1].Value) * int.Parse(size.Groups[2].Value) / 2));
            }
            if (IsMKVtoMP4 && FakeProfile.IsChecked == true) tempVideo = checked(video * 2);
            if (IsMKVtoMP4 && analysis is not null &&
                (analysis.RpuProfile == "7" || analysis.DolbyVisionProfile.StartsWith("Profile 7", StringComparison.OrdinalIgnoreCase)))
                // Layer extraction, optional interleaving and the MP4 staging files coexist.
                tempVideo = Math.Max(tempVideo, checked(video * 4 + sourceSize));
            var insufficient = DiskSpaceCheck.Insufficient(tempVideo, 0, Array.Empty<string>());
            if (insufficient is null && targets.Length > 0)
                insufficient = DiskSpaceCheck.InsufficientOutputs(tempVideo, targets.Select(p => (p, Estimate(p))));
            if (insufficient is null) return true;
            var issue = insufficient.Value;
            ToolMessageDialog.Show(this, "⚠ " + T("There is not enough free disk space to start this operation.\n\nLocation: {0}\nRequired: {1}\nAvailable: {2}\n\nFree up space or choose another output location and try again.",
                issue.Path, FormatBytes(issue.Required), FormatBytes(issue.Available)),
                T("Insufficient disk space"), ToolMessageKind.Warning);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OverflowException or ArgumentException)
        {
            ToolMessageDialog.Show(this, "⚠ " + T("The free disk space could not be determined. Check access to the temporary and output folders before starting the operation."),
                T("Disk space check"), ToolMessageKind.Warning);
            return false;
        }
    }

    private static string FormatBytes(ulong bytes) => $"{bytes / 1073741824.0:N2} GiB";

    private Action CaptureOperationStatus()
    {
        var footer = CaptureMediaInfoFooter();
        bool finalized = _analysisFooterFinalized;
        var blocks = new[] { DolbyVisionProfile5Notice, ActiveAreaMismatchNotice,
            ActiveAreaTopLabel, ActiveAreaBottomLabel, ActiveAreaLeftLabel, ActiveAreaRightLabel,
            SceneCutStatusTitle, SceneCutStatusDetails,
            WorkflowInfoText, GlobalStatus, ModuleStatus };
        var values = blocks.Select(b => (Block: b, b.Text, b.Foreground, b.Visibility)).ToArray();
        var inlines = AnalysisDetectionStatus.Inlines.ToArray();
        var detectionBrush = AnalysisDetectionStatus.Foreground;
        int infoRow = System.Windows.Controls.Grid.GetRow(WorkflowInfoText);
        int infoSpan = System.Windows.Controls.Grid.GetRowSpan(WorkflowInfoText);
        var sceneVisibility = SceneCutStatusPanel.Visibility;
        var sceneTooltip = SceneCutStatusPanel.ToolTip;
        var border = ActiveAreaVisualBorder;
        var geometry = (border.Width, border.Height, border.BorderBrush, border.Background);
        var columns = ActiveAreaShadeGrid.ColumnDefinitions.Select(c => c.Width).ToArray();
        var rows = ActiveAreaShadeGrid.RowDefinitions.Select(r => r.Height).ToArray();
        var shades = new[] { ActiveAreaTopShade, ActiveAreaBottomShade, ActiveAreaLeftShade, ActiveAreaRightShade }
            .Select(b => (Border: b, b.Visibility, b.Background)).ToArray();
        var restoreOverlay = RpuAreaOverlayVisual.CaptureAreas();
        return () =>
        {
            RestoreMediaInfoFooter(footer);
            border.Width = geometry.Width; border.Height = geometry.Height;
            border.BorderBrush = geometry.BorderBrush; border.Background = geometry.Background;
            for (int i = 0; i < columns.Length; i++) ActiveAreaShadeGrid.ColumnDefinitions[i].Width = columns[i];
            for (int i = 0; i < rows.Length; i++) ActiveAreaShadeGrid.RowDefinitions[i].Height = rows[i];
            foreach (var shade in shades) { shade.Border.Visibility = shade.Visibility; shade.Border.Background = shade.Background; }
            restoreOverlay();
            _analysisFooterFinalized = finalized;
            foreach (var v in values)
            {
                v.Block.Text = v.Text;
                v.Block.Foreground = v.Foreground;
                v.Block.Visibility = v.Visibility;
            }
            AnalysisDetectionStatus.Inlines.Clear();
            foreach (var inline in inlines) AnalysisDetectionStatus.Inlines.Add(inline);
            AnalysisDetectionStatus.Foreground = detectionBrush;
            System.Windows.Controls.Grid.SetRow(WorkflowInfoText, infoRow);
            System.Windows.Controls.Grid.SetRowSpan(WorkflowInfoText, infoSpan);
            SceneCutStatusPanel.Visibility = sceneVisibility;
            SceneCutStatusPanel.ToolTip = sceneTooltip;
        };
    }

    private OperationCancellation BeginCancelableOperation()
    {
        _sceneCancelButtonOwned = false;
        var restoreStatus = CaptureOperationStatus();
        var module = _currentModule;
        var input = InputPath.Text;
        var source = new CancellationTokenSource();
        _operationCancellation = source;
        CompletedLetterboxPanel.Visibility = Visibility.Collapsed;
        ActiveAreaVisualPanel.Visibility = Visibility.Collapsed;
        CancelOperationButton.Content = "■";
        CancelOperationButton.ToolTip = T("Cancel");
        CancelOperationButton.Visibility = Visibility.Visible;
        CancelOperationButton.IsEnabled = true;
        SetProcessingInteractionLock(true);
        return new OperationCancellation(source, module, () =>
        {
            if (_operationCancellation != source) return;
            _operationCancellation = null;
            SetProcessingInteractionLock(false);
            QueueIdleBadge();
            CancelOperationButton.Visibility = Visibility.Collapsed;
            UpdateSceneCutCancelButton();
            if (source.IsCancellationRequested)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_operationCancellation is null && _currentModule == module && InputPath.Text == input)
                        if (!RenderModuleResults()) restoreStatus();
                }));
        });
    }

    private sealed class OperationCancellation(CancellationTokenSource source, string module, Action onDispose) : IDisposable
    {
        public string Module => module;
        public CancellationToken Token => source.Token;
        public void Dispose() { onDispose(); source.Dispose(); }
    }

    private void CancelOperation_Click(object sender, RoutedEventArgs e)
    {
        if (CancelModuleSceneCuts()) return;
        CancelOperationButton.IsEnabled = false;
        if (sender is System.Windows.Controls.Button button) button.IsEnabled = false;
        _operationCancellation?.Cancel();
        if (_currentModule == "Demuxer") _demuxCancellation?.Cancel();
        SetMediaInfoProgressBadge(T("Cancelling …"));
    }
}

