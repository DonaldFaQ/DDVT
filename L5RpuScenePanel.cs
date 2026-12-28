using System.Globalization;
using System.ComponentModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Media;
using DDVT.Toolset.Core.Processes;
using DDVT.Toolset.Core.Tools;

namespace DDVT.Toolset;

internal sealed class L5RpuScenePanel : DockPanel
{
    private readonly ListView _hdrList;
    private readonly TextBlock _hdrHeading, _dvHeading;
    private readonly Border _hdrColumn, _dvColumn;
    private bool _hasHdr, _hasDv;
    internal static bool SupportsSceneCuts(VideoAnalysisResult? video) =>
        video is not null && (video.HasDolbyVision || video.HasHdr10Plus);

    internal static string SceneButtonTooltip(VideoAnalysisResult video) => video.HasDolbyVision
        ? T("Read RPU scene cuts for this monitor.")
        : T("Read HDR10+ scene cuts for this monitor.");
    private readonly Button _toggle;
    private readonly TextBlock _arrow;
    private readonly TextBlock _toggleLabel;
    private readonly Border _listFrame;
    private readonly ListView _list;
    private CancellationTokenSource? _load, _hdrLoad;
    private string? _source;
    private bool _comparisonMode;
    private bool _updatingRows;
    internal void SetComparisonMode(bool enabled)
    {
        if (_comparisonMode == enabled) return;
        _comparisonMode = enabled;
        var selected = _list.SelectedItem as SceneRow;
        _updatingRows = true;
        try
        {
            foreach (var list in new[] { _list, _hdrList })
            {
                var rows = list.Items.Cast<SceneRow>().Select(row => row with { ShowArrows = enabled }).ToArray();
                list.Items.Clear();
                foreach (var row in rows) list.Items.Add(row);
                if (selected is not null && list == _list) list.SelectedItem = rows.FirstOrDefault(row => row.Frame == selected.Frame);
            }
        }
        finally { _updatingRows = false; }
        UpdateListWidth();
    }

    private void UpdateListWidth()
    {
        double MeasureText(string text, FontWeight weight)
        {
            var measure = new TextBlock { Text = text, FontSize = _list.FontSize,
                FontFamily = _list.FontFamily, FontWeight = weight };
            measure.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return measure.DesiredSize.Width;
        }
        double RowWidth(ListView list) => list.Items.Cast<SceneRow>().Select(row =>
            MeasureText(row.Number.ToString(CultureInfo.InvariantCulture), list.FontWeight) + 6 +
            MeasureText(row.Frame.ToString(CultureInfo.InvariantCulture), list.FontWeight))
            .DefaultIfEmpty(0).Max();
        double rowPadding = 26 + SystemParameters.VerticalScrollBarWidth;
        double titleWidth = MeasureText(T("Scene cuts"), FontWeights.SemiBold);
        double arrows = _comparisonMode ? 54 : 0;
        // Include row padding, the gap between numbers and the scrollbar.
        double hdrWidth = Math.Max(MeasureText("HDR10+", FontWeights.SemiBold) + 16,
            RowWidth(_hdrList) + arrows + rowPadding);
        double dvWidth = Math.Max(MeasureText("Dolby Vision", FontWeights.SemiBold) + 16,
            Math.Max(titleWidth + 16, RowWidth(_list) + arrows + rowPadding));
        _hdrColumn.Width = Math.Ceiling(hdrWidth);
        _dvColumn.Width = Math.Ceiling(dvWidth);
        _listFrame.Width = (_hasHdr ? _hdrColumn.Width : 0) + (_hasDv ? _dvColumn.Width : 0);
    }
    internal bool IsLoadedFor(string source, bool hdr = false) => _source == source && (hdr ? _hasHdr : _hasDv);
    internal bool IsLoading => _load is not null || _hdrLoad is not null;
    internal bool HasLoadedScenes => _hasHdr || _hasDv;
    private Action<long>? _navigate;
    internal Action<long>? ShowOnMonitor1 { get; set; }
    internal Action<long>? ShowOnMonitor2 { get; set; }
    internal event Action<bool>? ExpandedChanged;
    internal event Action? ScenesChanged;
    internal long[]? GetFrames(bool hdr) => (hdr ? _hasHdr : _hasDv)
        ? (hdr ? _hdrList : _list).Items.Cast<SceneRow>().Select(row => row.Frame).ToArray() : null;

    internal void SetFrameComparison(bool hdr, HashSet<long>? otherFrames)
    {
        foreach (SceneRow row in (hdr ? _hdrList : _list).Items)
            row.SetMatch(otherFrames is null ? null : otherFrames.Contains(row.Frame));
    }
    internal double ExpansionWidth => _listFrame.Width + _listFrame.Margin.Left + _listFrame.Margin.Right;

    internal L5RpuScenePanel(UIElement monitor, FrameworkElement screenFrame)
    {
        LastChildFill = true;
        var rowFactory = new FrameworkElementFactory(typeof(SceneCutRowView));
        _list = new ListView { ItemTemplate = new DataTemplate { VisualTree = rowFactory },
            Background = DdvtPalette.Get("Bg"), Foreground = DdvtPalette.Get("TextMain"),
            BorderThickness = new Thickness(0) };
        ScrollViewer.SetVerticalScrollBarVisibility(_list, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        var itemStyle = new Style(typeof(ListViewItem),
            (Style)Application.Current.FindResource("DdvtSceneCutRow"));
        itemStyle.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding(nameof(SceneRow.Hint))));
        _list.ItemContainerStyle = itemStyle;
        var heading = new TextBlock { Text = T("Scene cuts"), Foreground = DdvtPalette.Get("TextMain"),
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 8, 8, 4) };
        _hdrList = new ListView { ItemTemplate = _list.ItemTemplate, Background = _list.Background,
            Foreground = _list.Foreground, BorderThickness = new Thickness(0), ItemContainerStyle = itemStyle };
        ScrollViewer.SetVerticalScrollBarVisibility(_hdrList, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(_hdrList, ScrollBarVisibility.Disabled);
        _hdrHeading = new TextBlock { Text = "HDR10+", FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 8, 8, 4) };
        _dvHeading = new TextBlock { Text = "RPU", FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 8, 8, 4) };
        var hdrBody = new DockPanel(); SetDock(_hdrHeading, Dock.Top); hdrBody.Children.Add(_hdrHeading); hdrBody.Children.Add(_hdrList);
        var dvBody = new DockPanel(); SetDock(_dvHeading, Dock.Top); dvBody.Children.Add(_dvHeading); dvBody.Children.Add(_list);
        _hdrColumn = new Border { Child = hdrBody, Visibility = Visibility.Collapsed };
        _dvColumn = new Border { Child = dvBody, Visibility = Visibility.Collapsed };
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        columns.Children.Add(_hdrColumn); Grid.SetColumn(_dvColumn, 1); columns.Children.Add(_dvColumn);
        var body = new DockPanel();
        SetDock(heading, Dock.Top);
        body.Children.Add(heading);
        body.Children.Add(columns);
        _listFrame = new Border { Width = 265, Visibility = Visibility.Collapsed, Child = body,
            BorderBrush = DdvtPalette.Get("TextMuted"), BorderThickness = new Thickness(1),
            Margin = new Thickness(3, 0, 0, 0) };
        _listFrame.SetBinding(FrameworkElement.HeightProperty, new Binding(nameof(ActualHeight)) { Source = screenFrame });
        _arrow = new TextBlock { Text = "▶", HorizontalAlignment = HorizontalAlignment.Center };
        _toggleLabel = new TextBlock { LayoutTransform = new RotateTransform(90), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom };
        var cutsLabel = new TextBlock { Text = T("Scene cuts"), LayoutTransform = new RotateTransform(90),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        var toggleContent = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        toggleContent.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        toggleContent.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        toggleContent.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(_arrow, 1);
        Grid.SetRow(cutsLabel, 2);
        toggleContent.Children.Add(_toggleLabel);
        toggleContent.Children.Add(_arrow);
        toggleContent.Children.Add(cutsLabel);
        _arrow.IsVisibleChanged += (_, e) =>
        {
            if ((bool)e.NewValue) PulseArrow();
            else _arrow.BeginAnimation(UIElement.OpacityProperty, null);
        };
        var toggleView = new Viewbox { Child = toggleContent, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        _toggle = new Button { Width = 26, Padding = new Thickness(2), Content = toggleView, Visibility = Visibility.Collapsed,
            Background = DdvtPalette.Get("Bg"), Foreground = DdvtPalette.Get("TextMain"),
            VerticalAlignment = VerticalAlignment.Stretch, ToolTip = T("Show or hide RPU scene cuts.") };
        // Continue the monitor bezel into a clickable edge.
        var bezel = new FrameworkElementFactory(typeof(Border));
        bezel.SetValue(Border.BackgroundProperty, (screenFrame as Panel)?.Children.OfType<Border>().FirstOrDefault()?.Background ?? DdvtPalette.Get("Bg"));
        bezel.SetValue(Border.BorderBrushProperty, DdvtPalette.Get("TextMuted"));
        bezel.SetValue(Border.BorderThicknessProperty, new Thickness(0, 1, 1, 1));
        bezel.SetValue(Border.CornerRadiusProperty, new CornerRadius(0, 8, 8, 0));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        bezel.AppendChild(presenter);
        _toggle.Template = new ControlTemplate(typeof(Button)) { VisualTree = bezel };
        System.Windows.Automation.AutomationProperties.SetName(_toggle, T("Show scene cuts"));
        screenFrame.SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width > 0) _toggle.Width = 26 * e.NewSize.Width / L5MonitorChrome.StandardOuterWidth;
        };
        _toggle.SetBinding(FrameworkElement.HeightProperty, new Binding(nameof(ActualHeight)) { Source = screenFrame });
        _toggle.VerticalAlignment = VerticalAlignment.Top;
        _listFrame.VerticalAlignment = VerticalAlignment.Top;
        var togglePosition = new TranslateTransform();
        var listPosition = new TranslateTransform();
        _toggle.RenderTransform = togglePosition;
        _listFrame.RenderTransform = listPosition;
        LayoutUpdated += (_, _) =>
        {
            if (!screenFrame.IsVisible || !IsVisible || PresentationSource.FromVisual(this) != PresentationSource.FromVisual(screenFrame)) return;
            double top = screenFrame.TranslatePoint(new Point(0, 0), this).Y;
            double right = screenFrame.TranslatePoint(new Point(screenFrame.ActualWidth, 0), this).X;
            double toggleLeft = _toggle.TranslatePoint(new Point(0, 0), this).X;
            if (Math.Abs(right - toggleLeft) > 0.1) togglePosition.X += right - toggleLeft;
            if (_listFrame.Visibility == Visibility.Visible)
            {
                double listLeft = _listFrame.TranslatePoint(new Point(0, 0), this).X;
                double listTarget = right + _toggle.ActualWidth + _listFrame.Margin.Left;
                if (Math.Abs(listTarget - listLeft) > 0.1) listPosition.X += listTarget - listLeft;
            }
            double toggleTop = _toggle.TranslatePoint(new Point(0, 0), this).Y;
            double listTop = _listFrame.Visibility == Visibility.Visible ? _listFrame.TranslatePoint(new Point(0, 0), this).Y : top;
            if (Math.Abs(top - toggleTop) > 0.1) togglePosition.Y += top - toggleTop;
            if (Math.Abs(top - listTop) > 0.1) listPosition.Y += top - listTop;
        };
        _toggle.Click += (_, _) => SetExpanded(_listFrame.Visibility != Visibility.Visible);
        SetDock(_listFrame, Dock.Right);
        SetDock(_toggle, Dock.Right);
        Children.Add(_listFrame);
        Children.Add(_toggle);
        Children.Add(monitor);
        _list.SelectionChanged += (_, _) =>
        {
            if (!_updatingRows && _list.SelectedItem is SceneRow row) _navigate?.Invoke(row.Frame);
        };
        _hdrList.SelectionChanged += (_, _) =>
        {
            if (!_updatingRows && _hdrList.SelectedItem is SceneRow row) _navigate?.Invoke(row.Frame);
        };
        Unloaded += (_, _) => { _load?.Cancel(); _hdrLoad?.Cancel(); };
    }

    private void SetExpanded(bool expanded)
    {
        _listFrame.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        _arrow.Text = expanded ? "◀" : "▶";
        PulseArrow();
        ExpandedChanged?.Invoke(expanded);
    }

    private void PulseArrow() => _arrow.BeginAnimation(UIElement.OpacityProperty,
        new DoubleAnimation(1, 0.25, TimeSpan.FromMilliseconds(700))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });

    internal void Reset()
    {
        _load?.Cancel();
        _hdrLoad?.Cancel();
        _load = null;
        _hdrLoad = null;
        _source = null;
        _navigate = null;
        if (_listFrame.Visibility == Visibility.Visible) SetExpanded(false);
        _toggle.Visibility = Visibility.Collapsed;
        _list.Items.Clear();
        _hdrList.Items.Clear();
        _hasHdr = _hasDv = false;
        _hdrColumn.Visibility = _dvColumn.Visibility = Visibility.Collapsed;
        ScenesChanged?.Invoke();
    }

    internal async Task LoadAsync(string source, VideoAnalysisResult video, Action<long> navigate,
        IProgress<double?>? progress = null, bool hdr = false, string? metadataPath = null, int? rpuStreamIndex = null)
    {
        if (_source == source && (hdr ? _hasHdr : _hasDv))
        {
            _navigate = navigate;
            SetExpanded(true);
            return;
        }
        if (_source != source) Reset();
        _source = source;
        if (hdr) _hdrLoad?.Cancel(); else _load?.Cancel();
        var load = new CancellationTokenSource();
        if (hdr) _hdrLoad = load; else _load = load;
        try
        {
            string dataSource = metadataPath ?? source;
            var cuts = await SessionSceneCutsCache.GetAsync(dataSource,
                (sharedToken, sharedProgress) => ReadCutsAsync(dataSource, video, sharedToken, sharedProgress, hdr),
                progress, load.Token, hdr,
                !hdr && metadataPath is null ? rpuStreamIndex : null);
            if (load.IsCancellationRequested || (hdr ? _hdrLoad : _load) != load) return;
            if (cuts.Length == 0) return;
            RestoreCached(source, cuts, navigate, hdr);
        }
        finally
        {
            if (hdr && _hdrLoad == load) _hdrLoad = null;
            if (!hdr && _load == load) _load = null;
            load.Dispose();
        }
    }

    internal void RestoreCached(string source, long[] cuts, Action<long> navigate, bool hdr = false)
    {
        if (cuts.Length == 0 || (hdr ? _hasHdr : _hasDv)) return;
        bool expanded = _listFrame.Visibility == Visibility.Visible;
        if (expanded) SetExpanded(false);
        _source = source;
        _navigate = navigate;
        var target = hdr ? _hdrList : _list;
        for (int i = 0; i < cuts.Length; i++) target.Items.Add(new SceneRow(i + 1, cuts[i],
            frame => _navigate?.Invoke(frame), frame => ShowOnMonitor1?.Invoke(frame),
            frame => ShowOnMonitor2?.Invoke(frame), _comparisonMode));
        if (hdr) _hasHdr = true; else _hasDv = true;
        _toggleLabel.Text = _hasDv && _hasHdr ? T("RPU") + " / " + T("HDR10+") : _hasDv ? T("RPU") : T("HDR10+");
        _hdrColumn.Visibility = _hasHdr ? Visibility.Visible : Visibility.Collapsed;
        _dvColumn.Visibility = _hasDv ? Visibility.Visible : Visibility.Collapsed;
        UpdateListWidth();
        _toggle.Visibility = Visibility.Visible;
        if (expanded) SetExpanded(true);
        ScenesChanged?.Invoke();
    }

    private sealed record SceneRow(int Number, long Frame, Action<long> Navigate, Action<long> Left, Action<long> Right, bool ShowArrows) : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        private bool? _match;
        public Brush FrameBrush => DdvtPalette.Get(_match is null ? "TextMain" : _match.Value ? "SuccessText" : "HybridSkippedText");
        public void SetMatch(bool? match)
        {
            if (_match == match) return;
            _match = match;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FrameBrush)));
        }
        public string Hint => T("Scene cuts") + " #" + Number.ToString(CultureInfo.InvariantCulture)
            + Environment.NewLine + T("Frames") + ": " + Frame.ToString(CultureInfo.InvariantCulture);
    }

    private sealed class SceneCutRowView : StackPanel
    {
        public SceneCutRowView()
        {
            Orientation = Orientation.Horizontal;
            var labels = new StackPanel { Orientation = Orientation.Horizontal };
            var number = new TextBlock { Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            number.SetBinding(TextBlock.TextProperty, new Binding(nameof(SceneRow.Number)));
            var frame = new TextBlock { VerticalAlignment = VerticalAlignment.Center,
                Cursor = System.Windows.Input.Cursors.Hand };
            frame.SetBinding(TextBlock.TextProperty, new Binding(nameof(SceneRow.Frame)));
            var frameStyle = new Style(typeof(TextBlock));
            frameStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, new Binding(nameof(SceneRow.FrameBrush))));
            var selected = new DataTrigger
            {
                Binding = new Binding("IsSelected") { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ListViewItem), 1) },
                Value = true
            };
            selected.Setters.Add(new Setter(TextBlock.ForegroundProperty, Application.Current.FindResource("PaletteProgressFill")));
            frameStyle.Triggers.Add(selected);
            frame.Style = frameStyle;
            frame.MouseLeftButtonUp += (_, e) =>
            {
                if (DataContext is SceneRow row)
                {
                    row.Navigate(row.Frame);
                }
                e.Handled = true;
            };
            var frameHitArea = new Border { Background = Brushes.Transparent, Child = frame,
                Padding = new Thickness(4, 0, 6, 0), ToolTip = T("Go to this scene cut") };
            ToolTipService.SetInitialShowDelay(frameHitArea, 300);
            labels.Children.Add(number); labels.Children.Add(frameHitArea);
            Children.Add(labels);
            var motion = new TranslateTransform();
            frame.RenderTransform = motion;
            bool activated = false;
            void AnimateHighlight(int direction)
            {
                if (activated) return;
                motion.BeginAnimation(TranslateTransform.XProperty,
                    new DoubleAnimation(0, direction * 4, TimeSpan.FromMilliseconds(220))
                    { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            }
            void StopHighlight()
            {
                motion.BeginAnimation(TranslateTransform.XProperty, null);
            }
            void StopForArrow()
            {
                activated = true;
                StopHighlight();
            }
            frameHitArea.MouseEnter += (_, _) => { activated = false; AnimateHighlight(1); };
            frameHitArea.MouseLeave += (_, _) => { StopHighlight(); activated = false; };
            Unloaded += (_, _) => StopHighlight();
            var left = L5EditorWindow.MeasurementArrow(T("Show this scene cut on monitor 1"), -1);
            var right = L5EditorWindow.MeasurementArrow(T("Show this scene cut on monitor 2"), 1);
            left.Width = right.Width = 26;
            left.Height = right.Height = 26;
            ToolTipService.SetInitialShowDelay(left, 300);
            ToolTipService.SetInitialShowDelay(right, 300);
            left.Margin = new Thickness(0);
            right.Margin = new Thickness(2, 0, 0, 0);
            var arrowVisibility = new Binding(nameof(SceneRow.ShowArrows)) { Converter = new BooleanToVisibilityConverter() };
            left.SetBinding(UIElement.VisibilityProperty, arrowVisibility);
            right.SetBinding(UIElement.VisibilityProperty, new Binding(nameof(SceneRow.ShowArrows)) { Converter = new BooleanToVisibilityConverter() });
            left.MouseEnter += (_, _) => StopForArrow();
            right.MouseEnter += (_, _) => StopForArrow();
            left.Click += (_, e) => { activated = true; StopHighlight(); if (DataContext is SceneRow row) row.Left(row.Frame); e.Handled = true; };
            right.Click += (_, e) => { activated = true; StopHighlight(); if (DataContext is SceneRow row) row.Right(row.Frame); e.Handled = true; };
            Children.Add(left); Children.Add(right);
        }
    }

    private static async Task<long[]> ReadCutsAsync(string source, VideoAnalysisResult video, CancellationToken token,
        IProgress<double?>? progress, bool hdr)
    {
        var tools = new ToolLocator();
        var runner = new ProcessRunner();
        if (hdr)
        {
            progress?.Report(null);
            using var measuredHdr = new DemuxProgress(runner, update =>
            {
                if (update.Percent is int percent) progress?.Report(percent);
            });
            if (long.TryParse(video.FrameCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out long hdrFrames))
                measuredHdr.SetFrameTotal(hdrFrames);
            measuredHdr.BeginContainerPass();
            using var hdrTemp = TempArtifactRegistry.BeginOperation();
            string json = source;
            if (!Path.GetExtension(source).Equals(".json", StringComparison.OrdinalIgnoreCase))
            {
                json = Path.Combine(hdrTemp.DirectoryPath, "hdr-scenes.json");
                await new Hdr10PlusStreamExtractor(tools, runner).ExtractAsync(source,
                    video.SelectedVideoStreamIndex ?? video.StreamLayout?.BaseLayerIndex, json, token,
                    preferFfmpegTunneling: true, onContainerFallback: measuredHdr.BeginContainerPass);
            }
            var hdrCuts = (await Hdr10PlusSceneCuts.ReadAsync(json, token)).ToList();
            progress?.Report(100);
            if (hdrCuts.Count > 0 && hdrCuts[0] == 0) hdrCuts.RemoveAt(0);
            return hdrCuts.Select(frame => checked(frame + 1)).ToArray();
        }
        using var measured = new DemuxProgress(runner, update =>
        {
            // dovi_tool reports progress for the extraction pass. Its scene export
            // does not expose a percentage, so do not allocate it half the bar.
            if (update.Percent is int percent)
                progress?.Report(percent);
        });
        if (long.TryParse(video.FrameCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out long frameCount))
            measured.SetFrameTotal(frameCount);
        void NextStage()
        {
            progress?.Report(null);
        }
        using var temp = TempArtifactRegistry.BeginOperation();
        string rpu = Path.Combine(temp.DirectoryPath, "RPU.bin");
        string scenes = Path.Combine(temp.DirectoryPath, "scenes.txt");
        string extension = Path.GetExtension(source).ToLowerInvariant();
        if (extension == ".bin") rpu = source;
        else
        {
            var extractor = new RpuExtractor(tools, runner);
            measured.BeginDirectPass();
            if (video.IsRawElementaryStream)
                await extractor.ExtractFromHevcAsync(source, rpu, cancellationToken: token, captureTerminal: true);
            else
            {
                var streams = await new StreamAnalyzer(tools, runner).AnalyzeAsync(source, token);
                if (streams.HevcStreams.Count == 0) throw new InvalidDataException(T("No HEVC stream was found for Dolby Vision RPU extraction."));
                await extractor.ExtractFromContainerAsync(source,
                    video.SelectedVideoStreamIndex ?? (streams.IsDualLayer ? streams.EnhancementLayerIndex : streams.BaseLayerIndex),
                    rpu, cancellationToken: token, showProgress: true,
                    singleVideo: streams.AllVideoStreams.Count == 1, allowNativeFallback: false);
            }
            NextStage();
        }
        string tool = tools.Find("dovi_tool.exe") ?? throw new FileNotFoundException("dovi_tool.exe");
        measured.BeginDirectPass();
        var result = await runner.RunAsync(tool, new[] { "export", "-i", rpu, "-d", "scenes=" + scenes },
            cancellationToken: token, captureTerminal: true);
        if (result.ExitCode != 0 || !File.Exists(scenes))
            throw new InvalidDataException(T("The RPU scene-cut export was not created."));
        progress?.Report(100);
        string text = await File.ReadAllTextAsync(scenes, token);
        var values = Regex.Matches(text, @"\d+").Select(m => long.Parse(m.Value, CultureInfo.InvariantCulture)).ToList();
        if (values.Count > 0 && values[0] == 0) values.RemoveAt(0);
        // dovi_tool exports zero-based indices, while the editor displays frame 1 first.
        return values.Distinct().Order().Select(frame => checked(frame + 1)).ToArray();
    }
}
