using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Globalization;
using DDVT.Toolset.Core.Analysis;
using static DDVT.Toolset.Core.Settings.LanguageCatalog;

namespace DDVT.Toolset;

internal sealed record HybridPairFile(string Path, VideoAnalysisResult Video)
{
    public bool Hdr10Plus => Video.DetectedFormat.Contains("HDR10+", StringComparison.OrdinalIgnoreCase);
    public bool HasMetadata => Hdr10Plus || Video.HasDolbyVision;
    public bool Hdr => Video.HasHdr10Base || Video.DetectedFormat.Contains("HDR", StringComparison.OrdinalIgnoreCase);
}

internal sealed class HybridPair
{
    public HybridPairFile Source { get; set; }
    public HybridPairFile? Donor { get; set; }
    public bool SourceMissing { get; set; } = false;
    public bool IsValid => !SourceMissing && Source.Video.RpuProfile != "5" &&
        (Source.Hdr || Source.Video.HasDolbyVision) && (Donor is null ? Source.Hdr10Plus : Donor.HasMetadata);
    public string? AreaResult { get; set; }
    public string? SceneResult { get; set; }
    public ActiveArea? MeasuredArea { get; set; }
    public ActiveArea? EditedArea { get; set; }
    public long? SceneDelay { get; set; }
    public long? ScannedDelay { get; set; }
    public List<(long Rpu, long Video)> ScannedMatches { get; set; } = [];
    public List<(long Rpu, long Video)> EditedMatches { get; set; } = [];
    public string? DvOverride { get; set; }
    public string? HdrOverride { get; set; }
    public bool OptionsExpanded { get; set; }
    public bool AreaFailed { get; set; }
    public bool SceneFailed { get; set; }
    public HybridPair(string reason, HybridPairFile source, HybridPairFile? donor = null)
    { Reason = reason; Source = source; Donor = donor; }
    public string Reason { get; set; }
    public HybridPair Copy() => new(Reason, Source, Donor) { DvOverride = DvOverride, HdrOverride = HdrOverride, OptionsExpanded = OptionsExpanded, SourceMissing = SourceMissing, AreaResult = AreaResult, SceneResult = SceneResult, MeasuredArea = MeasuredArea, EditedArea = EditedArea, SceneDelay = SceneDelay, ScannedDelay = ScannedDelay, ScannedMatches = [.. ScannedMatches], EditedMatches = [.. EditedMatches], AreaFailed = AreaFailed, SceneFailed = SceneFailed };
}

internal sealed class HybridPairingWindow : Window
{
    private readonly List<HybridPair> pairs;
    private readonly Dictionary<HybridPair, Border> pairFrames = [];
    private readonly Dictionary<Border, HybridPair> dropFrames = [];
    private Border? createPairFrame;
    private readonly Dictionary<HybridPair, FrameworkElement> dropSlots = [];
    private readonly Dictionary<Border, HybridPairFile> fileDropFrames = [];
    private System.Windows.Documents.Adorner? dropPreview;
    private FrameworkElement? previewTarget;
    private readonly List<HybridPairFile> loose;
    private readonly List<HybridPairFile> allFiles;
    private readonly List<HybridPair> automaticPairs;
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct CursorPoint { public int X; public int Y; }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out CursorPoint point);
    private Popup? dragPreview;
    private void MoveDragPreview()
    {
        if (dragPreview is null || !GetCursorPos(out var point)) return;
        dragPreview.HorizontalOffset = point.X + 14;
        dragPreview.VerticalOffset = point.Y + 14;
    }
    private void ShowDragPreview(HybridPairFile file)
    {
        var name = new TextBlock { Text = System.IO.Path.GetFileName(file.Path), FontSize = 14,
            FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 520, VerticalAlignment = VerticalAlignment.Center };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
        var frame = new Border { Child = name, Padding = new Thickness(12,8,12,8),
            BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(8), Opacity = .94 };
        frame.SetResourceReference(Border.BackgroundProperty, "Panel2");
        frame.SetResourceReference(Border.BorderBrushProperty, "Accent");
        dragPreview = new Popup { Child = frame, AllowsTransparency = true,
            Placement = PlacementMode.Absolute, IsHitTestVisible = false, IsOpen = true };
        MoveDragPreview();
    }
    private void HideDragPreview()
    {
        if (dragPreview is null) return;
        dragPreview.IsOpen = false;
        dragPreview.Child = null;
        dragPreview = null;
    }    private void ClearDropHint()
    {
        if (dropPreview is { } adorner)
        {
            System.Windows.Documents.AdornerLayer.GetAdornerLayer(adorner.AdornedElement)?.Remove(adorner);
            dropPreview = null;
        }
        previewTarget = null;
    }

    private static bool CanCreatePair(HybridPairFile file) => file.HasMetadata || (file.Hdr && file.Video.RpuProfile != "5");
    private void CreatePair(HybridPairFile file)
    {
        if (!loose.Contains(file))
        {
            var previous = pairs.FirstOrDefault(p => p.Source == file || p.Donor == file);
            if (previous is null) return;
            Remove(previous, previous.Source == file);
        }
        if (!loose.Remove(file)) return;
        bool metadataOnly = file.HasMetadata && (!file.Hdr10Plus || file.Video.RpuProfile == "5");
        pairs.Insert(0, new HybridPair(T("Manual assignment"), file) { SourceMissing = metadataOnly });
        Render();
        pairScroll.ScrollToTop();
    }
    private bool CanAssignMetadata(HybridPair pair, HybridPairFile file) =>
        !pair.SourceMissing && pair.Donor is null && file.HasMetadata && loose.Contains(file) && pair.Source != file;

    private void AssignMetadata(HybridPair pair, HybridPairFile file)
    {
        if (!CanAssignMetadata(pair, file)) return;
        loose.Remove(file);
        pair.Donor = file;
        pair.Reason = T("Manual assignment");
        ClearAnalysis(pair);
        Render();
    }
    private bool ResolvePairDrop(DependencyObject? node, out Action? apply)
    {
        apply = null;
        if (dragging is not { } file) return false;
        HybridPairFile? rowFile = null;
        HybridPair? pair = null;
        while (node is not null)
        {
            if (node is Border border)
            {
                if (rowFile is null && fileDropFrames.TryGetValue(border, out var found)) rowFile = found;
                if (dropFrames.TryGetValue(border, out pair)) break;
            }
            node = node switch
            {
                ContentElement content => ContentOperations.GetParent(content)
                    ?? (content as FrameworkContentElement)?.Parent ?? LogicalTreeHelper.GetParent(content),
                Visual or System.Windows.Media.Media3D.Visual3D => VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node),
                _ => LogicalTreeHelper.GetParent(node)
            };
        }
        if (pair is null)
        {
            if (!CanCreatePair(file)) return false;
            apply = () => CreatePair(file);
            return true;
        }
        bool sourceSlot = pair.SourceMissing ? rowFile is null : rowFile == pair.Source;
        if (rowFile is null && !pair.SourceMissing)
            sourceSlot = false;

        var displaced = sourceSlot ? (pair.SourceMissing ? null : pair.Source) : (pair.SourceMissing ? pair.Source : pair.Donor);
        if (displaced == file) return false;
        bool fits = sourceSlot
            ? file.Video.RpuProfile != "5" && (file.Hdr || file.Video.HasDolbyVision)
            : file.HasMetadata;
        if (!fits) return false;
        if (sourceSlot)
        {
            apply = () =>
            {
                var origin = pairs.FirstOrDefault(p => p.Source == file || p.Donor == file);
                if (origin == pair)
                {
                    if (pair.SourceMissing && pair.Source == file)
                    {
                        pair.SourceMissing = false;
                    }
                    else if (pair.Donor == file)
                    {
                        pair.Donor = null;
                        if (!pair.SourceMissing) loose.Add(pair.Source);
                        pair.Source = file;
                        pair.SourceMissing = false;
                    }
                }
                else
                {
                    if (origin is not null) Remove(origin, origin.Source == file);
                    else loose.Remove(file);
                    if (pair.SourceMissing)
                    {
                        pair.Donor = pair.Source;
                        pair.SourceMissing = false;
                    }
                    else loose.Add(pair.Source);
                    pair.Source = file;
                }
                pair.Reason = T("Manual assignment"); ClearAnalysis(pair); Render();
            };
            return true;
        }        if (!loose.Contains(file))
        {
            if (displaced is null)
            {
                var origin = pairs.FirstOrDefault(p => p.Source == file || p.Donor == file);
                if (origin is null || origin == pair) return false;
                apply = () =>
                {
                    Remove(origin, origin.Source == file);
                    if (sourceSlot) { pair.Source = file; pair.SourceMissing = false; }
                    else pair.Donor = file;
                    loose.Remove(file);
                    pair.Reason = T("Manual assignment"); ClearAnalysis(pair); Render();
                };
                return true;
            }
            if (!CanSwap(file, displaced)) return false;
            apply = () => Swap(file, displaced);
            return true;
        }
        apply = () =>
        {
            if (!loose.Remove(file)) return;
            if (sourceSlot)
            {
                if (pair.SourceMissing) { pair.Donor = pair.Source; pair.SourceMissing = false; }
                else loose.Add(pair.Source);
                pair.Source = file;
            }
            else
            {
                if (pair.SourceMissing) { loose.Add(pair.Source); pair.Source = file; }
                else
                {
                    if (pair.Donor is { } previous) loose.Add(previous);
                    pair.Donor = file;
                }
            }
            pair.Reason = T("Manual assignment"); ClearAnalysis(pair); Render();
        };
        return true;
    }
    private void UpdateDropHint(DragEventArgs e)
    {
        if (dragging is not { } file) { ClearDropHint(); return; }
        HybridPair? pair = null;
        HybridPairFile? hoveredFile = null;
        Border? hoveredFrame = null;
        for (DependencyObject? node = e.OriginalSource as DependencyObject; node is not null;)
        {
            if (node is Border border)
            {
                if (hoveredFile is null && fileDropFrames.TryGetValue(border, out var found)) { hoveredFile = found; hoveredFrame = border; }
                if (dropFrames.TryGetValue(border, out pair)) break;
            }
            node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        }
        FrameworkElement? target = null;
        if (pair is not null)
        {
            if (hoveredFile is not null && hoveredFile != file && CanSwap(file, hoveredFile)) target = hoveredFrame;
            else if (loose.Contains(file) && (pair.SourceMissing ? file.Video.RpuProfile != "5" && file.Hdr : pair.Donor is null && file.HasMetadata))
                dropSlots.TryGetValue(pair, out target);
        }
        else if (CanCreatePair(file) && createPairFrame is not null) target = createPairFrame;
        if (target is null || target.ActualWidth <= 0 || target.ActualHeight <= 0) { ClearDropHint(); return; }
        if (previewTarget == target && dropPreview is not null) return;
        ClearDropHint();
        previewTarget = target;
        var layer = System.Windows.Documents.AdornerLayer.GetAdornerLayer(target);
        if (layer is null) return;
        dropPreview = new DropHintAdorner(target, System.IO.Path.GetFileName(file.Path));
        layer.Add(dropPreview);
    }

    private sealed class DropHintAdorner : System.Windows.Documents.Adorner
    {
        private readonly string filename;
        public DropHintAdorner(UIElement element, string filename) : base(element)
        { this.filename = filename; IsHitTestVisible = false; }

        protected override void OnRender(DrawingContext dc)
        {
            var accent = DdvtPalette.Get("Accent");
            var surface = DdvtPalette.Get("Panel2").Clone();
            surface.Opacity = .55;
            var size = AdornedElement.RenderSize;
            if (size.Width < 2 || size.Height < 2) return;
            var rect = new Rect(1, 1, size.Width - 2, size.Height - 2);
            var pen = new Pen(accent, 2) { DashStyle = DashStyles.Dash };
            dc.DrawRoundedRectangle(surface, pen, rect, 8, 8);
            var label = new FormattedText(filename, CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12,
                DdvtPalette.Get("TextMain"), VisualTreeHelper.GetDpi(this).PixelsPerDip)
            { MaxTextWidth = Math.Max(1, size.Width - 20), Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(label, new Point(10, Math.Max(0, (size.Height - label.Height) / 2)));
        }
    }
    private readonly StackPanel list = new();
    private readonly StackPanel unassignedHost = new();
    private readonly ScrollViewer pairScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly StackPanel notice = new();
    private readonly StatusProgressBar progress = new() { Height = 14, Minimum = 0, Maximum = 100, Value = 0 };
    private readonly StatusProgressBar currentProgress = new() { Height = 14, Minimum = 0, Maximum = 100 };
    private readonly TextBlock currentText = new() { Text = T("● Ready"), FontSize = 14 };
    private int activePairIndex = -1;
    private readonly TextBlock progressText = new() { Text = T("● Ready"), FontSize = 14 };
    private readonly Border statusFrame = new() { Visibility = Visibility.Collapsed };
    private System.Windows.Point dragOrigin;
    private HybridPairFile? dragging;
    private HybridPairFile? copied;
    private readonly Func<HybridPair, bool, CancellationToken, Action<double?, int?, int?>, Task<string>> analyze;
    private CancellationTokenSource? analysisCancellation;
    private readonly Button areaButton = new() { Content = T("Active Area analysis"), MinWidth = 140, Height = 40, Margin = new Thickness(0,0,10,0) };
    private readonly Button sceneButton = new() { Content = T("Scenecuts analysis"), MinWidth = 140, Height = 40, Margin = new Thickness(0,0,10,0) };
    private readonly Button resetButton = new() { Width = 40, Height = 40, Margin = new Thickness(0,0,10,0), ToolTip = T("Reset") };
    private Button discardButton = null!;
    private readonly Button addSinglesButton = new() { Width = 40, Height = 40, Margin = new Thickness(10,0,0,0) };
    private readonly Button removeSinglesButton = new() { Width = 40, Height = 40, Margin = new Thickness(10,0,0,0) };
    private readonly Button acceptButton = new() { Content = T("Apply pairs"), MinWidth = 140, Height = 40 };
    private readonly Button cancelAnalysisButton = new() { Content = T("Cancel"), MinWidth = 140, Height = 40, Visibility = Visibility.Collapsed };
    public IReadOnlyList<HybridPair> Result => pairs;
    internal async Task<bool> ShowForResultAsync()
    {
        var closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnClosed(object? sender, EventArgs args) => closed.TrySetResult(Accepted);
        Closed += OnClosed;
        try { Show(); return await closed.Task; }
        finally { Closed -= OnClosed; }
    }
    private bool Accepted { get; set; }

    public HybridPairingWindow(Window owner, IEnumerable<HybridPair> initial, IEnumerable<HybridPairFile> files,
        Func<HybridPair, bool, CancellationToken, Action<double?, int?, int?>, Task<string>> analyze, IEnumerable<HybridPair> automatic)
    {
        this.analyze = analyze;
        Owner = owner;
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/Hybrid.ico"));
        pairs = initial.Select(p => p.Copy()).ToList();
        allFiles = files.ToList();
        automaticPairs = automatic.Select(p => p.Copy()).ToList();
        loose = allFiles.Where(f => !pairs.Any(p => p.Source.Path == f.Path || p.Donor?.Path == f.Path)).ToList();
        Title = DdvtWindowTitle.PairAssignment;
        Width = 1200; Height = 800; MinWidth = 900; MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(ForegroundProperty, "TextMain");
        var root = new DockPanel { Margin = new Thickness(10) };
        var title = new TextBlock { Text = T("Pair assignment"), Margin = new Thickness(0,0,0,10) };
        title.SetResourceReference(FrameworkElement.StyleProperty, "DdvtOptionGroupTitle");
        title.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        DockPanel.SetDock(title, Dock.Top); root.Children.Add(title);
        var footer = new DockPanel { Margin = new Thickness(0), MinHeight = 40, LastChildFill = false };
        areaButton.Click += async (_, _) => await AnalyzePairsAsync(false);
        sceneButton.Click += async (_, _) => await AnalyzePairsAsync(true);
        acceptButton.Click += (_, _) => { Accepted = true; Close(); };
        cancelAnalysisButton.SetResourceReference(Control.BackgroundProperty, "DdvtCancelRed");
        cancelAnalysisButton.SetResourceReference(Control.BorderBrushProperty, "DdvtCancelRedEdge");
        cancelAnalysisButton.SetResourceReference(Control.ForegroundProperty, "CancelText");
        cancelAnalysisButton.Click += (_, _) => { cancelAnalysisButton.IsEnabled = false; analysisCancellation?.Cancel(); };
        DockPanel.SetDock(cancelAnalysisButton, Dock.Right); footer.Children.Add(cancelAnalysisButton);
        DockPanel.SetDock(acceptButton, Dock.Right); footer.Children.Add(acceptButton);
        var analysisButtons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
        areaButton.Margin = new Thickness(0);
        sceneButton.Margin = resetButton.Margin = new Thickness(10,0,0,0);
        areaButton.VerticalAlignment = sceneButton.VerticalAlignment = resetButton.VerticalAlignment = VerticalAlignment.Center;
        analysisButtons.Children.Add(areaButton);
        analysisButtons.Children.Add(sceneButton);
        var resetIcon = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 4,8 A 8,8 0 1 1 5,16 M 4,2 L 4,8 10,8"),
            Width = 20, Height = 20, Stretch = Stretch.Uniform, StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        resetIcon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextMain");
        resetButton.Content = resetIcon;
        resetButton.SetResourceReference(FrameworkElement.StyleProperty, "DdvtIconButton");
        System.Windows.Automation.AutomationProperties.SetName(resetButton, T("Reset"));
        resetButton.Click += (_,_) => ResetAssignments();
        analysisButtons.Children.Add(resetButton);
        var discardIcon = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 3,5 L 17,5 M 7,5 L 7,2 13,2 13,5 M 5,7 L 6,18 14,18 15,7 M 8,9 L 12,14 M 12,9 L 8,14"), Width = 20, Height = 20, Stretch = Stretch.Uniform, StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        discardIcon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "WarningBorder");
        discardButton = new Button { Content = discardIcon, Width = 40, Height = 40, Margin = new Thickness(10,0,0,0), VerticalAlignment = VerticalAlignment.Center, ToolTip = T("Discard invalid pairs") };
        discardButton.SetResourceReference(FrameworkElement.StyleProperty, "DdvtIconButton");
        System.Windows.Automation.AutomationProperties.SetName(discardButton, T("Discard invalid pairs"));
        discardButton.Click += (_,_) => { if (analysisCancellation is not null) return; foreach (var pair in pairs.Where(p => !p.IsValid).ToArray()) { if (!loose.Contains(pair.Source)) loose.Add(pair.Source); if (pair.Donor is { } donor && !loose.Contains(donor)) loose.Add(donor); pairs.Remove(pair); } Render(); };
        analysisButtons.Children.Add(discardButton);
        void ConfigureSingleButton(Button button, string geometry, string label, Action action)
        {
            var icon = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(geometry), Width = 20, Height = 20, Stretch = Stretch.Uniform,
                StrokeThickness = 2, StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
            };
            icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextMain");
            button.Content = icon;
            button.ToolTip = T(label);
            button.SetResourceReference(FrameworkElement.StyleProperty, "DdvtIconButton");
            System.Windows.Automation.AutomationProperties.SetName(button, T(label));
            button.Click += (_, _) => { if (analysisCancellation is null) { action(); Render(); } };
            analysisButtons.Children.Add(button);
        }
        ConfigureSingleButton(addSinglesButton, "M 3,5 L 14,5 14,17 3,17 Z M 9,11 L 21,11 M 16,6 L 21,11 16,16",
            "Add all valid single-file pairs", () =>
            {
                foreach (var file in loose.Where(CanBeSingle).ToArray())
                {
                    loose.Remove(file);
                    pairs.Add(new HybridPair(T("HDR10+ · Single file"), file));
                }
            });
        ConfigureSingleButton(removeSinglesButton, "M 10,5 L 21,5 21,17 10,17 Z M 15,11 L 3,11 M 8,6 L 3,11 8,16",
            "Remove all valid single-file pairs", () =>
            {
                foreach (var pair in pairs.Where(p => p.IsValid && p.Donor is null).ToArray())
                {
                    pairs.Remove(pair);
                    if (!loose.Contains(pair.Source)) loose.Add(pair.Source);
                }
            });
        DockPanel.SetDock(analysisButtons, Dock.Left); footer.Children.Add(analysisButtons);

        Closed += (_,_) => analysisCancellation?.Cancel();

        var status = new StackPanel { Margin = new Thickness(0,10,0,0) };
        progressText.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
        progress.SetResourceReference(StyleProperty, "DdvtScanProgress");
        status.Children.Add(StatusHeader(T("Overall progress"), progressText));
        progress.Margin = new Thickness(1);
        progress.Height = 14;
        status.Children.Add(StatusProgressFrame(progress));
        currentText.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
        currentProgress.SetResourceReference(StyleProperty, "DdvtScanProgress");
        currentText.Margin = new Thickness(0,0,0,0);
        currentProgress.Margin = new Thickness(1);
        currentProgress.Height = 14;
        var currentHeader = StatusHeader(T("Current processing"), currentText);
        currentHeader.Margin = new Thickness(0,10,0,0);
        status.Children.Add(currentHeader);
        status.Children.Add(StatusProgressFrame(currentProgress));
        statusFrame.Padding = new Thickness(10); statusFrame.Child = status;
        statusFrame.SetResourceReference(FrameworkElement.StyleProperty, "DdvtStatusFrame");
        DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        notice.Margin = new Thickness(0,10,0,10);
        DockPanel.SetDock(notice, Dock.Bottom); root.Children.Add(notice);
        DockPanel.SetDock(statusFrame, Dock.Bottom); root.Children.Add(statusFrame);

        pairScroll.Content = list;
        pairScroll.AllowDrop = true;
        pairScroll.PreviewDragOver += (_, e) =>
        {
            if (dragging is null) return;
            e.Effects = ResolvePairDrop(e.OriginalSource as DependencyObject, out var ignoredAction)
                ? DragDropEffects.Move : DragDropEffects.None;
            UpdateDropHint(e);
            e.Handled = true;
        };
        pairScroll.PreviewDrop += (_, e) =>
        {
            ClearDropHint();
            if (dragging is null) return;
            if (ResolvePairDrop(e.OriginalSource as DependencyObject, out var apply))
            {
                e.Effects = DragDropEffects.Move;
                e.Handled = true;
                // Update the model after the native drag loop has returned.
                Dispatcher.BeginInvoke(apply!);
            }
            else { e.Effects = DragDropEffects.None; e.Handled = true; }
        };
        pairScroll.PreviewDrop += (_, _) => ClearDropHint();
        pairScroll.DragLeave += (_, e) =>
        {
            var point = e.GetPosition(pairScroll);
            if (point.X < 0 || point.Y < 0 || point.X >= pairScroll.ActualWidth || point.Y >= pairScroll.ActualHeight) ClearDropHint();
        };
        pairScroll.Background = DdvtPalette.Get("ClearSurface");
        pairScroll.DragOver += (_, e) =>
        {
            e.Effects = dragging is { } file && CanCreatePair(file)
                ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        pairScroll.Drop += (_, e) =>
        {
            if (dragging is { } file && CanCreatePair(file)) CreatePair(file);
            e.Handled = true;
        };
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.28, GridUnitType.Star), MinWidth = 160 });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.72, GridUnitType.Star), MinWidth = 260 });
        var splitter = new GridSplitter
        {
            Width = 20, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            ResizeDirection = GridResizeDirection.Columns, ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            ShowsPreview = false, Cursor = System.Windows.Input.Cursors.SizeWE
        };
        var splitterVisual = new FrameworkElementFactory(typeof(Border));
        splitterVisual.SetValue(FrameworkElement.WidthProperty, 1.0);
        splitterVisual.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        splitterVisual.SetResourceReference(Border.BackgroundProperty, "AccentDark");
        var splitterHitArea = new FrameworkElementFactory(typeof(Grid));
        splitterHitArea.SetValue(System.Windows.Controls.Panel.BackgroundProperty, System.Windows.Media.Brushes.Transparent);
        splitterHitArea.AppendChild(splitterVisual);
        splitter.Template = new ControlTemplate(typeof(GridSplitter)) { VisualTree = splitterHitArea };
        splitter.Background = System.Windows.Media.Brushes.Transparent;
        Grid.SetColumn(splitter, 1);
        var looseScroll = new ScrollViewer { Content = unassignedHost, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            AllowDrop = true, Background = DdvtPalette.Get("ClearSurface") };
        looseScroll.DragOver += (_, e) =>
        {
            e.Effects = dragging is { } file && !loose.Contains(file) ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        looseScroll.Drop += (_, e) =>
        {
            if (dragging is { } file && !loose.Contains(file))
            {
                var pair = pairs.FirstOrDefault(p => p.Source == file || p.Donor == file);
                if (pair is not null) Remove(pair, pair.Source == file);
            }
            e.Handled = true;
        };
        columns.Children.Add(looseScroll);
        columns.Children.Add(splitter);
        Grid.SetColumn(pairScroll, 2); columns.Children.Add(pairScroll);
        root.Children.Add(columns); Content = root;
        AllowDrop = true;
        DragOver += (_, e) =>
        {
            if (e.Handled) return;
            e.Effects = DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            // An unhandled drop has no valid destination. Keep the original assignment.
            e.Effects = DragDropEffects.None;
            e.Handled = true;
        };
        PreviewMouseWheel += (_, e) =>
        {
            if (dragging is null) return;
            pairScroll.ScrollToVerticalOffset(pairScroll.VerticalOffset - e.Delta);
            e.Handled = true;
        };
        Render();
    }

    private void ResetAssignments()
    {
        if (analysisCancellation is not null) return;
        pairs.Clear();
        pairs.AddRange(automaticPairs.Select(p => p.Copy()));
        loose.Clear();
        loose.AddRange(allFiles.Where(f => !pairs.Any(p => p.Source.Path == f.Path || p.Donor?.Path == f.Path)));
        copied = dragging = null;
        progress.Value = currentProgress.Value = 0;
        progressText.Text = currentText.Text = T("● Ready");
        Render();
    }
    private async Task AnalyzePairsAsync(bool scenes)
    {
        if (analysisCancellation != null || pairs.Any(pair => !pair.IsValid)) return;
        using var cancellation = analysisCancellation = new CancellationTokenSource();
        areaButton.IsEnabled = sceneButton.IsEnabled = resetButton.IsEnabled = acceptButton.IsEnabled = false;
        list.IsEnabled = false;
        acceptButton.Visibility = Visibility.Collapsed;
        cancelAnalysisButton.IsEnabled = true;
        cancelAnalysisButton.Visibility = Visibility.Visible;
        int total = pairs.Count, completed = pairs.Count(p => scenes ? p.SceneResult is not null && !p.SceneFailed : p.AreaResult is not null && !p.AreaFailed);
        bool finished = false, failed = false;
        progress.Value = total == 0 ? 0 : 100.0 * completed / total;
        progress.Visibility = currentProgress.Visibility = Visibility.Visible;
        statusFrame.Visibility = Visibility.Visible;
        try
        {
            for (int i=0; i<pairs.Count; i++)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                if ((scenes ? pairs[i].SceneResult is not null && !pairs[i].SceneFailed : pairs[i].AreaResult is not null && !pairs[i].AreaFailed)) continue;
                progressText.Text = T("Analyzing pair {0} / {1} …", completed + 1, total);
                notice.Children.Clear();
                try
                {
                    activePairIndex = i;
                    int pairIndex = i;
                    var analysisBadge = scenes ? T("Analyzing Scene cuts …") : T("Analyzing Active Area …");
                    currentText.Text = "● " + analysisBadge;
                    currentProgress.Value = 0;
                    currentProgress.IsIndeterminate = true;
                    void Report(double? value, int? frame, int? totalFrames)
                    {
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (analysisCancellation != cancellation || activePairIndex != pairIndex) return;
                            currentProgress.IsIndeterminate = !value.HasValue;
                            if (value.HasValue)
                            {
                                currentProgress.Value = Math.Clamp(value.Value, 0, 100);
                                currentText.Text = frame.HasValue && totalFrames.HasValue && totalFrames.Value > 0
                                    ? "● " + analysisBadge + " · " + MainWindow.FormatFfmpegFrame(frame.Value, totalFrames.Value)
                                    : "● " + analysisBadge;
                            }
                        }));
                    }
                    string result = await analyze(pairs[i], scenes, cancellation.Token, Report);
                    cancellation.Token.ThrowIfCancellationRequested();
                    activePairIndex = -1;
                    currentProgress.IsIndeterminate = false;
                    currentProgress.Value = 100;
                    if (scenes) pairs[i].SceneResult = result; else pairs[i].AreaResult = result;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failed = true;
                    if (scenes) pairs[i].SceneFailed = true; else pairs[i].AreaFailed = true;
                    if (scenes) pairs[i].SceneResult = T("Analysis failed"); else pairs[i].AreaResult = T("Analysis failed");
                }
                completed++;
                progress.Value = total == 0 ? 0 : 100.0 * completed / total;
                Render();
            }
            finished = true;
            notice.Children.Clear();
        }
        catch (OperationCanceledException) { }
        finally
        {
            analysisCancellation = null;
            cancelAnalysisButton.Visibility = Visibility.Collapsed;
            acceptButton.Visibility = Visibility.Visible;
            activePairIndex = -1;
            currentProgress.IsIndeterminate = false;
            currentProgress.Value = finished ? 100 : 0;
            if (finished) progress.Value = 100;
            progress.Visibility = currentProgress.Visibility = Visibility.Collapsed;
            statusFrame.Visibility = Visibility.Collapsed;
            currentText.Text = finished && !failed ? T("Analysis complete") : failed ? T("Analysis failed") : T("● Ready");
            progressText.Text = currentText.Text;
            areaButton.IsEnabled = sceneButton.IsEnabled = resetButton.IsEnabled = true;
            list.IsEnabled = true;
            RefreshState();
        }
    }

    private static bool Valid(HybridPair p) => p.IsValid;
    private static void SetPairFrameStatus(Border frame, HybridPair pair)
    {
        frame.SetResourceReference(Border.BorderBrushProperty, pair.IsValid ? "SuccessBorder" : "WarningBorder");
        frame.BorderThickness = new Thickness(1);
        frame.SetResourceReference(Border.BackgroundProperty, pair.IsValid ? "SuccessBackground" : "WarningBackground");
    }
    private static bool CanBeSingle(HybridPairFile file) => file.Hdr10Plus &&
        file.Video.RpuProfile != "5" && !IsProfileFive(file.Video);
    private static bool IsProfileFive(VideoAnalysisResult video) => System.Text.RegularExpressions.Regex.IsMatch(
        video.DolbyVisionProfile ?? "", @"\bProfile\s+5\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);


    private void RefreshState()
    {
        if (discardButton is not null) discardButton.Visibility = pairs.Any(p => !p.IsValid) ? Visibility.Visible : Visibility.Collapsed;
        addSinglesButton.Visibility = loose.Any(CanBeSingle) ? Visibility.Visible : Visibility.Collapsed;
        removeSinglesButton.Visibility = pairs.Any(p => p.IsValid && p.Donor is null) ? Visibility.Visible : Visibility.Collapsed;
        addSinglesButton.IsEnabled = removeSinglesButton.IsEnabled = analysisCancellation is null;
        foreach (var (pair, frame) in pairFrames) SetPairFrameStatus(frame, pair);
        var selected = pairs.ToArray();
        acceptButton.IsEnabled = analysisCancellation is null && selected.Length > 0 &&
            selected.All(p => Valid(p) && p.EditedArea is { IsValid: true } && !p.AreaFailed);
        areaButton.IsEnabled = sceneButton.IsEnabled = analysisCancellation is null && selected.Length > 0 && selected.All(pair => pair.IsValid);
        if (analysisCancellation is null)
        {
            notice.Children.Clear();
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };
            var right = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            Grid.SetColumn(right, 1);
            row.Children.Add(left);
            row.Children.Add(right);
            notice.Children.Add(row);
            if (loose.Count > 0)
                AddNotice(T("{0} unassigned files will be ignored.", loose.Count), false, left);
            if (selected.Any(p => p.SceneResult is null || p.SceneFailed))
            {
                var sceneNotice = AddNotice(T("Scene cuts have not been confirmed for all selected pairs. Frame delay may remain undetected."), true, right);
                sceneNotice.Margin = new Thickness(0,5,10,0);
                sceneNotice.VerticalAlignment = VerticalAlignment.Bottom;
            }
        }
    }
    private static Border WarningBadge(string message)
    {
        var text = new TextBlock { Text = "⚠ " + message.TrimStart('⚠', ' '), FontSize = 14,
            FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(TextBlock.ForegroundProperty, "WarningText");
        var badge = new Border { Child = text, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
            Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0) };
        DdvtSharpBadge.Apply(badge);
        badge.SetResourceReference(Border.BorderBrushProperty, "WarningText");
        badge.SetResourceReference(Border.BackgroundProperty, "WarningBackground");
        return badge;
    }
    private Border AddNotice(string message, bool warning = true, Panel? target = null)
    {
        var text = new TextBlock { Text = (warning ? "⚠ " : "") + message.TrimStart('⚠', ' '),
            FontSize = 14, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        text.SetResourceReference(TextBlock.ForegroundProperty, warning ? "WarningText" : "TextMuted");
        var badge = new Border { Child = text, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
            Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,0,0,0) };
        DdvtSharpBadge.Apply(badge);
        badge.SetResourceReference(Border.BorderBrushProperty, warning ? "WarningText" : "AccentDark");
        badge.SetResourceReference(Border.BackgroundProperty, warning ? "WarningBackground" : "Panel2");
        if (target is not null)
        {
            badge.Margin = new Thickness(0,0,10,0);
            target.Children.Add(badge);
        }
        else
        {
            if (notice.Children.Count > 0) badge.Margin = new Thickness(0,10,0,0);
            notice.Children.Add(badge);
        }
        return badge;
    }
    private static TextBox NumberField(long value, long reference, Action<long> changed, bool signed = false)
    {
        var box = new TextBox { Text = value.ToString(CultureInfo.InvariantCulture), MinWidth = 62, Height = 40,
            Margin = new Thickness(0), Padding = new Thickness(5), VerticalContentAlignment = VerticalAlignment.Center };
        DdvtAreaSteps.RestrictIntegerInput(box, signed);
        box.SetResourceReference(FrameworkElement.StyleProperty, "DdvtNumericInput");
        box.Padding = new Thickness(5,0,25,0);
        box.TextAlignment = TextAlignment.Center;
        box.FontSize = 15;
        box.FontWeight = FontWeights.SemiBold;
        void ColorField()
        {
            bool same = long.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) && (signed || n >= 0) && n == reference;
            box.SetResourceReference(TextBox.ForegroundProperty, same ? "SuccessText" : "WarningText");

        }
        ColorField();
        box.TextChanged += (_,_) =>
        {
            ColorField();
            if (long.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n) && (signed || n >= 0)) changed(n);
            else changed(long.MinValue);
        };
        box.PreviewMouseWheel += (_,e) =>
        {
            if (!long.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long n)) n = 0;
            long step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1;
            try { n = checked(n + (e.Delta > 0 ? step : -step)); } catch (OverflowException) { return; }
            box.Text = (signed ? n : Math.Max(0, n)).ToString(CultureInfo.InvariantCulture);
            e.Handled = true;
        };
        return box;
    }

    private static Border StatusProgressFrame(StatusProgressBar progress)
    {
        var grid = new Grid { ClipToBounds = true };
        grid.Children.Add(progress);

        var frame = new Border { Child = grid, Margin = new Thickness(0,10,0,0) };
        frame.SetResourceReference(FrameworkElement.StyleProperty, "DdvtStatusProgressFrame");
        frame.SetBinding(VisibilityProperty, new System.Windows.Data.Binding(nameof(Visibility)) { Source = progress });
        return frame;
    }
    private static Grid StatusHeader(string title, TextBlock badgeText)
    {
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
        header.Children.Add(label);
        badgeText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessText");
        badgeText.FontSize = label.FontSize;
        badgeText.HorizontalAlignment = HorizontalAlignment.Center;
        badgeText.VerticalAlignment = VerticalAlignment.Center;
        badgeText.TextWrapping = TextWrapping.NoWrap;
        badgeText.FontWeight = FontWeights.SemiBold;
        var badge = new Border { Child = badgeText,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(10,0,10,0), VerticalAlignment = VerticalAlignment.Center };
        DdvtSharpBadge.Apply(badge);
        badge.SetResourceReference(Border.BorderBrushProperty, "SuccessBorder");
        badge.SetResourceReference(BackgroundProperty, "SuccessBackground");
        Grid.SetColumn(badge, 1); header.Children.Add(badge);
        return header;
    }

    private static Button MeasuredValuesButton(Thickness margin)
    {
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 4,3 L 4,22 23,22 M 8,8 L 21,8 M 8,13 L 16,13 M 8,18 L 13,18"),
            Width = 22, Height = 22, Stretch = Stretch.Uniform, StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextMain");
        var button = new Button { Content = icon, Width = 40, Height = 40, Margin = margin, ToolTip = T("Use measured values") };
        button.SetResourceReference(FrameworkElement.StyleProperty, "DdvtIconButton");
        System.Windows.Automation.AutomationProperties.SetName(button, T("Use measured values"));
        return button;
    }
    private static UIElement NumericControl(TextBox box, bool signed = false)
    {
        var grid = new Grid { Height = 40 };
        grid.Children.Add(box);
        var arrows = new Grid { Width = 19, Margin = new Thickness(0,3,4,3), HorizontalAlignment = HorizontalAlignment.Right };
        arrows.RowDefinitions.Add(new RowDefinition()); arrows.RowDefinitions.Add(new RowDefinition());
        for (int direction = 0; direction < 2; direction++)
        {
            int delta = direction == 0 ? 1 : -1;
            var arrow = new RepeatButton { Content = direction == 0 ? "▴" : "▾", Focusable = false };
            arrow.SetResourceReference(FrameworkElement.StyleProperty, "DdvtNumericStepButton");
            arrow.Click += (_,_) =>
            {
                if (!long.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value)) value = 0;
                try { box.Text = (signed ? checked(value + delta) : Math.Max(0, checked(value + delta))).ToString(CultureInfo.InvariantCulture); }
                catch (OverflowException) { }
            };
            Grid.SetRow(arrow, direction); arrows.Children.Add(arrow);
        }
        grid.Children.Add(arrows);
        return grid;
    }

    private void ForwardEditorWheelToPairs(object sender, MouseWheelEventArgs e)
    {
        for (DependencyObject? current = e.OriginalSource as DependencyObject; current is not null; current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
            if (current is TextBox) return;
        pairScroll.ScrollToVerticalOffset(pairScroll.VerticalOffset - e.Delta / 120.0 * 48);
        e.Handled = true;
    }
    private UIElement Editors(HybridPair pair)
    {
        var sections = new StackPanel();
        var areaRow = new Grid();
        areaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        areaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var area = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var areaTitle = new TextBlock { Text = T("Active Area"), Style = (Style)Application.Current.FindResource("DdvtOptionGroupTitle"), Width = 105, VerticalAlignment = VerticalAlignment.Center };
        area.Children.Add(areaTitle);
        if (pair.MeasuredArea is not { } measured)
            area.Children.Add(WarningBadge(T("Analysis required")));
        else
        {
            var edit = pair.EditedArea ?? measured;
            int[] values = [edit.Top, edit.Bottom, edit.Left, edit.Right];
            int[] refs = [measured.Top, measured.Bottom, measured.Left, measured.Right];
            string[] labels = [T("Top"), T("Bottom"), T("Left"), T("Right")];
            for (int i = 0; i < 4; i++)
            {
                int index = i;
                var cell = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,0,10,0), VerticalAlignment = VerticalAlignment.Center };
                cell.Children.Add(new TextBlock { Text = labels[i], Margin = new Thickness(0,0,5,0), VerticalAlignment = VerticalAlignment.Center });
                var input = NumberField(values[i], refs[i], n =>
                {
                    values[index] = n is >= 0 and <= int.MaxValue ? (int)n : -1;
                    pair.EditedArea = values.All(v => v >= 0) ? new ActiveArea(values[2], values[0], values[3], values[1]) : null;
                    RefreshState();
                });
                input.Width = 100;
                cell.Children.Add(NumericControl(input));
                area.Children.Add(cell);
            }
            var reset = MeasuredValuesButton(new Thickness(0));
            reset.Click += (_,_) => { pair.EditedArea = measured; Render(); };
            Grid.SetColumn(reset, 1);
            areaRow.Children.Add(reset);
        }
        var areaScroll = new ScrollViewer { Content = area, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0,0,10,0) };
        areaScroll.PreviewMouseWheel += ForwardEditorWheelToPairs;
        areaRow.Children.Add(areaScroll);
        sections.Children.Add(areaRow);

        var sceneRow = new Grid { Margin = new Thickness(0,10,0,0) };
        sceneRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        sceneRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var scene = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var sceneTitle = new TextBlock { Text = T("Scene cuts"), Style = (Style)Application.Current.FindResource("DdvtOptionGroupTitle"), Width = 105, VerticalAlignment = VerticalAlignment.Center };
        sceneTitle.ToolTip = pair.SceneResult is null ? T("Scene cuts have not been analyzed.") :
            T("Scanned values") + Environment.NewLine + string.Join(Environment.NewLine, pair.ScannedMatches.Select(m => $"RPU {m.Rpu} → Video {m.Video}")) +
            Environment.NewLine + T("Delay: {0} frames", pair.ScannedDelay?.ToString() ?? "N/A");
        scene.Children.Add(sceneTitle);
        scene.ToolTip = sceneTitle.ToolTip;
        if (pair.SceneResult is null)
            scene.Children.Add(WarningBadge(T("Optional · Not analyzed")));
        else if (pair.ScannedDelay is null)
            scene.Children.Add(WarningBadge(T("Delay unavailable")));
        else
        {
            var delayBox = NumberField(pair.SceneDelay ?? 0, pair.ScannedDelay.Value, n =>
            {
                pair.SceneDelay = n == long.MinValue ? null : n;
                if (pair.SceneDelay is long d) pair.EditedMatches = pair.ScannedMatches.Select(m => (m.Rpu, m.Rpu + d)).ToList();
                pair.SceneFailed = pair.SceneDelay is null;
                RefreshState();
            }, true);
            delayBox.Width = 120;
            scene.Children.Add(new TextBlock { Text = T("Frame Delay"), Margin = new Thickness(0,0,10,0), VerticalAlignment = VerticalAlignment.Center });
            scene.Children.Add(NumericControl(delayBox, true));
            var reset = MeasuredValuesButton(new Thickness(10,0,0,0));
            reset.Click += (_,_) => { pair.SceneDelay = pair.ScannedDelay; pair.EditedMatches = [.. pair.ScannedMatches]; pair.SceneFailed = false; Render(); };
            Grid.SetColumn(reset, 1);
            sceneRow.Children.Add(reset);
        }
        var sceneScroll = new ScrollViewer { Content = scene, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(0,0,10,0) };
        sceneScroll.PreviewMouseWheel += ForwardEditorWheelToPairs;
        sceneRow.Children.Add(sceneScroll);
        sections.Children.Add(sceneRow);
        return sections;
    }
    private bool openingPairEditor;
    private async Task OpenPairL5EditorAsync(HybridPair pair, TextBlock title)
    {
        if (openingPairEditor || analysisCancellation is not null || pair.SourceMissing) return;
        var size = System.Text.RegularExpressions.Regex.Match(pair.Source.Video.Resolution, @"(\d+)\s*[×xX]\s*(\d+)");
        if (!size.Success || !int.TryParse(size.Groups[1].Value, out int width) ||
            !int.TryParse(size.Groups[2].Value, out int height) || width <= 0 || height <= 0) return;
        using var cancellation = new CancellationTokenSource();
        void OnClosed(object? sender, EventArgs args) => cancellation.Cancel();
        Closed += OnClosed;
        openingPairEditor = true;
        title.Cursor = Cursors.Wait;
        try
        {
            if (pair.MeasuredArea is null)
                pair.AreaResult = await analyze(pair, false, cancellation.Token, (_, _, _) => { });
            cancellation.Token.ThrowIfCancellationRequested();
            if (pair.MeasuredArea is not { } measured || !IsLoaded) return;
            var video = pair.Source.Video;
            var editor = new L5EditorWindow(this, width, height, ActiveAreaPreviewService.FallbackImage,
                measured, pair.EditedArea ?? video.RpuActiveAreaValues ?? measured, video);
            editor.ConfigureApply((area, delay) =>
            {
                if (area is not null) pair.EditedArea = area;
                if (delay != 0 || pair.SceneDelay.HasValue) pair.SceneDelay = delay;
                return Task.CompletedTask;
            }, pair.EditedArea ?? video.RpuActiveAreaValues ?? measured, pair.SceneDelay ?? 0);
            editor.ConfigureFrameSource(pair.Source.Path);
            editor.RescanRequested = async (progress, token) => await ActiveAreaPreviewService.RescanEditorAsync(video, pair.Source.Path, progress, token);
            editor.Loaded += (_, _) => { _ = editor.RunScanAsync(async (progress, token) => await ActiveAreaPreviewService.PrepareEditorAsync(video, pair.Source.Path, token, progress)); };
            var closed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            editor.Closed += (_, _) => closed.TrySetResult(true);
            IsEnabled = false;
            try { editor.Show(); await closed.Task; }
            finally { if (IsLoaded) IsEnabled = true; }
            Render();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) { if (IsLoaded) ToolMessageDialog.Show(this, ex.Message, T("RPU L5 Editor"), ToolMessageKind.Error); }
        finally { Closed -= OnClosed; openingPairEditor = false; title.Cursor = Cursors.Hand; }
    }

    private void Render()
    {
        list.Children.Clear();
        unassignedHost.Children.Clear();
        ClearDropHint();
        pairFrames.Clear();
        dropFrames.Clear();
        dropSlots.Clear();
        fileDropFrames.Clear();
        list.Children.Add(new TextBlock { Text = T("Create new pair"),
            Style = (Style)Application.Current.FindResource("DdvtOptionGroupTitle"), Margin = new Thickness(0,0,0,10) });
        var newPair = new TextBlock { Text = T("Create new pair"), Foreground = DdvtPalette.Get("TextMuted"), Margin = new Thickness(10,0,10,0), MinHeight = 40, VerticalAlignment = VerticalAlignment.Center, AllowDrop = true };
        newPair.DragOver += (_,e) => { e.Effects = dragging is { } file && CanCreatePair(file) ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
        newPair.Drop += (_,e) =>
        {
            if (dragging is { } file && CanCreatePair(file)) CreatePair(file);
            e.Handled = true;
        };
        var newPairFrame = createPairFrame = Frame(newPair);
        newPairFrame.Margin = new Thickness(0,0,0,10);
        list.Children.Add(newPairFrame);
        list.Children.Add(new TextBlock { Text = T("Active pairs"),
            Style = (Style)Application.Current.FindResource("DdvtOptionGroupTitle"), Margin = new Thickness(0,0,0,10) });
        int index = 0;
        foreach (var pair in pairs)
        {
            var panel = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0,0,0,10) };
            index++;

            var pairTitle = new TextBlock { Text = System.IO.Path.GetFileNameWithoutExtension(pair.Source.Path),
                ToolTip = T("Start RPU L5 Editor"), Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis };
            pairTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
            pairTitle.MouseLeftButtonUp += async (_, e) => { e.Handled = true; await OpenPairL5EditorAsync(pair, pairTitle); };
            DockPanel.SetDock(pairTitle, Dock.Left); head.Children.Add(pairTitle);
            head.Children.Add(new TextBlock { Text = pair.SourceMissing ? T("Drop source video here") : pair.Donor is null ? (pair.Source.Hdr10Plus ? T("HDR10+ · Single file") : T("Drop metadata video here")) : pair.Reason, Foreground = DdvtPalette.Get("TextMuted"), HorizontalAlignment = HorizontalAlignment.Right });
            panel.Children.Add(head);
            var videoGroup = new StackPanel();
            if (pair.SourceMissing)
            {
                var sourceDrop = new TextBlock { Text = T("Drop source video here"), Foreground = DdvtPalette.Get("TextMuted"),
                    Margin = new Thickness(10,0,10,5), MinHeight = 40, VerticalAlignment = VerticalAlignment.Center, AllowDrop = true };
                sourceDrop.DragOver += (_, e) =>
                {
                    e.Effects = dragging is { } file && loose.Contains(file) && file.Video.RpuProfile != "5" &&
                        file.Hdr ? DragDropEffects.Move : DragDropEffects.None;
                    e.Handled = true;
                };
                sourceDrop.Drop += (_, e) =>
                {
                    if (dragging is { } file && loose.Contains(file) && file.Video.RpuProfile != "5" && file.Hdr)
                    {
                        loose.Remove(file);
                        pair.Donor = pair.Source;
                        pair.Source = file;
                        pair.SourceMissing = false;
                        pair.Reason = T("Manual assignment");
                        ClearAnalysis(pair);
                        Render();
                    }
                    e.Handled = true;
                };
                dropSlots[pair] = sourceDrop;
                videoGroup.Children.Add(sourceDrop);
                videoGroup.Children.Add(FileRow(pair.Source, T("Metadata source video"), () => Remove(pair, true)));
            }
            else
            {
                var sourceRow = (FrameworkElement)FileRow(pair.Source, T("Source video"), () => Remove(pair, true));
                sourceRow.Margin = new Thickness(0,0,0,5);
                videoGroup.Children.Add(sourceRow);
                if (pair.Donor is { } donor) videoGroup.Children.Add(FileRow(donor, T("Metadata source video"), () => Remove(pair, false), HasDurationMismatch(pair.Source, donor)));
                else
                {
                    var drop = new TextBlock { Text = T("Drop metadata video here"), Foreground = DdvtPalette.Get("TextMuted"), Margin = new Thickness(10,0,10,0), MinHeight = 40, VerticalAlignment = VerticalAlignment.Center, AllowDrop = true };
                    drop.Drop += (_,e) => { if (dragging is { HasMetadata: true } file && loose.Contains(file)) { loose.Remove(file); pair.Donor = file; pair.Reason = T("Manual assignment"); ClearAnalysis(pair); Render(); } e.Handled = true; };
                    drop.DragOver += (_,e) => { e.Effects = dragging is { HasMetadata: true } file && loose.Contains(file) ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
                    drop.Background = System.Windows.Media.Brushes.Transparent;
                    var metadataMenu = new ContextMenu();
                    var pasteMetadata = new MenuItem { Header = T("Paste video") };
                    pasteMetadata.Click += (_, _) => { if (copied is { } file) AssignMetadata(pair, file); };
                    metadataMenu.Opened += (_, _) => pasteMetadata.IsEnabled = copied is { } file && CanAssignMetadata(pair, file);
                    metadataMenu.Items.Add(pasteMetadata);
                    drop.ContextMenu = metadataMenu;                    dropSlots[pair] = drop;
                    videoGroup.Children.Add(drop);
                }
            }
            videoGroup.Background = Brushes.Transparent;
            var videosFrame = Frame(videoGroup);
            if (videoGroup.Children.Count > 0 && videoGroup.Children[^1] is FrameworkElement lastVideo)
                lastVideo.Margin = new Thickness(lastVideo.Margin.Left, lastVideo.Margin.Top, lastVideo.Margin.Right, 0);
            videosFrame.Padding = new Thickness(pair.IsValid ? 10 : 5);
            videosFrame.Margin = new Thickness(0,0,0,10);
            if (pair.IsValid)
            {
                var layout = new Grid();
                layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                layout.Children.Add(videosFrame);
                var settingsLayout = new Grid();
                settingsLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                settingsLayout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var settingsFrame = new Border { Child = settingsLayout, Padding = new Thickness(0) };
                settingsFrame.SetResourceReference(FrameworkElement.StyleProperty, "DdvtModuleSection");
                var expand = new Button
                {
                    Width = 15, Height = double.NaN, Padding = new Thickness(0),
                    Margin = new Thickness(0), VerticalAlignment = VerticalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Content = pair.OptionsExpanded ? "‹" : "›", FontSize = 16,
                    ToolTip = OptionTooltips.Text("HybridHdrMode") + Environment.NewLine + OptionTooltips.Text("HybridDvMode")
                };
                expand.SetResourceReference(FrameworkElement.StyleProperty, "DdvtPairVerticalHandle");
                void UpdateExpandAppearance()
                {
                    bool custom = !string.IsNullOrEmpty(pair.HdrOverride) || !string.IsNullOrEmpty(pair.DvOverride);
                    if (custom)
                    {
                        expand.SetResourceReference(Control.BackgroundProperty, "SuccessBackground");
                        expand.SetResourceReference(Control.BorderBrushProperty, "SuccessBorder");
                        expand.SetResourceReference(Control.ForegroundProperty, "SuccessText");
                    }
                    else
                    {
                        expand.ClearValue(Control.BackgroundProperty);
                        expand.ClearValue(Control.BorderBrushProperty);
                        expand.ClearValue(Control.ForegroundProperty);
                    }
                }
                System.Windows.Automation.AutomationProperties.SetName(expand, T("HDR10+") + " / " + T("Dolby Vision"));
                var fields = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10,0,0,0),
                    VerticalAlignment = VerticalAlignment.Center, Visibility = pair.OptionsExpanded ? Visibility.Visible : Visibility.Collapsed };
                ComboBox Choice(string title, List<(string Key, string Label)> choices, string? selected, Action<string?> save)
                {
                    var column = new StackPanel { Width = 210, Margin = new Thickness(0,10,10,0) };
                    column.Children.Add(new TextBlock { Text = T(title), Margin = new Thickness(0,0,0,5) });
                    var combo = new ComboBox { Height = 40, ToolTip = OptionTooltips.Text(title == "HDR10+" ? "HybridHdrMode" : "HybridDvMode") };
                    combo.SetResourceReference(FrameworkElement.StyleProperty, "DdvtComboBox");
                    combo.Items.Add(new ComboBoxItem { Content = T("Use global rules"), Tag = "" });
                    foreach (var choice in choices) combo.Items.Add(new ComboBoxItem { Content = T(choice.Label), Tag = choice.Key });
                    var selectedItem = combo.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == (selected ?? ""));
                    combo.SelectedItem = selectedItem ?? combo.Items[0];
                    if (selectedItem is null) save(null);
                    combo.SelectionChanged += (_, _) => { save((combo.SelectedItem as ComboBoxItem)?.Tag as string is { Length: > 0 } key ? key : null); UpdateExpandAppearance(); };
                    column.Children.Add(combo); fields.Children.Add(column);
                    return combo;
                }
                bool sourceHdr = pair.Source.Hdr10Plus;
                bool donorHdr = pair.Donor?.Hdr10Plus == true;
                bool sourceDv = pair.Source.Video.HasDolbyVision && pair.Source.Video.RpuInspection != RpuInspection.Failed;
                bool donorDv = pair.Donor?.Video.HasDolbyVision == true && pair.Donor.Video.RpuInspection != RpuInspection.Failed;
                var hdr = new List<(string, string)>();
                if (sourceHdr) hdr.Add(("Off", "Remove HDR10+"));
                if (sourceHdr) hdr.Add(("Keep", "Keep source video HDR10+"));
                if (donorHdr) hdr.Add(("Import", "Use metadata video HDR10+"));
                var dv = new List<(string, string)>();
                if (sourceDv) dv.Add(("Keep", "Keep source video Dolby Vision"));
                if (donorDv) dv.Add(("Import", "Use metadata video Dolby Vision"));
                if (sourceHdr) dv.Add(("GenerateSource", "Generate from source video HDR10+"));
                if (donorHdr) dv.Add(("GenerateDonor", "Generate from metadata video HDR10+"));
                if (hdr.Count > 0) Choice("HDR10+", hdr, pair.HdrOverride, value => pair.HdrOverride = value);
                else pair.HdrOverride = null;
                if (dv.Count > 0) Choice("Dolby Vision", dv, pair.DvOverride, value => pair.DvOverride = value);
                else pair.DvOverride = null;
                UpdateExpandAppearance();
                expand.Click += (_, _) =>
                {
                    pair.OptionsExpanded = !pair.OptionsExpanded;
                    fields.Visibility = pair.OptionsExpanded ? Visibility.Visible : Visibility.Collapsed;
                    expand.Content = pair.OptionsExpanded ? "‹" : "›";
                };
                settingsLayout.Children.Add(expand); Grid.SetColumn(fields, 1); settingsLayout.Children.Add(fields); Grid.SetColumn(settingsFrame, 1); layout.Children.Add(settingsFrame);
                panel.Children.Add(layout);
            }
            else panel.Children.Add(videosFrame);
            panel.Children.Add(Editors(pair));
            var pairFrame = Frame(panel);
            pairFrame.SetResourceReference(Border.BackgroundProperty, "Bg");
            pairFrames[pair] = videosFrame;
            dropFrames[pairFrame] = pair;
            pairFrame.Margin = new Thickness(0,index == 1 ? 0 : 60,0,index == pairs.Count ? 10 : 0);
            pairFrame.AllowDrop = true;
            // Handle unassigned metadata before child video rows consume the drag event.
            pairFrame.PreviewDragOver += (_, e) =>
            {
                if (dragging is { } file && CanAssignMetadata(pair, file))
                {
                    e.Effects = DragDropEffects.Move;
                    e.Handled = true;
                }
            };
            pairFrame.PreviewDrop += (_, e) =>
            {
                if (dragging is { } file && CanAssignMetadata(pair, file))
                {
                    e.Effects = DragDropEffects.Move;
                    e.Handled = true;
                    AssignMetadata(pair, file);
                }
            };            pairFrame.DragOver += (_, e) =>
            {
                bool valid = dragging is { } file && loose.Contains(file) && (pair.SourceMissing
                    ? file.Video.RpuProfile != "5" && (file.Hdr || file.Video.HasDolbyVision)
                    : pair.Donor is null && file.HasMetadata);
                e.Effects = valid ? DragDropEffects.Move : DragDropEffects.None;

                e.Handled = true;
            };

            pairFrame.Drop += (_, e) =>
            {
                SetPairFrameStatus(videosFrame, pair);
                if (dragging is { } file && loose.Contains(file))
                {
                    if (pair.SourceMissing && file.Video.RpuProfile != "5" && (file.Hdr || file.Video.HasDolbyVision))
                    {
                        loose.Remove(file);
                        pair.Donor = pair.Source;
                        pair.Source = file;
                        pair.SourceMissing = false;
                        pair.Reason = T("Manual assignment");
                        ClearAnalysis(pair);
                        Render();
                    }
                    else if (!pair.SourceMissing && pair.Donor is null && file.HasMetadata)
                    {
                        loose.Remove(file);
                        pair.Donor = file;
                        pair.Reason = T("Manual assignment");
                        ClearAnalysis(pair);
                        Render();
                    }
                }
                e.Handled = true;
            };
            list.Children.Add(pairFrame);
        }
        unassignedHost.Children.Add(new TextBlock { Text = T("Unassigned files"), Style = (Style)Application.Current.FindResource("DdvtOptionGroupTitle"), Margin = new Thickness(0,0,0,10) });
        var unassigned = new StackPanel { AllowDrop = true, MinHeight = 40 };
        unassigned.Drop += (_,e) => { if (dragging is { } file && !loose.Contains(file)) { var p = pairs.FirstOrDefault(x => x.Source == file || x.Donor == file); if (p != null) Remove(p, p.Source == file); } e.Handled = true; };
        unassigned.DragOver += (_,e) => { e.Effects = dragging is { } file && !loose.Contains(file) ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
        foreach (var file in loose) unassigned.Children.Add(FileRow(file, "", null));
        if (loose.Count == 0) unassigned.Children.Add(new TextBlock { Text = T("No files"), Foreground = DdvtPalette.Get("TextMuted") });
        var unassignedFrame = Frame(unassigned);
        unassignedFrame.SetResourceReference(Border.BackgroundProperty, "Bg");
        unassignedHost.Children.Add(unassignedFrame);
        RefreshState();
    }

    private static Border Frame(UIElement child)
    {
        var frame = new Border { Child = child };
        frame.SetResourceReference(StyleProperty, "DdvtModuleSection");
        return frame;
    }
    private static bool HasDurationMismatch(HybridPairFile source, HybridPairFile donor)
    {
        double reference = source.Video.DurationSeconds, other = donor.Video.DurationSeconds;
        return double.IsFinite(reference) && double.IsFinite(other) && reference > 0 && other > 0 &&
            Math.Abs(other - reference) / reference > 0.10;
    }

    private UIElement FileRow(HybridPairFile file, string role, Action? remove, bool durationMismatch = false)
    {
        var row = new DockPanel { MinHeight = 40, Margin = new Thickness(0), AllowDrop = true, Background = DdvtPalette.Get("ClearSurface"), Cursor = Cursors.Hand };
        var badges = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
        var formats = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var details = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        badges.Children.Add(formats);
        badges.Children.Add(details);
        void Badge(StackPanel target, string text)
        {
            var host = new TextBlock { VerticalAlignment = VerticalAlignment.Bottom };
            DetectedValueBadges.Add(host.Inlines, text, DetectedValueBadges.Green, small: true);
            target.Children.Add(host);
        }
        if (file.Hdr10Plus) Badge(formats, "HDR10+");
        if (file.Video.HasDolbyVision) Badge(formats, "Dolby Vision " + file.Video.DolbyVisionProfile);
        string? codecName = file.Video.VideoTracks.FirstOrDefault()?.Fields.GetValueOrDefault("Format");
        if (!string.IsNullOrWhiteSpace(codecName) && !codecName.Equals("N/A", StringComparison.OrdinalIgnoreCase)) Badge(details, codecName);
        if (file.Video.HasDolbyVision) Badge(details, file.Video.StreamLayout?.IsDualLayer == true ? "RPU (EL)" : "RPU");
        string time = TimeSpan.FromSeconds(Math.Max(0, file.Video.DurationSeconds)).ToString(@"hh\:mm\:ss");
        if (durationMismatch)
        {
            var label = InfoVectorBadge.WarningLabel(T("Duration") + ": ", time, (Brush)Application.Current.FindResource("HybridSkippedText"));
            var badge = new Border { Child = label, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                Padding = DetectedValueBadges.InfoPadding, Margin = DetectedValueBadges.InfoMargin,
                VerticalAlignment = VerticalAlignment.Bottom };
            badge.SetResourceReference(Border.BorderBrushProperty, "HybridSkippedBorder");
            badge.SetResourceReference(Border.BackgroundProperty, "HybridSkippedBackground");
            DdvtSharpBadge.ApplySmallInfo(badge);
            details.Children.Add(badge);
        }
        else Badge(details, time);
        if (remove != null)
        {
            var icon = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 3,5 L 17,5 M 7,5 L 7,2 13,2 13,5 M 5,7 L 6,18 14,18 15,7 M 8,8 L 8.5,15 M 12,8 L 11.5,15"),
                StrokeThickness = 1.7, Stretch = Stretch.Uniform, Width = 17, Height = 18,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
            };
            icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextMain");
            var button = new Button { Content = icon, Width = 40, Height = 40, ToolTip = T("Move to unassigned files"), Margin = new Thickness(10,0,0,0) };
            button.SetResourceReference(FrameworkElement.StyleProperty, "DdvtIconButton");
            button.Click += (_,_) => remove();
            var badgeAndButton = new DockPanel { VerticalAlignment = VerticalAlignment.Bottom };
            DockPanel.SetDock(button, Dock.Right); badgeAndButton.Children.Add(button);
            badgeAndButton.Children.Add(badges);
            DockPanel.SetDock(badgeAndButton, Dock.Right); row.Children.Add(badgeAndButton);
        }
        if (remove == null) { DockPanel.SetDock(badges, Dock.Right); row.Children.Add(badges); }
        var grip = new TextBlock { Text = "⠿", FontSize = 20, Margin = new Thickness(0,0,10,0), VerticalAlignment = VerticalAlignment.Center };
        grip.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        DockPanel.SetDock(grip, Dock.Left); row.Children.Add(grip);
        var filename = new TextBlock { ToolTip = file.Path, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        if (role.Length > 0)
        {
            var roleText = new System.Windows.Documents.Run(role + " · ");
            roleText.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Accent");
            filename.Inlines.Add(roleText);
        }
        filename.Inlines.Add(new System.Windows.Documents.Run(System.IO.Path.GetFileName(file.Path)));
        row.Children.Add(filename);
        var tileLayers = new Grid { ClipToBounds = true };
        var gloss = new Border { CornerRadius = new CornerRadius(7), Opacity = .30, IsHitTestVisible = false };
        gloss.SetResourceReference(Border.BackgroundProperty, "DdvtTileStaticGloss");
        tileLayers.Children.Add(gloss);
        row.Margin = new Thickness(8,3,8,3);
        tileLayers.Children.Add(row);
        var fileFrame = new Border { Child = tileLayers, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Margin = new Thickness(0,0,0,10) };
        fileDropFrames[fileFrame] = file;
        fileFrame.SetResourceReference(Border.BorderBrushProperty, "AccentDark");
        fileFrame.SetResourceReference(Border.BackgroundProperty, "DdvtTileSurface");
        TextShadowRules.SetDisabled(fileFrame, true);
        var lift = new System.Windows.Media.TranslateTransform();
        fileFrame.RenderTransform = lift;
        var gripGlow = new System.Windows.Media.Effects.DropShadowEffect
        {
            BlurRadius = 9, ShadowDepth = 0, Opacity = 0
        };
        grip.Effect = gripGlow;
        void AnimateCardHover(bool active)
        {
            if (fileFrame.TryFindResource("Accent") is SolidColorBrush accentBrush)
                gripGlow.Color = accentBrush.Color;
            var duration = new Duration(TimeSpan.FromMilliseconds(active ? 150 : 190));
            var easing = new System.Windows.Media.Animation.QuadraticEase
            { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut };
            lift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                new System.Windows.Media.Animation.DoubleAnimation(active ? -2 : 0, duration) { EasingFunction = easing });
            gripGlow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty,
                new System.Windows.Media.Animation.DoubleAnimation(active ? .85 : 0, duration) { EasingFunction = easing });
        }
        fileFrame.MouseEnter += (_, _) => { if (dragging is null) AnimateCardHover(true); };
        fileFrame.MouseLeave += (_, _) => AnimateCardHover(false);
        var menu = new ContextMenu();
        var copy = new MenuItem { Header = T("Copy video") };
        var paste = new MenuItem { Header = T("Paste video") };
        copy.Click += (_,_) => copied = file;
        paste.Click += (_,_) => { if (copied is { } c && c != file) Swap(c, file); };
        menu.Opened += (_,_) => paste.IsEnabled = copied is not null && copied != file;
        menu.Items.Add(copy); menu.Items.Add(paste); row.ContextMenu = menu;
        bool dragArmed = false;
        fileFrame.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && FindButton(d)) return;
            dragOrigin = e.GetPosition(this);
            dragArmed = Mouse.Capture(fileFrame, CaptureMode.Element);
        };
        fileFrame.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                dragArmed = false;
                if (Mouse.Captured == fileFrame) Mouse.Capture(null);
                return;
            }
            if (!dragArmed || dragging is not null) return;
            var point = e.GetPosition(this);
            if (Math.Abs(point.X - dragOrigin.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(point.Y - dragOrigin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            dragArmed = false;
            if (Mouse.Captured == fileFrame) Mouse.Capture(null);
            dragging = file;
            AnimateCardHover(false);
            ShowDragPreview(file);
            fileFrame.Opacity = .35;
            GiveFeedbackEventHandler feedback = (_, _) => MoveDragPreview();
            fileFrame.GiveFeedback += feedback;
            try
            {
                using var wheel = new DragWheelHook(pairScroll);
                DragDrop.DoDragDrop(fileFrame, file.Path, DragDropEffects.Move);
            }
            finally
            {
                fileFrame.GiveFeedback -= feedback;
                ClearDropHint(); HideDragPreview(); fileFrame.Opacity = 1;
                fileFrame.BorderThickness = new Thickness(1);
                fileFrame.SetResourceReference(Border.BorderBrushProperty, "AccentDark");
                dragging = null; row.Background = DdvtPalette.Get("ClearSurface");
            }
        };
        fileFrame.PreviewMouseLeftButtonUp += (_, _) =>
        {
            dragArmed = false;
            if (Mouse.Captured == fileFrame) Mouse.Capture(null);
        };
        fileFrame.LostMouseCapture += (_, _) => dragArmed = false;
        fileFrame.DragOver += (_,e) =>
        {
            bool valid = dragging is { } dragged && (remove is null
                ? !loose.Contains(dragged)
                : dragged != file && CanSwap(dragged, file));
            e.Effects = valid ? DragDropEffects.Move : DragDropEffects.None;
            if (valid) { fileFrame.SetResourceReference(Border.BorderBrushProperty, "AccentDark"); fileFrame.BorderThickness = new Thickness(1); }
            else { fileFrame.SetResourceReference(Border.BorderBrushProperty, "AccentDark"); fileFrame.BorderThickness = new Thickness(1); }
            e.Handled = true;
        };
        fileFrame.DragLeave += (_,_) => { fileFrame.SetResourceReference(Border.BorderBrushProperty, "AccentDark"); fileFrame.BorderThickness = new Thickness(1); };
        fileFrame.Drop += (_,e) =>
        {
            fileFrame.SetResourceReference(Border.BorderBrushProperty, "AccentDark");
            fileFrame.BorderThickness = new Thickness(1);
            if (dragging is { } dragged)
            {
                if (remove is null && !loose.Contains(dragged))
                {
                    var pair = pairs.FirstOrDefault(p => p.Source == dragged || p.Donor == dragged);
                    if (pair is not null) Remove(pair, pair.Source == dragged);
                }
                else if (remove is not null && dragged != file && CanSwap(dragged, file)) Swap(dragged, file);
            }
            e.Handled = true;
        };

        return fileFrame;
    }
    private static bool FindButton(DependencyObject? node)
    {
        while (node is not null)
        {
            if (node is Button) return true;
            node = node switch
            {
                ContentElement content => ContentOperations.GetParent(content)
                    ?? (content as FrameworkContentElement)?.Parent
                    ?? LogicalTreeHelper.GetParent(content),
                Visual or System.Windows.Media.Media3D.Visual3D => VisualTreeHelper.GetParent(node)
                    ?? LogicalTreeHelper.GetParent(node),
                _ => LogicalTreeHelper.GetParent(node)
            };
        }
        return false;
    }
    private void Remove(HybridPair pair, bool source)
    {
        var file = source ? pair.Source : pair.Donor;
        if (file is null) return;
        loose.Add(file);
        if (source)
        {
            if (pair.Donor is { } remaining)
            {
                pair.Source = remaining;
                pair.Donor = null;
                // The remaining metadata video retains its assigned role.
                pair.SourceMissing = true;
                ClearAnalysis(pair);
            }
            else pairs.Remove(pair);
        }
        else
        {
            pair.Donor = null;
            ClearAnalysis(pair);
        }
        notice.Children.Clear();
        Render();
    }    private bool CanSwap(HybridPairFile a, HybridPairFile b)
    {
        HybridPairFile Replace(HybridPairFile f) => f == a ? b : f == b ? a : f;
        return pairs.All(p =>
        {
            var source = Replace(p.Source);
            var donor = p.Donor is null ? null : Replace(p.Donor);
            return source == p.Source && donor == p.Donor || p.SourceMissing || Valid(new HybridPair(p.Reason, source, donor));
        });
    }
    private void Swap(HybridPairFile a, HybridPairFile b)
    {
        HybridPairFile Replace(HybridPairFile f) => f == a ? b : f == b ? a : f;
        if (pairs.Any(p =>
        {
            var source = Replace(p.Source);
            var donor = p.Donor is null ? null : Replace(p.Donor);
            return (source != p.Source || donor != p.Donor) && !p.SourceMissing && !Valid(new HybridPair(p.Reason, source, donor));
        }))
        {
            notice.Children.Clear();
            string message = pairs.Any(p => Replace(p.Source).Video.RpuProfile == "5")
                ? T("⚠ Dolby Vision Profile 5 cannot serve as the source video. Select a video with a compatible base layer.")
                : T("A single file must contain HDR10+.");
            AddNotice(message);
            return;
        }
        foreach (var p in pairs)
        {
            var source = Replace(p.Source);
            var donor = p.Donor is null ? null : Replace(p.Donor);
            if (source == p.Source && donor == p.Donor) continue;
            p.Source = source; p.Donor = donor;
            p.Reason = T("Manual assignment"); ClearAnalysis(p);
        }
        for (int i=0;i<loose.Count;i++) loose[i] = Replace(loose[i]);
        notice.Children.Clear(); Render();
    }
    private static void ClearAnalysis(HybridPair p)
    { p.AreaResult = p.SceneResult = null; p.MeasuredArea = p.EditedArea = null; p.SceneDelay = p.ScannedDelay = null; p.ScannedMatches.Clear(); p.EditedMatches.Clear(); p.AreaFailed = p.SceneFailed = false; }
}
