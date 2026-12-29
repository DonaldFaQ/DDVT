using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Settings;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ShapePath = System.Windows.Shapes.Path;

namespace DDVT.Toolset;

internal sealed partial class L5EditorWindow : Window
{
    private readonly L5EditSurface _surface;
    private readonly TextBox[] _fields;
    private readonly TextBlock _error;
    private readonly int _width, _height;
    private readonly ActiveArea _video;
    private bool _sync;
    private ActiveArea _area;
    private readonly Button _eye, _reset, _rescan;
    private readonly Button _apply;
    private readonly Button _handoff;
    private ActiveArea _initialArea;
    private bool _validInput = true, _applying;
    private bool _applyPulsing;
    private bool _applyAvailable = true;
    private Func<ActiveArea?, long, Task>? _applyRequested;
    private long _initialSingleDelay;
    private readonly ActiveArea _startingArea;
    private Func<string, string, ActiveArea, int, Task>? _hybridHandoff;
    internal void ConfigureHybridHandoff(Func<string, string, ActiveArea, int, Task> handoff)
    {
        _hybridHandoff = handoff;
        UpdateApplyButton();
    }
    private bool CanHandOffToHybrid =>
        _hybridHandoff is not null && _hasSecondSource &&
        _frameSource is string source && _referenceMonitor?.SourcePath is string donor &&
        File.Exists(source) && File.Exists(donor) &&
        !string.Equals(Path.GetFullPath(source), Path.GetFullPath(donor), StringComparison.OrdinalIgnoreCase) &&
        Path.GetExtension(source).ToLowerInvariant() is ".mkv" or ".mp4" &&
        Path.GetExtension(donor).ToLowerInvariant() is ".mkv" or ".mp4" &&
        !string.Equals(_previewVideo.RpuProfile, "5", StringComparison.OrdinalIgnoreCase) &&
        !System.Text.RegularExpressions.Regex.IsMatch(_previewVideo.DolbyVisionProfile ?? "", @"\bProfile\s+5\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase) &&
        _referenceMonitor.Video is { } video && (video.HasDolbyVision || video.HasHdr10Plus);
    internal void ConfigureApply(Func<ActiveArea?, long, Task> apply, ActiveArea? reference, long initialDelay = 0)
    {
        _initialArea = reference ?? _initialArea;
        _initialSingleDelay = _singleSceneDelay = initialDelay;
        _applyRequested = apply;
        _apply.Visibility = Visibility.Visible;
        UpdateApplyButton();
    }
    internal void SetApplyAvailable(bool available) { _applyAvailable = available; UpdateApplyButton(); }
    private void UpdateApplyButton()
    {
        if (_apply is null || _handoff is null) return;
        bool handoff = _hasSecondSource && CanHandOffToHybrid;
        UpdateApplyDelayTooltip(_singleDelayVisible && _singleSceneDelay != 0);
        bool delayChanged = !_hasSecondSource && _singleSceneDelay != _initialSingleDelay;
        _apply.IsEnabled = _applyRequested is not null && _applyAvailable && _validInput && !_applying &&
            (_area != _initialArea || delayChanged);
        _handoff.IsEnabled = handoff && _validInput && !_applying;
        _apply.Visibility = _apply.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        _handoff.Visibility = _handoff.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
        bool pulse = _apply.IsEnabled && !_area.Matches(_video);
        if (pulse != _applyPulsing)
        {
            _applyPulsing = pulse;
            _apply.BeginAnimation(UIElement.OpacityProperty, pulse
                ? new DoubleAnimation(1.0, 0.55, TimeSpan.FromMilliseconds(850))
                    { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever }
                : null);
        }
        _apply.Margin = new Thickness(5);
        _handoff.Margin = new Thickness(5);
    }

    private static FrameworkElement CreateApplyIcon(bool handoff)
    {
        var icon = new Grid { Width = 24, Height = 24 };
        if (handoff)
        {
            icon.Children.Add(new System.Windows.Controls.Image
            {
                Source = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/Hybrid.ico")),
                Width = 22, Height = 22, Stretch = Stretch.Uniform
            });
        }
        else
        {
            icon.Children.Add(new Viewbox
            {
                Width = 20, Height = 16, VerticalAlignment = VerticalAlignment.Top,
                Child = DynamicRangeVectorBadge.DolbySymbol(DdvtPalette.Get("TextMain"))
            });
            icon.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 2,7 L 7,2 9,4 4,9 1,10 Z M 6,3 L 8,5"),
                Stroke = DdvtPalette.Get("TextMain"), StrokeThickness = 1.4,
                Width = 10, Height = 10, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom
            });
        }
        return icon;
    }
    private readonly Grid _scanStatus;
    private bool _indexedBusy, _referenceIndexedBusy;
    private double? _primaryIndexProgress, _referenceIndexProgress;
    private double? _primarySceneProgress, _referenceSceneProgress;
    private int _primarySceneBusy, _referenceSceneBusy;
    private double? _initialScanProgress;
    private readonly Dictionary<Button, (bool Reference, double? Value)> _sceneProgress = new();
    private int _screenshotBusy, _referenceOperationBusy;
    private L5RpuScenePanel? _primaryScenes, _referenceScenes;
    private readonly ProgressBar _scanProgress;
    private readonly TextBlock _scanPercent;
    private readonly ProgressBar _referenceProgress;
    private readonly TextBlock _referencePercent;
    private readonly CancellationTokenSource _scanLifetime = new();
    private readonly IconPositionPanel _toolbarButtons;
    private readonly Slider _frameSlider = new();
    private L5FrameStepRuler? _primaryFrameRuler;
    private readonly TextBox _frameInput = new();
    private readonly System.Windows.Threading.DispatcherTimer _liveTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly System.Windows.Threading.DispatcherTimer _idleTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private CancellationTokenSource? _frameRender;
    private CancellationTokenSource? _framePrefetch;
    private readonly Dictionary<long, System.Windows.Media.Imaging.BitmapSource> _frameCache = new();
    private readonly int _frameBufferCount = DDVT.Toolset.Core.Settings.ProcessingSettings.L5FrameBufferFrames;
    private string? _frameSource;
    private readonly TextBlock _primaryFileName = new();
    private readonly L5MeasurementMarker _measurementMarker = new();
    private readonly L5SceneCutTextButton _sceneCutTextButton;
    private readonly L5IndexedPreview _indexedPreview = new();
    private readonly L5ScreenshotWarmup _screenshotWarmup = new();
    private readonly L5IndexedPreview _nativeScreenshotPreview = new();
    private readonly L5MeasurementFlash _measurementFlash = new();
    private readonly List<(long First, long Second, string Note)> _measurements = new();
    private static readonly Dictionary<string, List<(long First, long Second, string Note)>> SessionMeasurements = new(StringComparer.OrdinalIgnoreCase);
    private string? _measurementSourceKey;
    private long? _pendingHybridDelay;
    private readonly List<(long FirstFrame, long SecondFrame, Button Left, Button Right)> _measurementArrows = new();
    private readonly StackPanel _measurementRows = new();
    private readonly Border _measurementList = new();
    private (int Monitor, long Frame)? _pendingMeasurement;
    private L5ReferenceMonitor? _referenceMonitor;
    private bool _hasSecondSource, _syncSecondFrame;
    private readonly TextBox _delayBox = new();
    private long _singleSceneDelay;
    private bool _singleDelayVisible;

    private readonly StackPanel _delayPanel = new() { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed };
    private long _requestedFrame = 1, _lastLiveFrame;
    private bool _syncFrame, _frameClosed;
    private readonly TextBlock _previewInfoLeft = new();
    private readonly VideoAnalysisResult _previewVideo;
    private bool _showVideoLabels, _scanning;
    private TaskCompletionSource<long>? _primaryScanFinished;
    internal Func<IProgress<double>, CancellationToken, Task<ImageSource?>>? RescanRequested { get; set; }
    internal event Action<ActiveArea>? AreaChanged;
    internal event Action<ImageSource>? PreviewChanged;
    internal event Action? PreviewFailed;

    internal L5EditorWindow(Window owner, int width, int height, ImageSource? image, ActiveArea video, ActiveArea area, VideoAnalysisResult previewVideo, bool warnProfile7 = false)
    {
        _width = width; _height = height; _video = video; _previewVideo = previewVideo;
        _area = Clamp(area, width, height);
        _initialArea = _startingArea = _area;
        Owner = owner;
        Title = DdvtWindowTitle.L5Editor;
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/DDVT.ico"));
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SizeToContent = SizeToContent.Manual;
        ResizeMode = ResizeMode.CanResize;
        double videoAspect = L5DisplayAspect.Get(previewVideo, width, height);
        Rect workArea = SystemParameters.WorkArea;
        AdaptiveWindowSizing.Initialize(this);
        Background = DdvtPalette.Get("Bg");
        Foreground = DdvtPalette.Get("TextMain");
        var root = new Grid { Margin = new Thickness(10) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _surface = new L5EditSurface {
            VideoWidth = width, VideoHeight = height, DisplayAspect = videoAspect, Video = video, Area = _area, Image = image };
        _surface.AreaChanged += value => SetArea(value, true);
        // Vector TV enclosure. The editor surface stays inside the screen so
        // mouse coordinates and L5 pixel measurements remain unchanged.
        var bezelBrush = new LinearGradientBrush(
            new GradientStopCollection
            {
                new(Color.FromRgb(72, 83, 91), 0),
                new(Color.FromRgb(29, 38, 45), 0.12),
                new(Color.FromRgb(16, 23, 29), 0.82),
                new(Color.FromRgb(44, 55, 63), 1)
            }, new Point(0, 0), new Point(0, 1));
        var previewContent = new Grid();
        previewContent.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        previewContent.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        previewContent.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        // Keep the display at 16:9 even when the surrounding window changes shape.
        // The source is fitted inside it so pixel coordinates follow the image.
        var pictureLayer = new Grid();
        var sourceLayer = new Grid();
        var sourceFrame = new L5PictureFrame { Aspect = videoAspect, Child = sourceLayer };
        pictureLayer.Children.Add(sourceFrame);
        sourceLayer.Children.Add(_surface);
        var cropMargins = new L5CroppedAreaOverlay
        {
            VideoAspect = videoAspect, ImageSource = image
        };
        pictureLayer.Children.Add(cropMargins);
        _surface.ImageChanged += () => cropMargins.ImageSource = _surface.Image;
        _surface.ZoomChanged += zoomed => cropMargins.Visibility = zoomed ? Visibility.Collapsed : Visibility.Visible;
        var pictureFrame = new L5PictureFrame { Aspect = L5PictureFrame.ScreenAspect, Child = pictureLayer };
        var pictureArea = new Grid { Background = DdvtPalette.Get("LetterboxMatte"), ClipToBounds = true };
        pictureArea.Children.Add(pictureFrame);
        Grid.SetRow(pictureArea, 1);
        previewContent.Children.Add(pictureArea);
        var frameControls = new Grid { Height = 49, Margin = new Thickness(0, 3, 0, 0) };
        frameControls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        frameControls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        frameControls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        frameControls.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
        frameControls.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
        _frameSlider.Minimum = 1;
        _frameSlider.Maximum = L5FrameDisplay.ResolveTotal(previewVideo);
        _frameSlider.Value = 1;
        _frameSlider.SmallChange = _frameSlider.LargeChange = _frameSlider.TickFrequency = 1;
        _frameSlider.IsSnapToTickEnabled = true;
        _frameSlider.Visibility = Visibility.Visible;
        _frameSlider.IsEnabled = _frameSlider.Maximum > 1 && ActiveAreaPreviewService.TryFrameRate(previewVideo.FrameRate, out _);
        _frameInput.ToolTip = T("Enter the frame number and press Enter."); _frameSlider.ToolTip = T("Drag the slider to select a frame."); _frameInput.Width = 90; _frameInput.Height = 28;
        _frameInput.Style = (Style)FindResource("DdvtNumericInput");
        _frameInput.FontSize = 14;
        _frameInput.Margin = new Thickness(10, 0, 0, 0);
        L5FrameDisplay.Set(_frameInput, 1, (long)_frameSlider.Maximum);
        _frameInput.IsEnabled = _frameSlider.IsEnabled;
        Grid.SetColumn(_frameInput, 1);
        Grid.SetRowSpan(_frameInput, 2);
        _frameInput.VerticalAlignment = VerticalAlignment.Center;
        var frameScale = new FrameRuler((long)_frameSlider.Maximum)
        {
            IsHitTestVisible = false,
            Margin = new Thickness(8, 0, 8, 0)
        };
        frameControls.RowDefinitions[1].Height = new GridLength(0);
        var frameScaleHost = _primaryFrameRuler = new L5FrameStepRuler(frameScale, direction =>
        {
            _frameSlider.Value = Math.Clamp(_requestedFrame + direction, (long)_frameSlider.Minimum, (long)_frameSlider.Maximum);
        }, 1) { Visibility = Visibility.Visible };
        Grid.SetRow(frameScaleHost, 1);
        frameControls.Children.Add(_frameSlider); frameControls.Children.Add(_frameInput);
        frameControls.Children.Add(frameScaleHost);
        Grid.SetRow(frameControls, 2); previewContent.Children.Add(frameControls);
        sourceLayer.Children.Add(_measurementFlash);
        var primaryHint = L5MeasurementHover.Create(_surface, () => _hasSecondSource);
        sourceLayer.Children.Add(primaryHint);
        var screenshotButton = _screenshotButton = CreateScreenshotButton();
        System.Windows.Controls.Panel.SetZIndex(screenshotButton, 10);
        pictureLayer.Children.Add(screenshotButton);
        screenshotButton.Click += async (_, _) => await SaveScreenshotAsync(screenshotButton);
        _sceneCutTextButton = new L5SceneCutTextButton(frames => SetTextSceneCuts(frames, 1));
        System.Windows.Controls.Panel.SetZIndex(_sceneCutTextButton, 10);
        pictureLayer.Children.Add(_sceneCutTextButton);
        _comparisonSwitch = CreateComparisonSwitch();
        System.Windows.Controls.Panel.SetZIndex(_comparisonSwitch, 10);
        pictureLayer.Children.Add(_comparisonSwitch);
        var primaryRpuButton = _primaryRpuButton = CreateRpuSceneButton();
        primaryRpuButton.Visibility = _previewVideo.HasDolbyVision ? Visibility.Visible : Visibility.Collapsed;
        primaryRpuButton.ToolTip = T("Read RPU scene cuts for this monitor.") + " · " + T("Monitor 1");
        primaryRpuButton.Click += async (_, _) =>
        {
            if (_frameSource is string source)
                await OpenRpuScenesAsync(primaryRpuButton, source, _previewVideo, frame =>
                {
                    if (_frameSource == source) NavigateSceneCut(frame, 1);
                });
        };
        var primaryHdrButton = _primaryHdrButton = CreateHdrSceneButton();
        primaryHdrButton.Visibility = HasHdrScenes(_previewVideo) ? Visibility.Visible : Visibility.Collapsed;
        primaryHdrButton.Click += async (_, _) =>
        {
            if (_frameSource is string source)
                await OpenRpuScenesAsync(primaryHdrButton, source, _previewVideo, frame => NavigateSceneCut(frame, 1));
        };
        var notices = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        _scanStatus = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
            Visibility = Visibility.Collapsed };
        _indexedPreview.BusyChanged += busy =>
        {
            _indexedBusy = busy;
            if (!busy) _primaryIndexProgress = null;
            RefreshSharedProgress();
        };
        _indexedPreview.IndexProgressChanged += value =>
        {
            if (!_indexedBusy) return;
            _primaryIndexProgress = value;
            RefreshSharedProgress();
        };
        sourceLayer.Children.Add(_measurementMarker);
        var measurementMenu = new ContextMenu();
        var markPrimary = new MenuItem { Header = T("Set measurement point") };
        var undoPrimary = new MenuItem { Header = T("Remove last measurement point") };
        markPrimary.Click += (_, _) => AddMeasurement(1, _requestedFrame);
        undoPrimary.Click += (_, _) => RemoveMeasurement();
        measurementMenu.Items.Add(markPrimary);
        measurementMenu.Items.Add(undoPrimary);
        measurementMenu.Opened += (_, _) =>
        {
            markPrimary.IsEnabled = _hasSecondSource;
            undoPrimary.IsEnabled = _pendingMeasurement.HasValue || _measurements.Count > 0;
        };
        _surface.ContextMenu = measurementMenu;
        Point? measurementClick = null;
        _surface.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((_, e) =>
        {
            measurementClick = _hasSecondSource ? e.GetPosition(_surface) : null;
        }), true);
        _surface.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (measurementClick is { } start && _hasSecondSource &&
                (e.GetPosition(_surface) - start).Length < SystemParameters.MinimumHorizontalDragDistance)
                AddMeasurement(1, _requestedFrame);
            measurementClick = null;
        }), true);
        int frameWheelRemainder = 0;
        frameControls.Background = Brushes.Transparent;
        frameControls.PreviewMouseWheel += (_, e) =>
        {
            if (!_frameSlider.IsEnabled || _frameInput.IsMouseOver) return;
            frameWheelRemainder += e.Delta;
            int steps = frameWheelRemainder / Mouse.MouseWheelDeltaForOneLine;
            frameWheelRemainder %= Mouse.MouseWheelDeltaForOneLine;
            if (steps != 0)
                _frameSlider.Value = Math.Clamp(_frameSlider.Value + steps, _frameSlider.Minimum, _frameSlider.Maximum);
            e.Handled = true;
        };
        _frameSlider.ValueChanged += (_, _) =>
        {
            if (_frameClosed) return;
            if (_syncFrame)
            {
                _requestedFrame = (long)Math.Round(_frameSlider.Value);
                L5FrameDisplay.Set(_frameInput, _requestedFrame, (long)_frameSlider.Maximum);
                return;
            }
            long previousFrame = _requestedFrame;
            _requestedFrame = (long)Math.Round(_frameSlider.Value);
            _screenshotWarmup.Cancel();
            if (!_syncSecondFrame) _referenceMonitor?.ShiftFrames(_requestedFrame - previousFrame);
            RefreshDelay();
            CancelFramePrefetch();
            if (_frameCache.TryGetValue(_requestedFrame, out var cached))
            {
                _surface.Image = cached;
                UpdateScreenshotContrast(_screenshotButton, cached);
                _surface.InvalidateVisual();
                RefreshPreviewInfo(cached);
                _lastLiveFrame = _requestedFrame;
            }
            ScheduleFramePrefetch();
            _syncFrame = true; L5FrameDisplay.Set(_frameInput, _requestedFrame, (long)_frameSlider.Maximum); _syncFrame = false;
            _idleTimer.Stop(); _idleTimer.Start();
            if (!_liveTimer.IsEnabled) _liveTimer.Start();
        };
        void CommitFrame()
        {
            if (_syncFrame) return;
            if (!long.TryParse(_frameInput.Text, NumberStyles.None, CultureInfo.InvariantCulture, out long value)) value = _requestedFrame;
            value = Math.Clamp(value, 1, (long)_frameSlider.Maximum);
            long delta = value - _requestedFrame;
            _syncFrame = true; _frameSlider.Value = value;
            L5FrameDisplay.Set(_frameInput, value, (long)_frameSlider.Maximum); _syncFrame = false;
            _requestedFrame = value; _referenceMonitor?.ShiftFrames(delta); RefreshDelay(); ScheduleFramePrefetch(); _idleTimer.Stop(); _liveTimer.Stop();
            _ = RenderSelectedFrameAsync(true);
        }
        L5FrameDisplay.Attach(_frameInput, () => _requestedFrame, () => (long)_frameSlider.Maximum, CommitFrame);
        _frameInput.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitFrame(); e.Handled = true; } };
        var jumpButton = CreateFrameJumpButton();
        jumpButton.Visibility = Visibility.Collapsed;
        Grid.SetColumn(jumpButton, 2);
        Grid.SetRowSpan(jumpButton, 2);
        jumpButton.Click += (_, _) =>
        {
            if (!_hasSecondSource) { CommitFrame(); return; }
            if (_referenceMonitor is null || _referenceMonitor.IsLocked) return;
            _frameSlider.Value = Math.Clamp(_referenceMonitor.CurrentFrame, (long)_frameSlider.Minimum, (long)_frameSlider.Maximum);
            _idleTimer.Stop(); _liveTimer.Stop();
            _ = RenderSelectedFrameAsync(true);
        };
        jumpButton.IsEnabled = _frameSlider.IsEnabled;
        _frameSlider.IsEnabledChanged += (_, _) => jumpButton.IsEnabled = _frameSlider.IsEnabled;
        frameControls.Children.Add(jumpButton);
        _liveTimer.Tick += (_, _) => { if (_frameRender is null && _lastLiveFrame != _requestedFrame) _ = RenderSelectedFrameAsync(false); };
        _idleTimer.Tick += (_, _) => { _idleTimer.Stop(); _liveTimer.Stop(); _ = RenderSelectedFrameAsync(true); };
        var previewBorder = new Border
        {
            Background = bezelBrush,
            BorderBrush = DdvtPalette.Get("TextMuted"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 0, 10, 8),
            Child = previewContent
        };
        var screenTrim = new Border
        {
            BorderBrush = DdvtPalette.Get("ThemeBrush_087C96"),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false,
            Margin = new Thickness(9, 38, 9, 62),
            CornerRadius = new CornerRadius(3)
        };
        var led = new System.Windows.Shapes.Ellipse
        {
            Width = 4, Height = 4, Fill = DdvtPalette.Get("ThemeBrush_087C96"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 14, 6), IsHitTestVisible = false
        };
        var enclosure = new Grid();
        enclosure.Children.Add(previewBorder);
        enclosure.Children.Add(screenTrim);
        enclosure.Children.Add(led);
        var stand = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 70,0 L 110,0 L 116,17 Q 145,18 166,23 Q 168,26 160,26 L 20,26 Q 12,26 14,23 Q 35,18 64,17 Z"),
            Fill = bezelBrush, Stroke = DdvtPalette.Get("TextMuted"), StrokeThickness = 1,
            Stretch = Stretch.Fill, Width = 180, Height = 26,
            HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false
        };
        var previewHost = new Grid();
        previewHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        previewHost.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
        Grid.SetRow(stand, 1);
        previewHost.Children.Add(stand);
        previewHost.Children.Add(enclosure);
        Grid.SetRow(previewHost, 1);
        var rightInfo = new TextBlock();
        var badgeRow = L5MonitorBadgeBar.Create(_previewInfoLeft, rightInfo);
        L5MonitorChrome.Attach(enclosure, previewBorder, screenTrim, led, stand,
            previewHost.RowDefinitions[1], frameControls, screenshotButton, _comparisonSwitch, primaryHint, _measurementMarker, _sceneCutTextButton);
        Grid.SetRow(badgeRow, 0);
        previewContent.Children.Add(badgeRow);
        var reference = _referenceMonitor = new L5ReferenceMonitor(previewVideo);
        reference.IndexedBusyChanged += busy =>
        {
            _referenceIndexedBusy = busy;
            if (!busy) _referenceIndexProgress = null;
            RefreshSharedProgress();
        };
        reference.IndexProgressChanged += value =>
        {
            if (!_referenceIndexedBusy) return;
            _referenceIndexProgress = value;
            RefreshSharedProgress();
        };
        reference.FallbackBusyChanged += busy =>
        {
            if (busy) BeginScreenshotProgress(true); else EndScreenshotProgress(true);
        };
        reference.GetPrimaryFrameAsync = token =>
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(_requestedFrame);
        };
        var monitorRow = new Grid();
        monitorRow.RowDefinitions.Add(new RowDefinition());
        monitorRow.RowDefinitions.Add(new RowDefinition { Height = new GridLength(0) });
        monitorRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        monitorRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        monitorRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
        Grid.SetColumn(reference.Monitor, 2);
        var primaryColumn = new Grid();
        primaryColumn.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        primaryColumn.RowDefinitions.Add(new RowDefinition());
        var primaryFileBar = CreateFileNameBar(_primaryFileName);
        primaryFileBar.HorizontalAlignment = HorizontalAlignment.Left;

        primaryFileBar.Visibility = Visibility.Collapsed;
        primaryColumn.Children.Add(primaryFileBar);
        Grid.SetRow(previewHost, 1);
        _primaryScenes = new L5RpuScenePanel(previewHost, enclosure);
        primaryRpuButton.Tag = _primaryScenes;
        primaryHdrButton.Tag = _primaryScenes;
        Grid.SetRow(_primaryScenes, 1);
        primaryColumn.Children.Add(_primaryScenes);
        var referenceColumn = new Grid { Visibility = Visibility.Collapsed };
        reference.FileNameBar.HorizontalAlignment = HorizontalAlignment.Left;
        void SizeFileNameBars()
        {
            double width = _hasSecondSource && reference.ScreenFrame.ActualWidth > 0
                ? Math.Min(enclosure.ActualWidth, reference.ScreenFrame.ActualWidth)
                : enclosure.ActualWidth;
            if (width <= 0) return;
            if (double.IsNaN(primaryFileBar.Width) || Math.Abs(primaryFileBar.Width - width) > 0.1)
                primaryFileBar.Width = width;
            if (double.IsNaN(reference.FileNameBar.Width) || Math.Abs(reference.FileNameBar.Width - width) > 0.1)
                reference.FileNameBar.Width = width;
        }
        enclosure.SizeChanged += (_, _) => SizeFileNameBars();
        reference.ScreenFrame.SizeChanged += (_, _) => SizeFileNameBars();
        referenceColumn.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        referenceColumn.RowDefinitions.Add(new RowDefinition());
        referenceColumn.Children.Add(reference.FileNameBar);
        Grid.SetRow(reference.Monitor, 1);
        _referenceScenes = new L5RpuScenePanel(reference.Monitor, reference.ScreenFrame);
        void ShowSceneOnMonitor2(long frame)
        {
            if (!_hasSecondSource || frame < 1 || frame > reference.FrameCount) return;
            reference.SetFrame(frame);
            RefreshDelay();
        }
        _primaryScenes.ShowOnMonitor1 = frame =>
        {
            if (_hasSecondSource) ShowMeasurementOnPrimary(frame);
            else NavigateSceneCut(frame, 1);
        };
        _primaryScenes.ShowOnMonitor2 = ShowSceneOnMonitor2;
        _referenceScenes.SetComparisonMode(true);
        _referenceScenes.ShowOnMonitor1 = ShowMeasurementOnPrimary;
        _referenceScenes.ShowOnMonitor2 = ShowSceneOnMonitor2;
        _primaryScenes.ScenesChanged += RefreshSceneComparisons;
        _referenceScenes.ScenesChanged += RefreshSceneComparisons;
        reference.RpuButton.Tag = _referenceScenes;
        var referenceHdr = _referenceHdrButton = CreateHdrSceneButton();
        referenceHdr.Tag = _referenceScenes;
        referenceHdr.Visibility = Visibility.Collapsed;
        referenceHdr.Click += async (_, _) =>
        {
            if (reference.SourcePath is string source && reference.Video is { } video)
                await OpenRpuScenesAsync(referenceHdr, source, video, frame => NavigateSceneCut(frame, 2));
        };
        Grid.SetRow(_referenceScenes, 1);
        referenceColumn.Children.Add(_referenceScenes);
        Grid.SetColumn(referenceColumn, 2);
        monitorRow.Children.Add(primaryColumn);
        monitorRow.Children.Add(referenceColumn);
        bool primaryExpanded = false, referenceExpanded = false;
        double? singleWindowWidth = null;
        bool changingLockLayout = false;
        int sceneResizeVersion = 0;
        bool sceneResizePending = false;
        ScrollViewer? editorScroll = null;
        ScrollViewer? measurementRowsScroll = null;
        void UpdateMonitorWidths()
        {
            if (!_hasSecondSource || root.ActualWidth <= 0 || changingLockLayout || sceneResizePending) return;

            double firstExtra = primaryExpanded ? _primaryScenes!.ExpansionWidth : 0;
            double secondExtra = referenceExpanded ? _referenceScenes!.ExpansionWidth : 0;
            double gap = monitorRow.ColumnDefinitions[1].Width.Value;
            // Keep both monitor frames at the same 16:9 size.

            double firstGrip = _primaryScenes!.HasLoadedScenes ? L5RpuScenePanel.GripWidthRatio : 0;
            double secondGrip = _referenceScenes!.HasLoadedScenes ? L5RpuScenePanel.GripWidthRatio : 0;
            double frameWidth = Math.Max(1, (root.ActualWidth - gap - firstExtra - secondExtra) / (2 + firstGrip + secondGrip));
            double firstWidth = frameWidth * (1 + firstGrip) + firstExtra;
            double secondWidth = frameWidth * (1 + secondGrip) + secondExtra;
            double totalWidth = firstWidth + gap + secondWidth;
            // Anchor the first monitor to the left edge. Changing the lock gap
            // then moves only the second monitor instead of recentering both.
            monitorRow.HorizontalAlignment = HorizontalAlignment.Left;
            if (Math.Abs(monitorRow.Width - totalWidth) > 0.1 || double.IsNaN(monitorRow.Width))
                monitorRow.Width = totalWidth;
            if (_measurementList.Visibility == Visibility.Visible)
                _measurementList.Width = Math.Max(0, totalWidth - 5);
            if (Math.Abs(monitorRow.ColumnDefinitions[0].Width.Value - firstWidth) > 0.1)
                monitorRow.ColumnDefinitions[0].Width = new GridLength(firstWidth);
            if (Math.Abs(monitorRow.ColumnDefinitions[2].Width.Value - secondWidth) > 0.1)
                monitorRow.ColumnDefinitions[2].Width = new GridLength(secondWidth);
        }
        void SizeScenePanels(bool primary, bool expanded)
        {
            bool wasExpanded = primary ? primaryExpanded : referenceExpanded;
            if (wasExpanded == expanded) return;
            if (primary) primaryExpanded = expanded; else referenceExpanded = expanded;
            if (!_hasSecondSource)
            {
                monitorRow.Width = double.NaN;
                monitorRow.HorizontalAlignment = HorizontalAlignment.Stretch;
                monitorRow.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
                monitorRow.ColumnDefinitions[1].Width = new GridLength(0);
                monitorRow.ColumnDefinitions[2].Width = new GridLength(0);
                if (primary && expanded)
                {
                    singleWindowWidth = Width;
                    double frameWidth = previewHost.ActualWidth;
                    double extra = _primaryScenes!.ExpansionWidth;
                    double targetWidth = Math.Min(MaxWidth, Width + extra);
                    previewHost.Width = Math.Max(1, frameWidth - Math.Max(0, Width + extra - targetWidth));
                    Width = targetWidth;
                }
                else if (primary)
                {
                    previewHost.Width = double.NaN;
                    if (singleWindowWidth is double previous) Width = Math.Clamp(previous, MinWidth, MaxWidth);
                    singleWindowWidth = null;
                }
                return;
            }
            double panelWidth = primary ? _primaryScenes!.ExpansionWidth : _referenceScenes!.ExpansionWidth;
            sceneResizePending = true;
            int resizeVersion = ++sceneResizeVersion;
            double scale = DdvtDisplayScaling.Factor(this);
            double oldWindowWidth = Width;
            double targetWindowWidth = Math.Clamp(oldWindowWidth + (expanded ? panelWidth : -panelWidth) * scale, MinWidth, MaxWidth);
            // Reserve the panel's space immediately, keeping the existing monitor
            // widths unchanged while the native window is being resized.
            double availableDelta = (targetWindowWidth - oldWindowWidth) / scale;
            double firstWidth = monitorRow.ColumnDefinitions[0].Width.Value;
            double secondWidth = monitorRow.ColumnDefinitions[2].Width.Value;
            if (primary) firstWidth = Math.Max(1, firstWidth + availableDelta);
            else secondWidth = Math.Max(1, secondWidth + availableDelta);
            monitorRow.ColumnDefinitions[0].Width = new GridLength(firstWidth);
            monitorRow.ColumnDefinitions[2].Width = new GridLength(secondWidth);
            monitorRow.Width = firstWidth + monitorRow.ColumnDefinitions[1].Width.Value + secondWidth;
            Width = targetWindowWidth;
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() =>
            {
                if (resizeVersion != sceneResizeVersion) return;
                sceneResizePending = false;
                if (!_frameClosed) UpdateMonitorWidths();
            }));
        }
        _primaryScenes.ScenesChanged += UpdateMonitorWidths;
        _referenceScenes.ScenesChanged += UpdateMonitorWidths;
        _primaryScenes.ScenesChanged += UpdateMonitorWidths;
        _referenceScenes.ScenesChanged += UpdateMonitorWidths;
        root.SizeChanged += (_, e) => { if (e.WidthChanged || e.HeightChanged) UpdateMonitorWidths(); };
        _primaryScenes.ExpandedChanged += expanded => SizeScenePanels(true, expanded);
        _referenceScenes.ExpandedChanged += expanded => SizeScenePanels(false, expanded);
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        reference.Input.HorizontalAlignment = HorizontalAlignment.Stretch;
        reference.Input.VerticalAlignment = VerticalAlignment.Center;
        reference.Input.Margin = new Thickness(10, 0, 10, 0);
        reference.LockControl.Margin = new Thickness(0);
        reference.LockControl.Visibility = Visibility.Collapsed;
        var lockOverlay = new Canvas();
        lockOverlay.Children.Add(reference.LockControl);
        Grid.SetRowSpan(lockOverlay, 2);
        Grid.SetColumnSpan(lockOverlay, 3);
        monitorRow.Children.Add(lockOverlay);
        monitorRow.LayoutUpdated += (_, _) =>
        {
            if (!_hasSecondSource || !enclosure.IsVisible || !reference.ScreenFrame.IsVisible) return;
            double leftEdge = enclosure.TranslatePoint(new Point(enclosure.ActualWidth, 0), monitorRow).X;
            double rightEdge = reference.ScreenFrame.TranslatePoint(new Point(0, 0), monitorRow).X;
            double x = (leftEdge + rightEdge - reference.LockControl.ActualWidth) / 2;
            double screenBottom = enclosure.TranslatePoint(new Point(0, enclosure.ActualHeight), monitorRow).Y;
            double y = screenBottom + 10;
            if (double.IsNaN(Canvas.GetLeft(reference.LockControl)) || Math.Abs(Canvas.GetLeft(reference.LockControl) - x) > 0.1)
                Canvas.SetLeft(reference.LockControl, x);
            if (double.IsNaN(Canvas.GetTop(reference.LockControl)) || Math.Abs(Canvas.GetTop(reference.LockControl) - y) > 0.1)
                Canvas.SetTop(reference.LockControl, y);
            // The AA cells have 5 DIP top margin; reserve the other 5 here.
            double reserved = Math.Max(0, y + reference.LockControl.ActualHeight + 5 - monitorRow.RowDefinitions[0].ActualHeight);
            if (Math.Abs(monitorRow.RowDefinitions[1].Height.Value - reserved) > 0.1)
                monitorRow.RowDefinitions[1].Height = new GridLength(reserved);
        };
        reference.LockChanged += locked =>
        {
            double newGap = _hasSecondSource ? (locked ? 0 : 10) : 0;
            if (!_hasSecondSource) return;
            changingLockLayout = true;
            try
            {
                double oldGap = monitorRow.ColumnDefinitions[1].Width.Value;
                double firstWidth = monitorRow.ColumnDefinitions[0].Width.Value;
                double secondWidth = monitorRow.ColumnDefinitions[2].Width.Value;
                monitorRow.ColumnDefinitions[1].Width = new GridLength(newGap);
                monitorRow.Width = firstWidth + newGap + secondWidth;
                _measurementList.Width = Math.Max(0, monitorRow.Width - 10);
                if (WindowState == WindowState.Normal)
                    Width = Math.Clamp(Width + (newGap - oldGap) * DdvtDisplayScaling.Factor(this), MinWidth, MaxWidth);
            }
            finally
            {
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle,
                    new Action(() => changingLockLayout = false));
            }
        };
        Grid.SetRow(monitorRow, 1);
        root.Children.Add(monitorRow);
        double originalWidth = Width, originalHeight = Height, originalMaxWidth = MaxWidth;
        reference.MeasurementRequested += () => AddMeasurement(2, reference.CurrentFrame);
        reference.RemoveMeasurementRequested += RemoveMeasurement;
        void UpdatePrimaryJump()
        {
            jumpButton.ToolTip = _hasSecondSource ? T("Go to frame of monitor 2") : T("Go to frame");
            jumpButton.IsEnabled = _frameSlider.IsEnabled && (!_hasSecondSource || !reference.IsLocked);
        }
        reference.LockChanged += _ => UpdatePrimaryJump();
        _frameSlider.IsEnabledChanged += (_, _) => UpdatePrimaryJump();
        Action resizePreview = () => { };
        reference.VisibilityChanged += visible =>
        {
            if (visible && singleWindowWidth.HasValue)
            {
                previewHost.Width = double.NaN;
                singleWindowWidth = null;
            }
            _primaryScenes?.SetComparisonMode(visible);
            monitorRow.RowDefinitions[1].Height = new GridLength(0);
            _referenceScenes?.Reset();
            primaryRpuButton.Visibility = (_injectorSceneMode ? _injectorRpuScenes is not null : _previewVideo.HasDolbyVision) &&
                !(_frameSource is string primarySource && _primaryScenes?.IsLoadedFor(primarySource) == true)
                ? Visibility.Visible : Visibility.Collapsed;
            reference.RpuButton.Visibility = visible && reference.HasDolbyVision ? Visibility.Visible : Visibility.Collapsed;
            referenceHdr.Visibility = visible && HasHdrScenes(reference.Video) ? Visibility.Visible : Visibility.Collapsed;
            _rescan!.Visibility = Visibility.Visible;
            _hasSecondSource = visible;
            AdaptiveWindowSizing.SetReferenceSize(this, visible ? AdaptiveWindowSizing.L5DualStandard : AdaptiveWindowSizing.L5SingleStandard);
            AdaptiveWindowSizing.SetMinimum(this, visible ? AdaptiveWindowSizing.L5DualMinimum : AdaptiveWindowSizing.L5SingleMinimum);
            if (editorScroll is not null)
                editorScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            if (!visible)
            {
                monitorRow.Width = double.NaN;
                monitorRow.HorizontalAlignment = HorizontalAlignment.Stretch;
            }
            UpdateApplyButton();
            RefreshSceneComparisons();
            if (visible && reference.SourcePath is string cachedReference)
                _ = RestoreSceneCacheAsync(cachedReference, referencePanel: true);
            var comparisonVisibility = visible ? Visibility.Visible : Visibility.Collapsed;
            _frameSlider.Visibility = Visibility.Visible;
            frameScaleHost.Visibility = Visibility.Visible;
            jumpButton.Visibility = primaryFileBar.Visibility = comparisonVisibility;
            frameControls.RowDefinitions[1].Height = new GridLength(20);
            reference.SetFrameScaleVisible(visible);
            UpdateSceneEditorTitle();
            UpdatePrimaryJump();
            SaveSessionMeasurements();
            _pendingMeasurement = null;
            _measurements.Clear();
            _measurementSourceKey = visible ? MeasurementSourceKey(_frameSource, reference.SourcePath) : null;
            if (_measurementSourceKey is string measurementKey && SessionMeasurements.TryGetValue(measurementKey, out var savedPoints))
                _measurements.AddRange(savedPoints);
            _measurementMarker.ShowPoint(null);
            reference.ShowMeasurement(null);
            referenceColumn.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            _measurementList.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            RefreshMeasurementList();
            RefreshFileNames();
            reference.LockControl.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            ConfigureDelayMode();
            monitorRow.ColumnDefinitions[1].Width = new GridLength(visible ? (reference.IsLocked ? 0 : 10) : 0);
            monitorRow.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            monitorRow.ColumnDefinitions[2].Width = visible ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            if (visible)
            {
                UpdateMonitorWidths();
                RefreshMeasurementList();
            }
            _rescan!.IsEnabled = !_scanning;
            if (visible)
            {
                long aligned = Math.Min(_requestedFrame, reference.FrameCount);
                long[] measuredDelays = _measurements.Select(p => p.First - p.Second).Distinct().Take(2).ToArray();
                long? restoreDelay = _pendingHybridDelay ?? (measuredDelays.Length == 1 ? measuredDelays[0] : null);
                if (restoreDelay is long configuredDelay)
                {
                    // Delay = monitor 1 - monitor 2. Start at the first valid pair.
                    long first = Math.Max(1L, 1L + configuredDelay);
                    long second = first - configuredDelay;
                    if (first <= (long)_frameSlider.Maximum && second <= reference.FrameCount)
                    {
                        aligned = first;
                        _syncSecondFrame = true;
                        try { _frameSlider.Value = aligned; }
                        finally { _syncSecondFrame = false; }
                        reference.SetFrame(second);
                    }
                    else reference.SetFrame(Math.Clamp(aligned, 1, reference.FrameCount));
                    _pendingHybridDelay = null;
                }
                else
                {
                    _syncSecondFrame = true;
                    try { _frameSlider.Value = Math.Clamp(aligned, (long)_frameSlider.Minimum, (long)_frameSlider.Maximum); }
                    finally { _syncSecondFrame = false; }
                    reference.SetFrame(_requestedFrame);
                }
                RefreshDelay();
                originalWidth = Width;
                originalHeight = Height;
                var single = AdaptiveWindowSizing.L5SingleStandard;
                var dual = AdaptiveWindowSizing.L5DualStandard;
                Width = Math.Clamp(originalWidth + dual.Width - single.Width, MinWidth, MaxWidth);
                Height = Math.Clamp(originalHeight + dual.Height - single.Height, MinHeight, MaxHeight);
            }
            else
            {
                MaxWidth = originalMaxWidth;
                Width = Math.Clamp(originalWidth, MinWidth, MaxWidth);
                Height = Math.Clamp(originalHeight, MinHeight, MaxHeight);
            }
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() =>
            {
                if (_frameClosed) return;
                if (_hasSecondSource)
                {
                    UpdateMonitorWidths();
                    resizePreview();
                    RefreshMeasurementList();
                }
                else resizePreview();
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() =>
                {
                    if (_frameClosed || !IsLoaded) return;
                    Top = Math.Clamp(Top, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - ActualHeight));
                }));
            }));
        };
        previewHost.VerticalAlignment = VerticalAlignment.Top;
        reference.Monitor.VerticalAlignment = VerticalAlignment.Top;
        previewHost.SizeChanged += (_, e) => { if (e.HeightChanged) reference.Monitor.Height = e.NewSize.Height; };
        reference.FrameMoved += delta =>
        {
            if (!_syncSecondFrame && reference.IsLocked && _frameSlider.IsEnabled)
            {
                _syncSecondFrame = true;
                try { _frameSlider.Value = Math.Clamp(_frameSlider.Value + delta, _frameSlider.Minimum, _frameSlider.Maximum); }
                finally { _syncSecondFrame = false; }
            }
            RefreshDelay();
        };
        RefreshPreviewInfo(null);
        var format = previewVideo.DetectedFormat;
        if (format.Contains("HDR10+", StringComparison.OrdinalIgnoreCase))
            DetectedValueBadges.Add(rightInfo.Inlines, DemuxPanel.Hdr10PlusBadgeText(format), DetectedValueBadges.Green, spacing: 5);
        else if (format.Contains("HDR10", StringComparison.OrdinalIgnoreCase))
            DetectedValueBadges.Add(rightInfo.Inlines, "HDR10", DetectedValueBadges.Green, spacing: 5);
        else if (format.Contains("HLG", StringComparison.OrdinalIgnoreCase))
            DetectedValueBadges.Add(rightInfo.Inlines, "HLG", DetectedValueBadges.Green, spacing: 5);
        else if (ActiveAreaPreviewService.IsDolbyVisionProfile5(previewVideo))
            DetectedValueBadges.Add(rightInfo.Inlines, "IPT-PQ-C2", DetectedValueBadges.Green, spacing: 5);
        else if (format == "SDR" || previewVideo.HasPqSignal)
            DetectedValueBadges.Add(rightInfo.Inlines, format == "SDR" ? "SDR" : "PQ", DetectedValueBadges.Green, spacing: 5);
        if (previewVideo.HasDolbyVision)
        {
            string profile = previewVideo.DolbyVisionProfile.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase)
                ? previewVideo.DolbyVisionProfile : int.TryParse(previewVideo.RpuProfile, out int n) ? "Profile " + n : "";
            DetectedValueBadges.Add(rightInfo.Inlines, ("Dolby Vision " + profile).Trim(), DetectedValueBadges.Green, spacing: 5);
        }
        var grid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 10, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left };
        reference.VisibilityChanged += visible => grid.Margin = new Thickness(0, visible ? 0 : 10, 0, 0);
void ResizePreview()
        {
            double availableWidth = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(primaryColumn).Width;
            if (availableWidth <= 4) return;
            // Reserve the measured rows above and below the monitors, including window chrome.
            double otherRows = root.Children.OfType<UIElement>()
                .Where(child => Grid.GetRow(child) != 1 && child.Visibility != Visibility.Collapsed)
                .Sum(child => child.DesiredSize.Height);
            if (_hasSecondSource) otherRows += reference.LockControl.Height + reference.LockControl.Margin.Top;
            double displayScale = DdvtDisplayScaling.Factor(this);
            double chrome = Math.Max(30, ActualHeight / displayScale - root.ActualHeight);
            double windowHeight = (ActualHeight > 0 ? Math.Min(ActualHeight, MaxHeight) : Height) / displayScale;
            // In single-window mode the 30 DIP safety reserve left a visible
            // empty strip below the controls. Keep only the small edge gap.
            double bottomReserve = _hasSecondSource ? 25 : 5;
            double availableHeight = Math.Max(1, windowHeight - otherRows - chrome - bottomReserve);
            // Fit the complete monitor graphic, including its stand, in both
            // dimensions. Limiting only its height squashes the bezel.
            double maxMonitorWidth = _hasSecondSource ? availableWidth
                : Math.Max(1, L5MonitorChrome.WidthForHeight(availableHeight));
            double monitorWidth = Math.Min(availableWidth, maxMonitorWidth);
            previewHost.MaxWidth = monitorWidth;
            reference.Monitor.MaxWidth = _hasSecondSource ? double.PositiveInfinity : monitorWidth;
            previewHost.Height = L5MonitorChrome.HeightForWidth(monitorWidth);
        }
        grid.LayoutUpdated += (_, _) =>
        {
            if (!enclosure.IsVisible || enclosure.ActualWidth <= 0) return;
            double left = Math.Max(0, enclosure.TranslatePoint(new Point(0, 0), root).X);
            double top = _hasSecondSource ? 0 : 10;
            var margin = new Thickness(left, top, 0, 0);
            if (Math.Abs(grid.Margin.Left - left) > 0.1 || Math.Abs(grid.Margin.Top - top) > 0.1)
                grid.Margin = margin;
            if (double.IsNaN(grid.Width) || Math.Abs(grid.Width - enclosure.ActualWidth) > 0.1)
                grid.Width = enclosure.ActualWidth;
        };
        resizePreview = ResizePreview;
        previewHost.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged) ResizePreview();
        };
        primaryColumn.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(ResizePreview));
        };
        SizeChanged += (_, e) =>
        {
            if (e.HeightChanged)
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(ResizePreview));
        };
        _fields = new TextBox[4];
        string[] names = ["Left", "Top", "Right", "Bottom"];
        for (int i = 0; i < 4; i++)
        {
            var column = new StackPanel { Margin = new Thickness(5) };
            column.Children.Add(new TextBlock { Text = T(names[i]), Margin = new Thickness(0, 0, 0, 10) });
            int index = i;
            var input = new Grid();
            var box = _fields[i] = new TextBox { Style = (Style)FindResource("DdvtNumericInput"), Height = 32,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Padding = new Thickness(10, 0, 25, 0) };
            DdvtAreaSteps.RestrictIntegerInput(box);
            box.TextChanged += (_, _) => ReadFields();
            input.PreviewMouseWheel += (_, e) => { AdjustField(index, Math.Sign(e.Delta)); e.Handled = true; };
            box.PreviewKeyDown += (_, e) =>
            {
                if (e.Key is Key.Up or Key.Down)
                {
                    AdjustField(index, e.Key == Key.Up ? 1 : -1);
                    e.Handled = true;
                }
            };
            input.Children.Add(box);
            var arrows = new Grid { Width = 19, Margin = new Thickness(0, 3, 4, 3),
                HorizontalAlignment = HorizontalAlignment.Right };
            arrows.RowDefinitions.Add(new RowDefinition()); arrows.RowDefinitions.Add(new RowDefinition());
            for (int direction = 0; direction < 2; direction++)
            {
                int delta = direction == 0 ? 1 : -1;
                var arrow = new RepeatButton { Content = direction == 0 ? "▴" : "▾",
                    ToolTip = OptionTooltips.Text(direction == 0 ? "StepUp" : "StepDown"),
                    Style = (Style)FindResource("DdvtNumericStepButton"), Focusable = false };
                arrow.Click += (_, _) => AdjustField(index, delta);
                Grid.SetRow(arrow, direction); arrows.Children.Add(arrow);
            }
            input.Children.Add(arrows); column.Children.Add(input);
            grid.Children.Add(column);
        }
        var fields = grid.Children.Cast<UIElement>().ToArray();
        grid.Children.Clear();
        foreach (int index in new[] { 1, 3, 0, 2 }) grid.Children.Add(fields[index]);
        Grid.SetRow(grid, 2); root.Children.Add(grid);
        var warningRow = new Grid();
        var warningArea = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        Border WarningBadge(TextBlock text) => new()
        {
            Style = (Style)FindResource("DdvtInputWarningBadge"),
            HorizontalAlignment = HorizontalAlignment.Left, Child = text
        };
        Border ProfileWarning() => WarningBadge(new TextBlock
        {
            Text = T("⚠ Dolby Vision Profile 7") + Environment.NewLine +
                T("Editing the RPU is not recommended. It may be tailored to the corresponding enhancement layer."),
            TextWrapping = TextWrapping.Wrap, Foreground = DdvtPalette.Get("WarningText")
        });
        if (warnProfile7) warningArea.Children.Add(ProfileWarning());
        _error = new TextBlock { Foreground = DdvtPalette.Get("WarningText"), TextWrapping = TextWrapping.Wrap };
        var errorBadge = WarningBadge(_error);
        var emptyWarning = new Style(typeof(Border), (Style)FindResource("DdvtInputWarningBadge"));
        var emptyTrigger = new DataTrigger { Binding = new System.Windows.Data.Binding("Text") { Source = _error }, Value = "" };
        emptyTrigger.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Collapsed));
        emptyWarning.Triggers.Add(emptyTrigger);
        errorBadge.Style = emptyWarning;
        warningArea.Children.Add(errorBadge);
        warningRow.Children.Add(warningArea);
        void PositionWarnings()
        {
            void PlaceWarning(FrameworkElement area, FrameworkElement frame)
            {
                if (!frame.IsVisible || frame.ActualWidth <= 0) return;
                double x = Math.Max(0, frame.TranslatePoint(new Point(0, 0), warningRow).X);
                double width = frame.ActualWidth;
                if (double.IsNaN(area.Width) || Math.Abs(area.Width - width) > 0.1) area.Width = width;
                var margin = new Thickness(x, 0, 0, 0);
                if (area.Margin != margin) area.Margin = margin;
            }
            PlaceWarning(warningArea, enclosure);
        }
        warningRow.LayoutUpdated += (_, _) => PositionWarnings();
        Grid.SetRow(warningRow, 3); root.Children.Add(warningRow);
        var toolbar = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _apply = new Button { Style = (Style)FindResource("DdvtIconButton"), Width = 40, Height = 40,
            Content = CreateApplyIcon(false),
            Visibility = Visibility.Collapsed,
            ToolTip = OptionTooltips.Text("EditorApply"),
            Margin = new Thickness(5), IsEnabled = false };
        ToolTipService.SetShowOnDisabled(_apply, true);
        System.Windows.Automation.AutomationProperties.SetName(_apply, T("Apply to RPU"));
        _handoff = new Button { Style = (Style)FindResource("DdvtIconButton"), Width = 40, Height = 40,
            Content = CreateApplyIcon(true), Visibility = Visibility.Collapsed,
            ToolTip = T("Send both videos, Active Area and frame delay to Hybrid."),
            Margin = new Thickness(5), RenderTransform = new TranslateTransform(20, 0), IsEnabled = false };
        System.Windows.Automation.AutomationProperties.SetName(_handoff, T("Send to Hybrid"));
        AttachActionPulse(_handoff);
        _apply.Click += async (_, _) =>
        {
            if (!_apply.IsEnabled) return;
            _applying = true; UpdateApplyButton();
            try
            {
                if (_applyRequested is not null && _applyAvailable)
                {
                    bool delayOnly = !_hasSecondSource && _singleSceneDelay != _initialSingleDelay && _area == _startingArea;
                    ActiveArea? areaToApply = _area;
                    if (delayOnly && !ToolMessageDialog.Show(this,
                        T("Only the delay was changed. Also apply the Active Area settings to the RPU?"),
                        T("Apply to RPU"), ToolMessageKind.Question, ToolMessageButtons.YesNo))
                        areaToApply = null;
                    await _applyRequested(areaToApply, _singleSceneDelay);
                }
            }
            finally { _applying = false; UpdateApplyButton(); }
        };
        _handoff.Click += async (_, _) =>
        {
            if (!_handoff.IsEnabled || !CanHandOffToHybrid || _hybridHandoff is null ||
                _frameSource is not string source || _referenceMonitor?.SourcePath is not string donor) return;
            _applying = true; UpdateApplyButton();
            try
            {
                long delay = _requestedFrame - _referenceMonitor.CurrentFrame;
                if (delay >= int.MinValue && delay <= int.MaxValue)
                    await _hybridHandoff(source, donor, _area, (int)delay);
            }
            finally { _applying = false; UpdateApplyButton(); }
        };
        UpdateApplyButton();
        var areaActions = new StackPanel { Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        areaActions.Children.Add(_apply);
        areaActions.Children.Add(_handoff);
        _delayBox.Text = T("Delay (frames / ms): {0}", "0 / 0");
        _delayBox.Style = (Style)FindResource("DdvtNumericInput");
        _delayBox.FontSize = 14;
        _delayBox.RenderTransform = new TranslateTransform(5, 0);
        _delayBox.IsReadOnly = true;
        _delayBox.Focusable = false;
        _delayBox.Height = _fields[0].Height;
        _delayBox.FontSize = _fields[0].FontSize;
        _delayBox.FontFamily = _fields[0].FontFamily;
        _delayBox.FontWeight = _fields[0].FontWeight;
        _delayBox.VerticalContentAlignment = VerticalAlignment.Center;
        _delayBox.ToolTip = T("Use the mouse wheel to adjust the delay.");
        _delayBox.Foreground = DdvtPalette.Get("SuccessText");
        _delayBox.GotKeyboardFocus += (_, _) =>
        {
            if (!_hasSecondSource) { _delayBox.Text = _singleSceneDelay.ToString(CultureInfo.InvariantCulture); _delayBox.SelectAll(); }
        };
        _delayBox.LostKeyboardFocus += (_, _) => CommitSingleDelay();
        _delayBox.PreviewMouseWheel += (_, e) =>
        {
            if (_hasSecondSource || e.Delta == 0) return;
            long current = _singleSceneDelay;
            if (_delayBox.IsKeyboardFocused && int.TryParse(_delayBox.Text.Trim(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int typed)) current = typed;
            SetSingleDelay(Math.Clamp(current + Math.Sign(e.Delta), int.MinValue, int.MaxValue));
            if (_delayBox.IsKeyboardFocused)
            {
                _delayBox.Text = _singleSceneDelay.ToString(CultureInfo.InvariantCulture);
                _delayBox.CaretIndex = _delayBox.Text.Length;
            }
            else DisplaySingleDelay();
            e.Handled = true;
        };
        _delayBox.PreviewKeyDown += (_, e) =>
        {
            if (!_hasSecondSource && e.Key == Key.Enter)
            {
                CommitSingleDelay();
                System.Windows.Input.Keyboard.ClearFocus();
                e.Handled = true;
            }
        };
        _delayPanel.Children.Add(_delayBox);
        areaActions.Children.Add(_delayPanel);
        Grid.SetColumn(areaActions, 0);
        toolbar.Children.Add(areaActions);


        _scanProgress = new StatusProgressBar { Style = (Style)FindResource("DdvtL5ScanProgress"),
            Minimum = 0, Maximum = 100, Value = 0, IsIndeterminate = false, VerticalAlignment = VerticalAlignment.Center };
        _scanPercent = new TextBlock { Text = "0 %", FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center, IsHitTestVisible = false };
        _scanPercent.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
        _scanStatus.Children.Add(_scanProgress); _scanStatus.Children.Add(_scanPercent);
        _referenceProgress = new StatusProgressBar
        {
            Style = (Style)FindResource("DdvtL5ScanProgress"), Minimum = 0, Maximum = 100,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
            Visibility = Visibility.Collapsed
        };
        _referencePercent = new TextBlock
        {
            FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left, TextAlignment = TextAlignment.Center,
            IsHitTestVisible = false, Visibility = Visibility.Collapsed
        };
        _referencePercent.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
        _scanStatus.Children.Add(_referenceProgress);
        _scanStatus.Children.Add(_referencePercent);
        void PositionProgressBars()
        {
            void Place(FrameworkElement element, FrameworkElement frame)
            {
                if (!frame.IsVisible || frame.ActualWidth <= 0) return;
                double x = frame.TranslatePoint(new Point(0, 0), _scanStatus).X;
                if (Math.Abs(element.Width - frame.ActualWidth) > 0.1 || double.IsNaN(element.Width))
                    element.Width = frame.ActualWidth;
                var margin = new Thickness(Math.Max(0, x), 0, 0, 0);
                if (element.Margin != margin) element.Margin = margin;
                element.HorizontalAlignment = HorizontalAlignment.Left;
            }
            // Match the monitor bezel in both modes. The window can be wider
            // than the height-limited monitor graphic.
            Place(_scanProgress, enclosure);
            Place(_scanPercent, enclosure);
            if (_hasSecondSource)
            {
                Place(_referenceProgress, reference.Monitor);
                Place(_referencePercent, reference.Monitor);
            }
        }
        _scanStatus.LayoutUpdated += (_, _) => PositionProgressBars();

        notices.Children.Add(reference.Input);
        _scanStatus.HorizontalAlignment = HorizontalAlignment.Stretch;
        _scanStatus.Margin = new Thickness(0, 10, 0, 0);
        Grid.SetRow(_scanStatus, 5);
        root.Children.Add(_scanStatus);
        Grid.SetColumn(notices, 1); toolbar.Children.Add(notices);
        var buttons = new IconPositionPanel { HorizontalAlignment = HorizontalAlignment.Right };
        _eye = new Button { Style = (Style)FindResource("DdvtIconButton") };
        UpdateEyeButton();
        _eye.Click += (_, _) =>
        {
            _showVideoLabels = !_showVideoLabels;
            _surface.ShowVideoLabels = _showVideoLabels;
            _surface.InvalidateVisual();
            UpdateEyeButton();
        };
        _reset = new Button { Style = (Style)FindResource("DdvtIconButton"),
            Content = MakeIcon("M 3,10 L 8,5 M 3,10 L 8,15 M 3,10 L 13,10 C 20,10 22,14 20,18 C 18,22 12,22 8,19"),
            ToolTip = T("Reset RPU to detected video borders") };
        _reset.Click += (_, _) =>
        {
            _showVideoLabels = false;
            _surface.ShowVideoLabels = false;
            UpdateEyeButton();
            SetArea(_video, true);
        };
        _rescan = new Button { Style = (Style)FindResource("DdvtIconButton"),
            Content = MakeIcon("M 20,5 L 20,11 L 14,11 M 4,19 L 4,13 L 10,13 M 4.8,9 A 8,8 0 0 1 19.5,8 L 20,11 M 19.2,15 A 8,8 0 0 1 4.5,16 L 4,13"),
            ToolTip = T("Rescan video preview") };
        _rescan.Click += async (_, _) =>
        {
            if (RescanRequested is { } scan) await RunScanAsync(scan);
        };
        var standard = new Button { Content = MakeIcon("M 15,10 A 5,5 0 1 1 5,10 A 5,5 0 1 1 15,10 Z M 13.5,13.5 L 20,20 M 7.5,10 L 12.5,10"), Style = (Style)FindResource("DdvtIconButton"),
            Width = 40, Height = 40,
            IsEnabled = false, ToolTip = OptionTooltips.Text("EditorZoom") };
        standard.Click += (_, _) => _surface.ResetZoom();
        _surface.ZoomChanged += zoomed => standard.IsEnabled = zoomed;
        buttons.Children.Add(standard);
        buttons.Children.Add(_eye); buttons.Children.Add(_reset); buttons.Children.Add(_rescan);
        primaryRpuButton.Margin = new Thickness(0);
        primaryHdrButton.Margin = new Thickness(0);
        buttons.Children.Add(primaryHdrButton);
        buttons.Children.Add(primaryRpuButton);
        reference.RpuButton.Visibility = Visibility.Collapsed;
        reference.RpuButton.ToolTip = T("Read RPU scene cuts for this monitor.") + " · " + T("Monitor 2");
        _toolbarButtons = buttons;
        Grid.SetColumn(buttons, 2); toolbar.Children.Add(buttons);
        var monitorToolbarRow = new Grid();
        toolbar.HorizontalAlignment = HorizontalAlignment.Left;
        monitorToolbarRow.Children.Add(toolbar);
        reference.RpuButton.HorizontalAlignment = HorizontalAlignment.Center;
        reference.RpuButton.VerticalAlignment = VerticalAlignment.Center;
        var referenceSceneButtons = new StackPanel { Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 0) };
        reference.RpuButton.Margin = new Thickness(5);
        referenceHdr.Margin = new Thickness(5);
        referenceSceneButtons.Children.Add(referenceHdr);
        referenceSceneButtons.Children.Add(reference.RpuButton);
        monitorToolbarRow.Children.Add(referenceSceneButtons);
        monitorToolbarRow.LayoutUpdated += (_, _) =>
        {
            if (!enclosure.IsVisible || !monitorToolbarRow.IsVisible) return;
            double left = enclosure.TranslatePoint(new Point(0, 0), monitorToolbarRow).X;
            var toolbarMargin = new Thickness(Math.Max(0, left), 10, 0, 0);
            if (toolbar.Margin != toolbarMargin) toolbar.Margin = toolbarMargin;
            if (!_hasSecondSource || !reference.ScreenFrame.IsVisible) return;
            double right = reference.ScreenFrame.TranslatePoint(
                new Point(reference.ScreenFrame.ActualWidth, 0), monitorToolbarRow).X;
            var buttonMargin = new Thickness(Math.Max(0, right - referenceSceneButtons.ActualWidth), 0, 0, 0);
            if (referenceSceneButtons.Margin != buttonMargin) referenceSceneButtons.Margin = buttonMargin;
        };
        Grid.SetRow(monitorToolbarRow, 4); root.Children.Add(monitorToolbarRow);
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var measurementHeader = new DockPanel { LastChildFill = false, Height = 30, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0) };
        var clearMeasurements = new Button
        {
            Style = (Style)FindResource("DdvtIconButton"), Width = 40, Height = 40,
            Margin = new Thickness(5), ToolTip = T("Delete all"),
            RenderTransform = new TranslateTransform(5, -5),
            Content = MakeIcon("M 5,7 L 19,7 M 9,7 L 9,4 L 15,4 L 15,7 M 7,9 L 8,21 L 16,21 L 17,9 M 10,10 L 10,18 M 14,10 L 14,18")
        };
        clearMeasurements.Click += (_, _) =>
        {
            _measurements.Clear(); _pendingMeasurement = null;
            RefreshMeasurementList(); RefreshDelay();
        };
        DockPanel.SetDock(clearMeasurements, Dock.Right);
        var saveMeasurements = new Button
        {
            Style = (Style)FindResource("DdvtIconButton"), Width = 40, Height = 40,
            Margin = new Thickness(5), RenderTransform = new TranslateTransform(5, -5),
            ToolTip = T("Save measurement points"),
            Content = MakeIcon("M 4,3 L 17,3 L 21,7 L 21,21 L 3,21 L 3,3 Z M 7,3 L 7,9 L 16,9 L 16,3 M 7,21 L 7,13 L 17,13 L 17,21")
        };
        saveMeasurements.Click += (_, _) => SaveMeasurements();
        DockPanel.SetDock(saveMeasurements, Dock.Right);
        var measurementTitle = new TextBlock
        {
            Text = T("Measurement points") + ":", FontSize = 16, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Top
        };
        measurementTitle.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        DockPanel.SetDock(measurementTitle, Dock.Left);
        measurementHeader.Children.Add(measurementTitle);

        var measurementContent = new Grid();
        measurementContent.RowDefinitions.Add(new RowDefinition { Height = new GridLength(30) });
        measurementContent.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Panel.SetZIndex(measurementHeader, 1);
        measurementContent.Children.Add(measurementHeader);
        // Keep the measurement area at a stable height. Additional points
        // scroll inside it instead of resizing the monitor row above.
        measurementRowsScroll = new ScrollViewer { Content = _measurementRows, Height = 160,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Grid.SetRow(measurementRowsScroll, 1);
        Grid.SetRow(measurementRowsScroll, 1);
        measurementContent.Children.Add(measurementRowsScroll);
        var measurementButtonOverlay = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top
        };
        measurementButtonOverlay.Children.Add(clearMeasurements);
        measurementButtonOverlay.Children.Add(saveMeasurements);
        Grid.SetRowSpan(measurementButtonOverlay, 2);
        Panel.SetZIndex(measurementButtonOverlay, 2);
        measurementContent.Children.Add(measurementButtonOverlay);
        _measurementList.Child = measurementContent;
        _measurementList.BorderBrush = DdvtPalette.Get("PaletteInputBorderDefault");
        _measurementList.BorderThickness = new Thickness(1);
        _measurementList.CornerRadius = new CornerRadius(8);
        _measurementList.Padding = new Thickness(10);
        _measurementList.Margin = new Thickness(0, 10, 0, 0);
        _measurementList.HorizontalAlignment = HorizontalAlignment.Left;
        _measurementList.RenderTransform = new TranslateTransform(5, 0);
        _measurementList.Visibility = Visibility.Collapsed;
        Grid.SetRow(_measurementList, 6);
        Panel.SetZIndex(_measurementList, 20);
        root.Children.Add(_measurementList);
        toolbar.HorizontalAlignment = HorizontalAlignment.Left;
        _error.HorizontalAlignment = HorizontalAlignment.Left;
        previewHost.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged || e.NewSize.Width <= 4) return;
            toolbar.Width = e.NewSize.Width;
            _error.MaxWidth = e.NewSize.Width;
        };
        Closed += (_, _) => { SaveSessionMeasurements(); _frameClosed = true; _screenshotWarmup.Cancel(); _nativeScreenshotPreview.Dispose(); _indexedPreview.Dispose(); _referenceMonitor?.Close(); _liveTimer.Stop(); _idleTimer.Stop(); CancelFramePrefetch(); _frameCache.Clear(); _frameRender?.Cancel(); _scanLifetime.Cancel(); _scanLifetime.Dispose(); };
        Content = editorScroll = new ScrollViewer
        {
            Content = root,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        SizeChanged += (_, e) =>
        {
            if (_hasSecondSource && (e.WidthChanged || e.HeightChanged))
                editorScroll.ScrollToTop();
        };
        SetArea(_area, false);
    }

    internal void ConfigureIsoEject(string path)
    {
        var eject = new Button
        {
            Width = 40, Height = 40, Visibility = Visibility.Collapsed,
            Style = (Style)FindResource("DdvtIconButton"),
            Content = MakeIcon("M 3,18 L 21,18 L 21,21 L 3,21 Z M 12,3 L 3,15 L 21,15 Z"),
            ToolTip = T("Eject the mounted Blu-ray ISO. Running analyses and preview rendering will be cancelled. The ISO can be mounted again when needed.")
        };
        _toolbarButtons.Children.Add(eject);
        void Refresh()
        {
            Dispatcher.BeginInvoke(() =>
            {
                bool mounted = BluRayIsoMounts.IsOwnedMountFor(path);
                eject.Visibility = mounted ? Visibility.Visible : Visibility.Collapsed;
                if (mounted)
                    eject.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation
                    {
                        From = 1, To = 0.55, Duration = TimeSpan.FromSeconds(0.8), AutoReverse = true,
                        RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever
                    });
                else eject.BeginAnimation(OpacityProperty, null);
            });
        }
        eject.Click += async (_, _) => await Task.Run(BluRayIsoMounts.Shutdown);
        BluRayIsoMounts.Changed += Refresh;
        Closed += (_, _) => { BluRayIsoMounts.Changed -= Refresh; eject.BeginAnimation(OpacityProperty, null); };
        Refresh();
    }

    internal static Button CreateFrameJumpButton()
    {
        var button = new Button
        {
            Width = 40, Height = 40, Margin = new Thickness(10, 0, 0, 0),
            Template = LargeIconHitTemplate(),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = T("Go to frame"),
            Content = MakeIcon("M 3,12 L 15,12 M 10,7 L 15,12 L 10,17 M 20,5 L 20,19")
        };
        button.SetResourceReference(FrameworkElement.StyleProperty, "DdvtIconButton");
        if (button.Content is Viewbox icon && icon.Child is Canvas canvas &&
            canvas.Children.Count > 0 && canvas.Children[0] is ShapePath arrow)
        {
            var motion = new TranslateTransform();
            arrow.RenderTransform = motion;
            AttachArrowHover(button, arrow, motion, 1);
        }
        return button;
    }
    private static Viewbox MakeIcon(string geometry)
    {
        var path = new ShapePath { Data = Geometry.Parse(geometry), Stroke = DdvtPalette.Get("TextMuted"),
            StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round };
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(path);
        return new Viewbox { Width = 20, Height = 20, Child = canvas };
    }

    private void UpdateEyeButton()
    {
        const string eye = "M 2,12 C 5,7 8,5 12,5 C 16,5 19,7 22,12 C 19,17 16,19 12,19 C 8,19 5,17 2,12 Z M 15,12 A 3,3 0 1 1 9,12 A 3,3 0 1 1 15,12";
        _eye.Content = MakeIcon(_showVideoLabels ? eye : eye + " M 3,3 L 21,21");
        _eye.ToolTip = T(_showVideoLabels ? "Hide video border values" : "Show video border values");
    }

    internal async Task RunScanAsync(Func<IProgress<double>, CancellationToken, Task<ImageSource?>> scan)
    {
        if (_scanning || _scanLifetime.IsCancellationRequested) return;
        _scanning = true;
        _initialScanProgress = null;
        var scanFinished = _primaryScanFinished = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        _rescan.IsEnabled = false;
        _scanProgress.Value = 0; _scanProgress.IsIndeterminate = true;
        _scanProgress.Visibility = Visibility.Visible; _scanPercent.Text = "0 %";
        _scanPercent.Visibility = Visibility.Visible;
        _scanStatus.Visibility = Visibility.Visible;
        _error.Text = "";
        var progress = new Progress<double>(value =>
        {
            if (!_scanning) return;
            _initialScanProgress = value;
            if (_primarySceneBusy > 0) return;
            if (value > 0) _scanProgress.IsIndeterminate = false;
            _scanProgress.Value = Math.Clamp(value, _scanProgress.Value, 100);
            _scanPercent.Text = $"{_scanProgress.Value:0} %";
        });
        try
        {
            // Paint the busy state before starting file access or the decoder.
            await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Render);
            _scanLifetime.Token.ThrowIfCancellationRequested();
            var image = await scan(progress, _scanLifetime.Token);
            if (!_scanLifetime.IsCancellationRequested)
            {
                if (image is not null) { SetPreview(image); PreviewChanged?.Invoke(image); _scanProgress.Value = 100; }
                else RestoreFallbackPreview();
            }
        }
        catch (OperationCanceledException) when (_scanLifetime.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            RestoreFallbackPreview();
        }
        finally
        {
            _scanning = false;
            if (ReferenceEquals(_primaryScanFinished, scanFinished)) _primaryScanFinished = null;
            scanFinished.TrySetResult(_requestedFrame);
            RefreshSharedProgress();
            _rescan.IsEnabled = !_scanning;
        }
    }

    private void RestoreFallbackPreview()
    {
        SetPreview(ActiveAreaPreviewService.FallbackImage);
        _error.Text = T("⚠ Unable to render the video preview.");
        PreviewFailed?.Invoke();
    }
    internal async Task OpenComparisonSourceAsync(string path)
    {
        if (_referenceMonitor is not null && !_frameClosed)
            await _referenceMonitor.OpenForComparisonAsync(path);
    }

    internal void ConfigureHybridComparisonSource(string path, VideoAnalysisResult? metadataVideo, int? delay = null)
    {
        _injectorSceneMode = true;
        _externalSceneVideo = metadataVideo;
        bool available = metadataVideo is not null && File.Exists(path);
        _injectorRpuScenes = available && metadataVideo!.HasDolbyVision ? path : null;
        _injectorHdrScenes = available && metadataVideo!.HasHdr10Plus ? path : null;
        _primaryRpuButton.Visibility = _injectorRpuScenes is not null ? Visibility.Visible : Visibility.Collapsed;
        _primaryHdrButton.Visibility = _injectorHdrScenes is not null ? Visibility.Visible : Visibility.Collapsed;
        if (available) _referenceMonitor?.ConfigureHybridSource(path);
        if (_frameSource is string source) _ = RestoreInjectorScenesAsync(source);
        if (available && delay is int configuredDelay && _referenceMonitor is { } reference)
        {
            _pendingHybridDelay = configuredDelay;
            Loaded += async (_, _) => await reference.OpenForComparisonAsync(path);
        }
    }

    internal void ConfigureFrameSource(string path)
    {
        if (_frameSource != path)
        {
            _sceneCutTextButton.Reset();
            _primaryScenes?.Reset();
            bool firstSource = _frameSource is null;
            if (!firstSource) _initialSingleDelay = 0;
            _singleSceneDelay = _initialSingleDelay;
            _singleDelayVisible = firstSource && _singleSceneDelay != 0;
            ConfigureDelayMode();
        }
        _frameSource = path;
        _ = ResolvePrimaryFrameCountAsync(path);
        UpdateApplyButton();
        if (_primaryRpuButton is not null)
            _primaryRpuButton.Visibility = _previewVideo.HasDolbyVision &&
                _primaryScenes?.IsLoadedFor(path) != true ? Visibility.Visible : Visibility.Collapsed;
        RefreshFileNames();
        if (_previewVideo.HasDolbyVision) _ = RestoreSceneCacheAsync(path, referencePanel: false);
    }

    private async Task ResolvePrimaryFrameCountAsync(string path)
    {
        if (!File.Exists(path) || long.TryParse(_previewVideo.FrameCount, NumberStyles.Integer,
            CultureInfo.InvariantCulture, out long known) && known > 0) return;
        var token = _scanLifetime.Token;
        try
        {
            var runner = new DDVT.Toolset.Core.Processes.ProcessRunner();
            long count = 0;
            int? stream = _previewVideo.SelectedVideoStreamIndex;
            if (AviSynthRawTiming.IsHevc(_previewVideo.Codec))
            {
                var timing = await AviSynthRawTiming.TryReadAsync(path, runner, token, stream);
                count = timing?.Frames ?? 0;
            }
            if (count <= 0 && new DDVT.Toolset.Core.Tools.ToolLocator().Find("ffprobe.exe") is string probe)
            {
                string selector = stream?.ToString(CultureInfo.InvariantCulture) ?? "v:0";
                var result = await runner.RunAsync(probe,
                    ["-v", "error", "-select_streams", selector, "-count_frames", "-show_entries",
                     "stream=nb_read_frames", "-of", "default=nw=1:nk=1", path], cancellationToken: token);
                if (result.ExitCode == 0)
                    long.TryParse(result.StandardOutput.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out count);
            }
            if (token.IsCancellationRequested || _frameClosed || _frameSource != path || count <= 0) return;
            _frameSlider.Maximum = count;
            _frameSlider.IsEnabled = count > 1 && ActiveAreaPreviewService.TryFrameRate(_previewVideo.FrameRate, out _);
            _frameInput.IsEnabled = _frameSlider.IsEnabled;
            _primaryFrameRuler?.ReplaceRuler(new FrameRuler(count)
                { IsHitTestVisible = false, Margin = new Thickness(8, 0, 8, 0) });
            L5FrameDisplay.Set(_frameInput, _requestedFrame, count);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        { System.Diagnostics.Debug.WriteLine(ex); }
    }

    internal void SetTextSceneCuts(long[] frames, int monitor)
    {
        string? source = monitor == 1 ? _frameSource : _referenceMonitor?.SourcePath;
        var panel = monitor == 1 ? _primaryScenes : _referenceScenes;
        if (source is null || panel is null) return;
        panel.RestoreText(source, frames, frame => NavigateSceneCut(frame, monitor));
    }

    private async Task RestoreSceneCacheAsync(string source, bool referencePanel)
    {
        try
        {
            var cuts = await SessionSceneCutsCache.FindAsync(source, _scanLifetime.Token);
            if (cuts is not { Frames.Length: > 0 } || _frameClosed || _injectorSceneMode && !referencePanel) return;
            var panel = referencePanel ? _referenceScenes : _primaryScenes;
            if (panel is null || panel.IsLoading || panel.IsLoadedFor(source)) return;
            if (referencePanel)
            {
                if (!_hasSecondSource || _referenceMonitor?.SourcePath != source) return;
                panel.RestoreCached(source, cuts, frame => NavigateSceneCut(frame, 2));
                _referenceMonitor.RpuButton.Visibility = Visibility.Collapsed;
            }
            else
            {
                if (_frameSource != source) return;
                panel.RestoreCached(source, cuts, frame => NavigateSceneCut(frame, 1));
                _primaryRpuButton.Visibility = Visibility.Collapsed;
                if (!_hasSecondSource) { _singleDelayVisible = true; ConfigureDelayMode(); }
            }
            UpdateSceneEditorTitle();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { System.Diagnostics.Debug.WriteLine(ex); }
    }

    internal static Border CreateFileNameBar(TextBlock text)
    {
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Foreground = DdvtPalette.Get("TextMain");
        return new Border
        {
            Height = 30, Margin = new Thickness(0, 0, 0, 10),
            Padding = new Thickness(10, 0, 10, 0),
            BorderBrush = DdvtPalette.Get("PaletteInputBorderDefault"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            Background = DdvtPalette.Get("Bg"), Child = text
        };
    }

    private void RefreshFileNames()
    {
        string first = _frameSource ?? _previewVideo.FileName;
        string? second = _hasSecondSource ? _referenceMonitor?.SourcePath : null;
        string firstName = System.IO.Path.GetFileName(first);
        string secondName = System.IO.Path.GetFileName(second ?? "");
        bool sameName = second is not null && string.Equals(firstName, secondName, StringComparison.OrdinalIgnoreCase);
        _primaryFileName.Text = sameName ? first : firstName;
        _primaryFileName.ToolTip = _primaryFileName.Text;
        _referenceMonitor?.SetFileName(sameName ? second! : secondName);
    }

    private async Task<System.Windows.Media.Imaging.BitmapSource?> RenderIndexedFrameAsync(string source, long frame, bool quality, CancellationToken token, bool nativeResolution = false)
    {
        async Task<System.Windows.Media.Imaging.BitmapSource?> Fallback(CancellationToken fallbackToken)
        {
            if (quality) BeginScreenshotProgress();
            try { return await ActiveAreaPreviewService.RenderFrameAsync(_previewVideo, source, frame, quality, fallbackToken, nativeResolution); }
            finally { if (quality) EndScreenshotProgress(); }
        }
        if (nativeResolution)
            return await _nativeScreenshotPreview.RenderAsync(_previewVideo, source, frame, token, quality, quality, true) ?? await Fallback(token);
        return await L5IndexedPreview.RenderWithFallbackAsync(
            t => _indexedPreview.RenderAsync(_previewVideo, source, frame, t, quality, quality), Fallback, token, image =>
            {
                if (_frameClosed || _frameSource != source || _requestedFrame != frame) return;
                _surface.Image = image;
                UpdateScreenshotContrast(_screenshotButton, image);
                _surface.InvalidateVisual();
                RefreshPreviewInfo(image);
                if (quality) PreviewChanged?.Invoke(image);
            });
    }

    private async Task RenderSelectedFrameAsync(bool fullQuality)
    {
        if (_frameClosed || _frameSource is null || _requestedFrame < 1) return;
        if (!fullQuality && _frameRender is not null) return;
        _frameRender?.Cancel();
        var cts = new CancellationTokenSource();
        _frameRender = cts;
        long frame = _requestedFrame;
        if (!fullQuality) _lastLiveFrame = frame;
        try
        {
            var image = await RenderIndexedFrameAsync(_frameSource, frame, fullQuality, cts.Token);
            if (!_frameClosed && !cts.IsCancellationRequested && frame == _requestedFrame && image is not null)
            {
                _surface.Image = image; UpdateScreenshotContrast(_screenshotButton, image); _surface.InvalidateVisual();
                RefreshPreviewInfo(image);
                if (fullQuality && frame == _requestedFrame) PreviewChanged?.Invoke(image);
                if (fullQuality && _frameSource is string source)
                    _screenshotWarmup.Schedule(async token =>
                        await _nativeScreenshotPreview.RenderAsync(_previewVideo, source, frame, token, false, true, true)
                        ?? await ActiveAreaPreviewService.RenderFrameAsync(_previewVideo, source, frame, true, token, true));
                if (fullQuality && frame == _requestedFrame) ScheduleFramePrefetch();
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        { System.Diagnostics.Debug.WriteLine(ex); }
        finally
        {
            if (ReferenceEquals(_frameRender, cts)) _frameRender = null;
            cts.Dispose();
        }
    }
    private static string? MeasurementSourceKey(string? first, string? second)
    {
        static string? Identity(string? path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
                var file = new FileInfo(path);
                return file.FullName + "|" + file.Length + "|" + file.LastWriteTimeUtc.Ticks;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
        }
        return Identity(first) is string a && Identity(second) is string b ? a + "\n" + b : null;
    }

    private void SaveSessionMeasurements()
    {
        if (_measurementSourceKey is not string key) return;
        SessionMeasurements[key] = [.. _measurements];
        _measurementSourceKey = null;
    }

    private void AddMeasurement(int monitor, long frame)
    {
        if (!_hasSecondSource) return;
        if (monitor == 1) _measurementFlash.Pulse();
        else _referenceMonitor?.FlashMeasurement();
        if (_pendingMeasurement is { } pending && pending.Monitor != monitor)
        {
            _measurements.Add(monitor == 1 ? (frame, pending.Frame, "") : (pending.Frame, frame, ""));
            _pendingMeasurement = null;
        }
        else _pendingMeasurement = (monitor, frame);
        RefreshMeasurementList();
        RefreshDelay();
    }

    private void RemoveMeasurement()
    {
        if (_pendingMeasurement.HasValue) _pendingMeasurement = null;
        else if (_measurements.Count > 0) _measurements.RemoveAt(_measurements.Count - 1);
        RefreshMeasurementList();
        RefreshDelay();
    }

    internal static ControlTemplate LargeIconHitTemplate()
    {
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        var hitArea = new FrameworkElementFactory(typeof(Border));
        hitArea.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        hitArea.AppendChild(presenter);
        return new ControlTemplate(typeof(Button)) { VisualTree = hitArea };
    }

    private static Button MeasurementDeleteButton(string tooltip)
    {
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        var body = new ShapePath
        {
            Data = Geometry.Parse("M 7,9 L 8,21 L 16,21 L 17,9 M 10,11 L 10,18 M 14,11 L 14,18"),
            StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round
        };
        var rotation = new RotateTransform(0, 5, 7);
        var lid = new ShapePath
        {
            Data = Geometry.Parse("M 5,7 L 19,7 M 9,7 L 9,4 L 15,4 L 15,7"),
            StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, RenderTransform = rotation
        };
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(body); canvas.Children.Add(lid);
        var button = new Button
        {
            Template = LargeIconHitTemplate(),
            Width = 36, Height = 36, ToolTip = tooltip, Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            Content = new Viewbox { Width = 20, Height = 20, Child = canvas }
        };
        void SetColor(bool hover)
        {
            string key = hover ? "PaletteProgressFill" : "TextMuted";
            body.SetResourceReference(ShapePath.StrokeProperty, key);
            lid.SetResourceReference(ShapePath.StrokeProperty, key);
        }
        void AnimateLid(double angle) => rotation.BeginAnimation(RotateTransform.AngleProperty,
            new System.Windows.Media.Animation.DoubleAnimation(angle, TimeSpan.FromMilliseconds(150)));
        SetColor(false);
        button.MouseEnter += (_, _) => { SetColor(true); AnimateLid(-35); };
        button.MouseLeave += (_, _) => { SetColor(false); AnimateLid(0); };
        button.Unloaded += (_, _) => rotation.BeginAnimation(RotateTransform.AngleProperty, null);
        return button;
    }
    internal static Button MeasurementArrow(string tooltip, int direction)
    {
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        var motion = new TranslateTransform();
        var arrow = new ShapePath
        {
            Data = Geometry.Parse(direction < 0
                ? "M 22,12 L 10,12 M 15,7 L 10,12 L 15,17"
                : "M 10,12 L 22,12 M 17,7 L 22,12 L 17,17"),
            StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            RenderTransform = motion
        };
        arrow.SetResourceReference(ShapePath.StrokeProperty, "TextMuted");
        var canvas = new Canvas { Width = 32, Height = 24 };
        canvas.Children.Add(arrow);
        var button = new Button
        {
            Template = LargeIconHitTemplate(),
            Width = 36, Height = 36, Margin = new Thickness(0, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand, ToolTip = tooltip,
            Content = new Viewbox { Width = 26, Height = 20, Child = canvas }
        };
        AttachArrowHover(button, arrow, motion, direction);
        return button;
    }

    private static void AttachArrowHover(Button button, ShapePath arrow, TranslateTransform motion, int direction)
    {
        void Stop()
        {
            motion.BeginAnimation(TranslateTransform.XProperty, null);
            arrow.SetResourceReference(ShapePath.StrokeProperty, "TextMuted");
        }
        button.MouseEnter += (_, _) =>
        {
            if (!button.IsEnabled) return;
            arrow.SetResourceReference(ShapePath.StrokeProperty, "PaletteProgressFill");
            motion.BeginAnimation(TranslateTransform.XProperty,
                new System.Windows.Media.Animation.DoubleAnimation(0, direction * 4, TimeSpan.FromMilliseconds(220))
                { AutoReverse = true, RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
        };
        button.MouseLeave += (_, _) => Stop();
        button.IsEnabledChanged += (_, _) => { button.Opacity = button.IsEnabled ? 1 : 0.35; if (!button.IsEnabled) Stop(); };
        button.Unloaded += (_, _) => Stop();
    }

    private long? GetCommonMeasurementDelay()
    {
        if (_measurements.Count == 0) return null;
        long delay = _measurements[0].First - _measurements[0].Second;
        return _measurements.All(point => point.First - point.Second == delay) ? delay : null;
    }
    private void RefreshMeasurementList()
    {
        _measurementRows.Children.Clear();
        _measurementArrows.Clear();
        _measurementList.Visibility = _hasSecondSource ? Visibility.Visible : Visibility.Collapsed;
        if (_measurementList.Visibility != Visibility.Visible) return;
        long? commonDelay = GetCommonMeasurementDelay();
        Grid MakeRow()
        {
            var row = new Grid { Height = 40 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(36) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2.2, GridUnitType.Star), MinWidth = 80 });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 130 });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 130 });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 130 });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(108) });
            return row;
        }
        void AddCell(Grid row, UIElement element, int col)
        {
            Grid.SetColumn(element, col); row.Children.Add(element);
        }
        var header = MakeRow();
        foreach (var (label, col) in new[] { (T("Note"), 1), (T("Monitor 1"), 2), (T("Monitor 2"), 3), (T("Delay (frames)"), 4) })
            AddCell(header, new TextBlock { Text = label, Foreground = DdvtPalette.Get("TextMuted"),
                VerticalAlignment = VerticalAlignment.Center }, col);
        _measurementRows.Children.Add(header);
        for (int i = 0; i < _measurements.Count; i++)
        {
            int index = i;
            var point = _measurements[i];
            var row = MakeRow();
            TextBlock ValueText(string label)
            {
                var text = new TextBlock { Text = label, Foreground = DdvtPalette.Get("TextMain"),
                    VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(4) };
                return text;
            }
            TextBlock FrameLink(long frame, int monitor)
            {
                var text = ValueText(frame.ToString(CultureInfo.InvariantCulture));
                text.FontSize = 14;
                text.Cursor = Cursors.Hand;
                text.ToolTip = T("Set monitor {0} to this frame", monitor);
                text.ToolTipOpening += (_, _) => text.ToolTip = _referenceMonitor?.IsLocked == true
                    ? T("Set both monitors to this frame") : T("Set monitor {0} to this frame", monitor);
                text.MouseLeftButtonUp += (_, e) =>
                {
                    if (!_hasSecondSource || _referenceMonitor is not { } reference) return;
                    if (reference.IsLocked)
                    {
                        if (frame < 1 || frame > (long)_frameSlider.Maximum || frame > reference.FrameCount) return;
                        _syncSecondFrame = true;
                        try { _frameSlider.Value = frame; }
                        finally { _syncSecondFrame = false; }
                        reference.SetFrame(frame);
                        _idleTimer.Stop(); _liveTimer.Stop();
                        _ = RenderSelectedFrameAsync(true);
                    }
                    else if (monitor == 1) ShowMeasurementOnPrimary(frame);
                    else if (frame >= 1 && frame <= reference.FrameCount) reference.SetFrame(frame);
                    RefreshDelay();
                    e.Handled = true;
                };
                return text;
            }
            AddCell(row, ValueText((i + 1).ToString(CultureInfo.InvariantCulture)), 0);
            var note = new TextBox
            {
                Text = point.Note, Height = 28, Margin = new Thickness(0, 0, 10, 0),
                VerticalContentAlignment = VerticalAlignment.Center, ToolTip = T("Note")
            };
            note.SetResourceReference(FrameworkElement.StyleProperty, "DdvtNumericInput");
            note.TextChanged += (_, _) =>
            {
                if (index < _measurements.Count)
                {
                    var current = _measurements[index];
                    _measurements[index] = (current.First, current.Second, note.Text);
                }
            };
            AddCell(row, note, 1);
            AddCell(row, FrameLink(point.First, 1), 2);
            AddCell(row, FrameLink(point.Second, 2), 3);
            long delay = point.First - point.Second;
            AddCell(row, new TextBlock { Text = delay.ToString("+0;-0;0", CultureInfo.InvariantCulture),
                Foreground = DdvtPalette.Get(commonDelay.HasValue ? "SuccessText" : "WarningText"),
                VerticalAlignment = VerticalAlignment.Center }, 4);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var left = MeasurementArrow(T("Show the monitor 2 measurement point on monitor 1"), -1);
            var right = MeasurementArrow(T("Show the monitor 1 measurement point on monitor 2"), 1);
            left.Click += (_, _) => ShowMeasurementOnPrimary(point.Second);
            right.Click += (_, _) =>
            {
                if (!_hasSecondSource || _referenceMonitor is null || point.First < 1 || point.First > _referenceMonitor.FrameCount) return;
                _referenceMonitor.SetFrame(point.First);
                RefreshDelay();
            };
            _measurementArrows.Add((point.First, point.Second, left, right));
            var delete = MeasurementDeleteButton(T("Delete measurement point"));
            delete.Click += (_, _) => { _measurements.RemoveAt(index); RefreshMeasurementList(); RefreshDelay(); };
            actions.Children.Add(left); actions.Children.Add(right); actions.Children.Add(delete);
            AddCell(row, actions, 5);
            _measurementRows.Children.Add(row);
        }
        if (_pendingMeasurement is { } pending)
        {
            var row = MakeRow();
            TextBlock PendingText(long value) => new()
            {
                Text = value.ToString(CultureInfo.InvariantCulture),
                FontSize = 14,
                Foreground = DdvtPalette.Get("WarningText"),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(4)
            };
            AddCell(row, PendingText(_measurements.Count + 1), 0);
            AddCell(row, PendingText(pending.Frame), pending.Monitor == 1 ? 2 : 3);
            _measurementRows.Children.Add(row);
        }
        UpdateMeasurementArrows();
    }

    private void UpdateMeasurementArrows()
    {
        if (_referenceMonitor is null) return;
        long maxFirst = (long)_frameSlider.Maximum, maxSecond = _referenceMonitor.FrameCount;
        foreach (var (firstFrame, secondFrame, left, right) in _measurementArrows)
        {
            left.IsEnabled = secondFrame >= 1 && secondFrame <= maxFirst;
            right.IsEnabled = firstFrame >= 1 && firstFrame <= maxSecond;
        }
    }

    internal void NavigateSceneCut(long frame, int monitor)
    {
        if (!_hasSecondSource || _referenceMonitor is not { } reference)
        {
            if (monitor == 1)
                _frameSlider.Value = Math.Clamp(frame + _singleSceneDelay, (long)_frameSlider.Minimum, (long)_frameSlider.Maximum);
            return;
        }
        long delay = reference.CurrentFrame - _requestedFrame;
        if (monitor == 1)
        {
            if (frame < 1 || frame > (long)_frameSlider.Maximum) return;
            _syncSecondFrame = true;
            try { _frameSlider.Value = frame; }
            finally { _syncSecondFrame = false; }
            if (reference.IsLocked) reference.SetFrame(Math.Clamp(frame + delay, 1, reference.FrameCount));
            _idleTimer.Stop(); _liveTimer.Stop();
            _ = RenderSelectedFrameAsync(true);
        }
        else
        {
            if (frame < 1 || frame > reference.FrameCount) return;
            if (reference.IsLocked)
            {
                long primary = Math.Clamp(frame - delay, 1, (long)_frameSlider.Maximum);
                _syncSecondFrame = true;
                try { _frameSlider.Value = primary; }
                finally { _syncSecondFrame = false; }
                _idleTimer.Stop(); _liveTimer.Stop();
                _ = RenderSelectedFrameAsync(true);
            }
            reference.SetFrame(frame);
        }
        RefreshDelay();
    }

    private void ShowMeasurementOnPrimary(long frame)
    {
        if (!_hasSecondSource || frame < 1 || frame > (long)_frameSlider.Maximum) return;
        _syncSecondFrame = true;
        try { _frameSlider.Value = frame; }
        finally { _syncSecondFrame = false; }
        _idleTimer.Stop(); _liveTimer.Stop();
        _ = RenderSelectedFrameAsync(true);
        RefreshDelay();
    }

    internal static Button CreateRpuSceneButton()
    {
        var symbol = new Viewbox { Width = 20, Height = 20,
            Child = DynamicRangeVectorBadge.DolbySymbol(DdvtPalette.Get("TextMain")) };
        return AttachActionPulse(new Button
        {
            Style = (Style)Application.Current.FindResource("DdvtIconButton"),
            Width = 40, Height = 40, Margin = new Thickness(10, 0, 0, 0),
            Content = symbol, ToolTip = T("Read RPU scene cuts for this monitor.")
        });
    }

    private static bool HasHdrScenes(VideoAnalysisResult? video) => video?.HasHdr10Plus == true;

    private static Button CreateHdrSceneButton() => AttachActionPulse(new Button
    {
        Style = (Style)Application.Current.FindResource("DdvtIconButton"),
        Width = 40, Height = 40, Uid = "hdr-scenes",
        Content = new Viewbox { Width = 20, Height = 20,
            Child = DynamicRangeVectorBadge.Hdr10PlusSymbol(DdvtPalette.Get("TextMain")) },
        ToolTip = T("Read HDR10+ scene cuts for this monitor.")
    });

    private static Button AttachActionPulse(Button button)
    {
        bool pulsing = false;
        void Refresh()
        {
            bool active = button.IsLoaded && button.IsVisible && button.IsEnabled;
            if (active == pulsing) return;
            pulsing = active;
            if (active)
            {
                var pulse = new DoubleAnimation(1.0, 0.55, TimeSpan.FromMilliseconds(850))
                {
                    AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever
                };
                button.BeginAnimation(UIElement.OpacityProperty, pulse);
            }
            else button.BeginAnimation(UIElement.OpacityProperty, null);
        }
        button.Loaded += (_, _) => Refresh();
        button.Unloaded += (_, _) =>
        {
            pulsing = false;
            button.BeginAnimation(UIElement.OpacityProperty, null);
        };
        button.IsVisibleChanged += (_, _) => Refresh();
        button.IsEnabledChanged += (_, _) => Refresh();
        return button;
    }

    internal void ConfigureInjectorScenes(string? rpu, string? hdr)
    {
        _injectorSceneMode = true;
        _injectorRpuScenes = !string.IsNullOrWhiteSpace(rpu) && File.Exists(rpu) ? rpu : null;
        _injectorHdrScenes = !string.IsNullOrWhiteSpace(hdr) && File.Exists(hdr) ? hdr : null;
        _primaryRpuButton.Visibility = _injectorRpuScenes is not null ? Visibility.Visible : Visibility.Collapsed;
        _primaryHdrButton.Visibility = _injectorHdrScenes is not null ? Visibility.Visible : Visibility.Collapsed;
        if (_referenceMonitor is not null) _referenceMonitor.Input.Visibility = Visibility.Collapsed;
        if (_frameSource is string source) _ = RestoreInjectorScenesAsync(source);
    }

    private async Task RestoreInjectorScenesAsync(string source)
    {
        try
        {
            foreach (var (path, hdr, button) in new[] {
                (_injectorHdrScenes, true, _primaryHdrButton), (_injectorRpuScenes, false, _primaryRpuButton) })
            {
                if (path is null) continue;
                var cuts = await SessionSceneCutsCache.FindAsync(path, _scanLifetime.Token, hdr);
                if (_frameClosed || _frameSource != source || cuts is not { Frames.Length: > 0 }) continue;
                _primaryScenes?.RestoreCached(source, cuts, frame =>
                    _frameSlider.Value = Math.Clamp(frame + _singleSceneDelay, (long)_frameSlider.Minimum, (long)_frameSlider.Maximum), hdr);
                button.Visibility = Visibility.Collapsed;
            }
            UpdateSceneEditorTitle();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { System.Diagnostics.Debug.WriteLine(ex); }
    }

    private void RefreshSceneComparisons()
    {
        if (_primaryScenes is null || _referenceScenes is null) return;
        string? first = _frameSource, second = _referenceMonitor?.SourcePath;
        var secondVideo = _referenceMonitor?.Video;
        // Frame numbers are comparable only on the same frame-rate grid.
        bool comparable = _hasSecondSource && !string.IsNullOrWhiteSpace(first) &&
            !string.IsNullOrWhiteSpace(second) &&
            !string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase) &&
            secondVideo is not null &&
            ActiveAreaPreviewService.TryFrameRate(_previewVideo.FrameRate, out double firstRate) &&
            ActiveAreaPreviewService.TryFrameRate(secondVideo.FrameRate, out double secondRate) &&
            firstRate > 0 && Math.Abs(firstRate - secondRate) < 0.0001;
        bool[] types = [false, true]; // RPU, HDR10+
        var left = types.ToDictionary(hdr => hdr, hdr =>
            comparable && _primaryScenes.IsLoadedFor(first!, hdr) ? _primaryScenes.GetFrames(hdr) : null);
        var right = types.ToDictionary(hdr => hdr, hdr =>
            comparable && _referenceScenes.IsLoadedFor(second!, hdr) ? _referenceScenes.GetFrames(hdr) : null);
        bool HasFrames(long[]? frames) => frames is { Length: > 0 };
        var pairs = types.Where(hdr => HasFrames(left[hdr]) && HasFrames(right[hdr]))
            .Select(hdr => (Left: hdr, Right: hdr)).ToList();
        if (pairs.Count == 0)
            pairs.AddRange(from a in types from b in types
                where a != b && HasFrames(left[a]) && HasFrames(right[b])
                select (Left: a, Right: b));
        foreach (bool hdr in types)
        {
            var leftPair = pairs.Where(pair => pair.Left == hdr).ToArray();
            var rightPair = pairs.Where(pair => pair.Right == hdr).ToArray();
            _primaryScenes.SetFrameComparison(hdr, leftPair.Length > 0
                ? right[leftPair[0].Right]!.ToHashSet() : null);
            _referenceScenes.SetFrameComparison(hdr, rightPair.Length > 0
                ? left[rightPair[0].Left]!.ToHashSet() : null);
        }
    }

    internal async Task OpenRpuScenesAsync(Button button, string source, VideoAnalysisResult video, Action<long> navigate)
    {
        if (button.Tag is not L5RpuScenePanel panel) return;
        if (!_hasSecondSource && ReferenceEquals(panel, _primaryScenes))
        {
            _singleDelayVisible = true;
            ConfigureDelayMode();
        }
        button.IsEnabled = false;
        bool referenceOperation = ReferenceEquals(panel, _referenceScenes);
        bool hdr = button.Uid == "hdr-scenes";
        string? metadataPath = referenceOperation ? null : hdr ? _injectorHdrScenes : _injectorRpuScenes;
        BeginScreenshotProgress(referenceOperation);
        if (referenceOperation) _referenceSceneBusy++; else _primarySceneBusy++;
        _sceneProgress[button] = (referenceOperation, 0);
        UpdateSceneProgress(referenceOperation);
        RefreshSharedProgress();
        bool active = true;
        var progress = new Progress<double?>(value =>
        {
            if (!active) return;
            _sceneProgress[button] = (referenceOperation, value);
            UpdateSceneProgress(referenceOperation);
            RefreshSharedProgress();
        });
        try
        {
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Render);
            var sceneVideo = !referenceOperation && _externalSceneVideo is not null ? _externalSceneVideo : video;
            int? selectedRpu = null;
            bool multipleRpu = false;
            if (!hdr && metadataPath is null && !sceneVideo.IsRawElementaryStream &&
                sceneVideo.StreamLayout is { HevcStreams.Count: > 1 } layout)
            {
                var candidates = await RpuStreamDetector.FindAsync(source,
                    new DDVT.Toolset.Core.Tools.ToolLocator(), new DDVT.Toolset.Core.Processes.ProcessRunner(), _scanLifetime.Token);
                if (candidates.Length == 0) throw new InvalidDataException(T("No Dolby Vision RPU detected."));
                if (candidates.Length == 1) selectedRpu = candidates[0];
                else
                {
                    multipleRpu = true;
                    var picker = new VideoStreamPicker(this, sceneVideo, candidates.ToHashSet());
                    if (picker.ShowDialog() != true || picker.SelectedIndex is not int ordinal) return;
                    selectedRpu = layout.AllVideoStreams[ordinal].Index;
                }
                sceneVideo = sceneVideo with { SelectedVideoStreamIndex = selectedRpu };
            }
            await panel.LoadAsync(source, sceneVideo, navigate, progress, hdr, metadataPath,
                multipleRpu ? selectedRpu : null);
            UpdateSceneEditorTitle();
            _sceneProgress[button] = (referenceOperation, 100);
            UpdateSceneProgress(referenceOperation);
            RefreshSharedProgress();
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Render);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            if (!_frameClosed) MessageBox.Show(this, T("The RPU scene-cut export was not created.") + Environment.NewLine + ex.Message,
                T("Scene cuts"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            active = false;
            if (referenceOperation) _referenceSceneBusy = Math.Max(0, _referenceSceneBusy - 1);
            else _primarySceneBusy = Math.Max(0, _primarySceneBusy - 1);
            _sceneProgress.Remove(button);
            UpdateSceneProgress(referenceOperation);
            EndScreenshotProgress(referenceOperation);
            button.IsEnabled = true;
            if (panel.IsLoadedFor(source, hdr)) button.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateSceneEditorTitle()
    {
        Title = _hasSecondSource || _primaryScenes?.HasLoadedScenes == true || _referenceScenes?.HasLoadedScenes == true
            ? DdvtWindowTitle.L5SceneOffsetEditor : DdvtWindowTitle.L5Editor;
    }

    private void UpdateSceneProgress(bool reference)
    {
        var values = _sceneProgress.Values.Where(v => v.Reference == reference).Select(v => v.Value).ToArray();
        double? progress = values.Length > 0 && values.All(v => v.HasValue) ? values.Average(v => v!.Value) : null;
        if (reference) _referenceSceneProgress = progress; else _primarySceneProgress = progress;
    }

    private readonly Button _screenshotButton;
    private readonly Button _primaryRpuButton;
    private readonly Button _primaryHdrButton;
    private Button? _referenceHdrButton;
    private string? _injectorRpuScenes, _injectorHdrScenes;
    private bool _injectorSceneMode;
    private VideoAnalysisResult? _externalSceneVideo;

    internal static void UpdateScreenshotContrast(Button button, ImageSource image)
    {
        if (image is not System.Windows.Media.Imaging.BitmapSource bitmap ||
            button.Content is not Viewbox { Child: Canvas canvas } ||
            canvas.Children.OfType<ShapePath>().ToArray() is not [var outline, var icon]) return;
        try
        {
            var converted = new System.Windows.Media.Imaging.FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            int width = Math.Max(1, bitmap.PixelWidth / 25), height = Math.Max(1, bitmap.PixelHeight / 20);
            int x = Math.Clamp(bitmap.PixelWidth - width * 2, 0, bitmap.PixelWidth - width);
            int y = Math.Clamp(height / 2, 0, bitmap.PixelHeight - height);
            byte[] pixels = new byte[checked(width * height * 4)];
            converted.CopyPixels(new Int32Rect(x, y, width, height), pixels, width * 4, 0);
            double luminance = 0;
            for (int i = 0; i < pixels.Length; i += 4)
                luminance += .2126 * pixels[i + 2] + .7152 * pixels[i + 1] + .0722 * pixels[i];
            bool bright = luminance / (width * height) > 150;
            icon.Stroke = bright ? Brushes.Black : Brushes.White;
            outline.Stroke = bright ? Brushes.White : Brushes.Black;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            icon.Stroke = Brushes.White;
            outline.Stroke = Brushes.Black;
        }
    }

    internal static Style CreateMonitorIconButtonStyle()
    {
        var shell = new FrameworkElementFactory(typeof(Border));
        shell.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        shell.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        shell.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background")
            { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent) });
        shell.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush")
            { RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent) });
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        shell.AppendChild(presenter);
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Button)) { VisualTree = shell }));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(UIElement.RenderTransformOriginProperty, new Point(.5, .5)));
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromArgb(210, 8, 39, 53))));
        hover.Setters.Add(new Setter(Control.BorderBrushProperty, DdvtPalette.Get("Accent")));
        hover.Setters.Add(new Setter(UIElement.RenderTransformProperty, new ScaleTransform(1.08, 1.08)));
        hover.Setters.Add(new Setter(UIElement.EffectProperty, new System.Windows.Media.Effects.DropShadowEffect
        {
            Color = Colors.Black, BlurRadius = 9, ShadowDepth = 3, Opacity = .65
        }));
        style.Triggers.Add(hover);
        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(UIElement.RenderTransformProperty, new ScaleTransform(.94, .94)));
        pressed.Setters.Add(new Setter(UIElement.EffectProperty, new System.Windows.Media.Effects.DropShadowEffect
        {
            Color = Colors.Black, BlurRadius = 2, ShadowDepth = 0, Opacity = .5
        }));
        pressed.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromArgb(230, 5, 23, 32))));
        style.Triggers.Add(pressed);
        return style;
    }

    internal static Button CreateScreenshotButton()
    {
        var style = CreateMonitorIconButtonStyle();
        var iconView = MakeIcon("M 3,16 L 3,5 Q 3,3 5,3 L 16,3 M 7,8 L 19,8 Q 21,8 21,10 L 21,20 Q 21,22 19,22 L 9,22 Q 7,22 7,20 Z M 17,2 L 18,5 L 21,6 L 18,7 L 17,10 L 16,7 L 13,6 L 16,5 Z");
        var iconCanvas = (Canvas)iconView.Child;
        var iconPath = (ShapePath)iconCanvas.Children[0];
        iconPath.Stroke = Brushes.White;
        iconCanvas.Children.Insert(0, new ShapePath { Data = iconPath.Data, Stroke = Brushes.Black,
            StrokeThickness = 4, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round });
        var button = new Button
        {
            Style = style, Width = 40, Height = 40,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 8, 8, 0), Cursor = Cursors.Hand, ToolTip = T("Save screenshot"),
            Content = iconView
        };
        return button;
    }

    private async Task SaveScreenshotAsync(Button button)
    {
        if (string.IsNullOrWhiteSpace(_frameSource) || _frameClosed) return;
        if (_comparisonSwitch.IsChecked == true)
        {
            await SaveComparisonAsync(button);
            return;
        }
        string source = _frameSource;
        long frame = _requestedFrame;
        await SaveScreenshotAsync(this, button, source, frame, _previewVideo,
            () => RenderIndexedFrameAsync(source, frame, true, _scanLifetime.Token, nativeResolution: true), _scanLifetime.Token, _video);
    }

    internal static async Task SaveScreenshotAsync(Window owner, Button button, string source, long frame,
        VideoAnalysisResult video, Func<Task<System.Windows.Media.Imaging.BitmapSource?>> render, CancellationToken token,
        ActiveArea? measuredArea = null)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = T("Save screenshot"), Filter = T("PNG image (*.png)") + "|*.png",
            DefaultExt = ".png", AddExtension = true, OverwritePrompt = true,
            InitialDirectory = OutputFolderPreference.GetInitialDirectory(source),
            FileName = System.IO.Path.GetFileNameWithoutExtension(source) + "_[Screenshot]_" + frame.ToString(CultureInfo.InvariantCulture) + ".png"
        };
        if (dialog.ShowDialog(owner) != true) return;
        OutputFolderPreference.RememberSelectedPath(dialog.FileName, source);
        button.IsEnabled = false;
        var progressOwner = owner as L5EditorWindow;
        bool referenceOperation = button.Tag is L5ReferenceMonitor;
        progressOwner?.BeginScreenshotProgress(referenceOperation);
        var timing = System.Diagnostics.Stopwatch.StartNew();
        long renderMs = 0, composeMs = 0;
        try
        {
            var frameBitrate = ScreenshotHeaderSettings.Includes("Bitrate")
                ? ScreenshotFrameBitrate.GetAsync(source, video, frame, token) : Task.FromResult<double?>(null);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Render);
            var image = await render();
            renderMs = timing.ElapsedMilliseconds;
            token.ThrowIfCancellationRequested();
            if (image is null) throw new InvalidOperationException(T("Unable to save the screenshot."));
            double? bitrate = await frameBitrate;
            token.ThrowIfCancellationRequested();
            var screenshot = ComposeScreenshot(image, System.IO.Path.GetFileName(source), video, frame,
                measuredArea ?? video.DetectedAreaValues, bitrate);
            screenshot.Freeze();
            composeMs = timing.ElapsedMilliseconds - renderMs;
            string destination = dialog.FileName;
            await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(screenshot));
                using var stream = System.IO.File.Create(destination);
                encoder.Save(stream);
            }, token);
            if (ProcessingSettings.DebugLogging)
            {
                var log = new AnalysisDebugLog(source, "L5 Editor", "Screenshot timing");
                log.Write("Screenshot timing", $"Render: {renderMs} ms; compose: {composeMs} ms; PNG: {timing.ElapsedMilliseconds - renderMs - composeMs} ms");
            }
            if (!token.IsCancellationRequested && button.IsLoaded)
                ShowScreenshotConfirmation(button);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            if (!token.IsCancellationRequested && owner.IsLoaded) MessageBox.Show(owner, T("Unable to save the screenshot.") + Environment.NewLine + ex.Message,
                T("Save screenshot"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            progressOwner?.EndScreenshotProgress(referenceOperation);
            if (!token.IsCancellationRequested) button.IsEnabled = true;
        }
    }

    private void BeginScreenshotProgress(bool reference = false)
    {
        if (reference) _referenceOperationBusy++; else _screenshotBusy++;
        RefreshSharedProgress();
    }

    private void EndScreenshotProgress(bool reference = false)
    {
        if (reference) { if (_referenceOperationBusy > 0) _referenceOperationBusy--; }
        else if (_screenshotBusy > 0) _screenshotBusy--;
        RefreshSharedProgress();
    }

    private void RefreshSharedProgress()
    {
        if (_scanStatus is null || _scanProgress is null || _scanPercent is null) return;
        if (_comparisonRunning)
        {
            _scanProgress.IsIndeterminate = false;
            _scanProgress.Value = _comparisonProgress;
            _scanPercent.Text = $"{_comparisonProgress:0} %";
            _scanProgress.Visibility = _scanPercent.Visibility = _scanStatus.Visibility = Visibility.Visible;
            _referenceProgress.Visibility = _referencePercent.Visibility = Visibility.Collapsed;
            return;
        }
        if (_scanning && !_hasSecondSource && _primarySceneBusy == 0 && _referenceSceneBusy == 0)
        {
            _scanProgress.IsIndeterminate = !_initialScanProgress.HasValue;
            _scanProgress.Value = _initialScanProgress ?? 0;
            _scanPercent.Text = _initialScanProgress is double scan ? $"{scan:0} %" : "";
            _scanProgress.Visibility = _scanPercent.Visibility = _scanStatus.Visibility = Visibility.Visible;
            return;
        }
        bool busy = _screenshotBusy > 0 || _referenceOperationBusy > 0 || _indexedBusy || _referenceIndexedBusy || _primarySceneBusy > 0 || _referenceSceneBusy > 0;
        if (_hasSecondSource)
        {
            bool primaryBusy = _scanning || _indexedBusy || _screenshotBusy > 0 || _primarySceneBusy > 0;
            double? primaryProgress = _primarySceneBusy > 0 ? _primarySceneProgress : _scanning ? _initialScanProgress : _primaryIndexProgress;
            double? referenceProgress = _referenceSceneBusy > 0 ? _referenceSceneProgress : _referenceIndexProgress;
            _scanProgress.IsIndeterminate = primaryBusy && !primaryProgress.HasValue;
            _scanProgress.Value = primaryProgress ?? 0;
            _scanPercent.Text = primaryProgress is double primary ? $"{primary:0} %" : "";
            _scanProgress.Visibility = primaryBusy ? Visibility.Visible : Visibility.Collapsed;
            _scanPercent.Visibility = primaryBusy && primaryProgress.HasValue ? Visibility.Visible : Visibility.Collapsed;
            bool referenceBusy = _referenceIndexedBusy || _referenceOperationBusy > 0 || _referenceSceneBusy > 0;
            _referenceProgress.IsIndeterminate = referenceBusy && !referenceProgress.HasValue;
            _referenceProgress.Value = referenceProgress ?? 0;
            _referencePercent.Text = referenceProgress is double reference ? $"{reference:0} %" : "";
            _referenceProgress.Visibility = referenceBusy ? Visibility.Visible : Visibility.Collapsed;
            _referencePercent.Visibility = referenceBusy && referenceProgress.HasValue
                ? Visibility.Visible : Visibility.Collapsed;
            _scanStatus.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        _referenceProgress.Visibility = _referencePercent.Visibility = Visibility.Collapsed;
        double? indexProgress = _primarySceneBusy > 0 ? _primarySceneProgress :
            _indexedBusy ? _primaryIndexProgress : null;
        _scanProgress.IsIndeterminate = busy && !indexProgress.HasValue;
        if (indexProgress is double percent)
        {
            _scanProgress.Value = percent;
            _scanPercent.Text = $"{percent:0} %";
        }
        _scanProgress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        _scanPercent.Visibility = busy && indexProgress.HasValue ? Visibility.Visible : Visibility.Collapsed;
        _scanStatus.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void ShowScreenshotConfirmation(Button button)
    {
        if (button.Parent is not Grid host) return;
        var notice = new Border
        {
            Background = DdvtPalette.Get("Bg"), BorderBrush = DdvtPalette.Get("TextMuted"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(9, 5, 9, 5), IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center, Opacity = 0,
            Child = new TextBlock { Text = T("Screenshot created"), Foreground = DdvtPalette.Get("TextMain"),
                FontSize = 12, FontWeight = FontWeights.SemiBold }
        };
        var noticeHost = new Grid
        {
            Height = button.Height, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, button.Margin.Top, 54, 0),
            IsHitTestVisible = false
        };
        noticeHost.Children.Add(notice);
        Grid.SetRow(noticeHost, Grid.GetRow(button));
        System.Windows.Controls.Panel.SetZIndex(noticeHost, 12);
        host.Children.Add(noticeHost);
        notice.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        void OnUnloaded(object sender, RoutedEventArgs args)
        {
            button.Unloaded -= OnUnloaded;
            timer.Stop();
            host.Children.Remove(noticeHost);
        }
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            button.Unloaded -= OnUnloaded;
            host.Children.Remove(noticeHost);
        };
        button.Unloaded += OnUnloaded;
        timer.Start();
    }

    private static System.Windows.Media.Imaging.BitmapSource ComposeScreenshot(
        System.Windows.Media.Imaging.BitmapSource image, string fileName, VideoAnalysisResult video, long frame,
        ActiveArea? measuredArea, double? frameBitrate)
    {
        var screenshotGold = new SolidColorBrush(Color.FromRgb(201, 152, 69));
        screenshotGold.Freeze();
        string format = video.DetectedFormat;
        bool Contains(string value) => format.Contains(value, StringComparison.OrdinalIgnoreCase);
        var labels = new List<string>();
        if (Contains("HDR10+")) labels.Add(DemuxPanel.Hdr10PlusBadgeText(format));
        else if (Contains("HLG")) labels.Add("HLG");
        else if (Contains("HDR10")) labels.Add("HDR10");
        else if (Contains("HDR")) labels.Add("HDR");
        else if (Contains("SDR")) labels.Add("SDR");
        else if (video.HasPqSignal && !video.HasDolbyVision) labels.Add("HDR");
        if (video.HasDolbyVision)
        {
            string profile = video.DolbyVisionProfile.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase)
                ? video.DolbyVisionProfile : int.TryParse(video.RpuProfile, out int n) ? "Profile " + n : "";
            if (profile.StartsWith("Profile 7", StringComparison.OrdinalIgnoreCase) &&
                video.RpuElType is "MEL" or "FEL" && !profile.Contains(video.RpuElType, StringComparison.OrdinalIgnoreCase))
                profile += " " + video.RpuElType;
            labels.Add(("Dolby Vision " + profile).Trim());
        }

        double scale = Math.Clamp(image.PixelWidth / 1280.0, 1, 3) * .75;
        double badgeScale = scale * .8;
        var header = new StackPanel { Width = image.PixelWidth, Background = Brushes.Transparent };
        var heading = new Grid { Margin = new Thickness(12 * scale, 8 * scale, 12 * scale, 4 * scale) };
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var fileLabel = new TextBlock
        {
            Text = fileName, TextWrapping = TextWrapping.Wrap, Foreground = screenshotGold, FontSize = 12.75 * badgeScale,
            FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        var fileBadge = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(191, 0, 0, 0)),
            BorderBrush = screenshotGold, BorderThickness = new Thickness(badgeScale * .75),
            CornerRadius = new CornerRadius(3.75 * badgeScale),
            Padding = new Thickness(5.25 * badgeScale, 3 * badgeScale, 5.25 * badgeScale, 3 * badgeScale),
            Margin = new Thickness(0, 0, 5 * badgeScale, 0), Child = fileLabel
        };
        var leftHeader = new WrapPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 12 * scale, 0) };
        leftHeader.Children.Add(fileBadge);
        heading.Children.Add(leftHeader);
        var logo = new Viewbox { Width = image.PixelWidth * .14 * .75, Height = image.PixelWidth * .04 * .75,
            Opacity = .32, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Top,
            Child = new BrandWordmark { ShowDolbyMark = false, TitleText = "DDVT" } };

        Grid.SetColumn(logo, 1);
        heading.Children.Add(logo);
        header.Children.Add(heading);
        var marks = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2 * scale, 0, 0) };
        var fields = ScreenshotHeaderSettings.Fields;
        string activeField = "";
        var fieldMarks = new Dictionary<string, List<UIElement>>();
        var contrastMarks = new List<(FrameworkElement Element, bool PreserveLogo)>();
        void AddMark(FrameworkElement mark, bool preserveLogo = false)
        {
            mark.LayoutTransform = new ScaleTransform(badgeScale * .75, badgeScale * .75);
            var border = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(191, 0, 0, 0)),
                BorderBrush = screenshotGold, BorderThickness = new Thickness(badgeScale * .75),
                CornerRadius = new CornerRadius(3.75 * badgeScale), Padding = new Thickness(5.25 * badgeScale, 3 * badgeScale, 5.25 * badgeScale, 3 * badgeScale),
                Margin = new Thickness(0, 0, 6 * badgeScale, 0), Child = mark
            };
            marks.Children.Add(border);
            if (!fieldMarks.TryGetValue(activeField, out var items)) fieldMarks[activeField] = items = [];
            items.Add(border);
            contrastMarks.Add((border, preserveLogo));
        }
        void AddIconMark(string geometry, string value)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            content.Children.Add(new ShapePath
            {
                Data = Geometry.Parse(geometry), Stroke = screenshotGold, StrokeThickness = 1.4,
                Width = 18, Height = 15, Stretch = Stretch.Uniform,
                Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center
            });
            content.Children.Add(new TextBlock { Text = value, Foreground = screenshotGold,
                FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            AddMark(content);
        }
        activeField = "Resolution";
        if (!string.IsNullOrWhiteSpace(video.Resolution) && video.Resolution != "N/A")
        {
            var resolution = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            resolution.Children.Add(new ShapePath
            {
                Data = Geometry.Parse("M1,1 H17 V11 H1 Z M9,11 V14 M5,14 H13"),
                Stroke = screenshotGold, StrokeThickness = 1.4, Width = 18, Height = 15,
                Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center
            });
            resolution.Children.Add(new TextBlock { Text = video.Resolution, Foreground = screenshotGold,
                FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            AddMark(resolution);
        }
        activeField = "Bitrate";
        if (frameBitrate is double bitrate && bitrate > 0)
        {
            AddIconMark("M0,9 H4 L7,5 10,15 14,1 17,9 H22",
                bitrate.ToString("0.##", CultureInfo.InvariantCulture) + " Mb/s");
        }
        bool hasFps = ActiveAreaPreviewService.TryFrameRate(video.FrameRate, out double fps) && fps > 0;
        double duration = video.DurationSeconds;
        bool hasCount = long.TryParse(video.FrameCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out long total) && total > 0;
        if (duration <= 0 && hasCount && hasFps) duration = total / fps;
        static string ScreenshotTime(double seconds)
        {
            var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
            return $"{(long)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
        }
        activeField = "Time";
        if (hasFps && duration > 0)
            AddIconMark("M8,1 A7,7 0 1 1 7.99,1 Z M8,4 V8 L11,10", ScreenshotTime((frame - 1) / fps) + " / " + ScreenshotTime(duration));
        activeField = "Frame";
        if (hasCount)
            AddIconMark("M1,1 H17 V15 H1 Z M5,1 V15 M13,1 V15 M1,5 H5 M1,10 H5 M13,5 H17 M13,10 H17",
                frame.ToString(CultureInfo.InvariantCulture) + " / " + total.ToString(CultureInfo.InvariantCulture));
        activeField = "ToneMapping";
        if (ActiveAreaPreviewService.GetToneMapping(image) is string filter)
        {
            var tone = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            void AddToneLabel(string label) => tone.Children.Add(new Border
            {
                BorderBrush = screenshotGold, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2),
                Padding = new Thickness(2, 0, 2, 0), Child = new TextBlock
                { Text = label, Foreground = screenshotGold, FontSize = 9, FontWeight = FontWeights.Bold }
            });
            AddToneLabel("HDR");
            tone.Children.Add(new TextBlock { Text = "→", Foreground = screenshotGold, FontSize = 12, Margin = new Thickness(2, 0, 2, 0) });
            AddToneLabel("SDR");
            tone.Children.Add(new TextBlock { Text = T("Tone mapping: {0}", filter), Foreground = screenshotGold,
                FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            AddMark(tone);
        }
        activeField = "DynamicRange";
        foreach (string label in labels)
        {
            var mark = DynamicRangeVectorBadge.Create(label, screenshotGold, false);
            if (mark is null) continue;
            AddMark(mark, label.StartsWith("Dolby Vision", StringComparison.OrdinalIgnoreCase));
        }
        // Rebuild the row in the selected order. Empty or unavailable fields take no space.
        marks.Children.Clear();
        var orderedMarks = fields.Where(id => id != "None").Distinct()
            .Where(id => fieldMarks.ContainsKey(id)).SelectMany(id => fieldMarks[id]).ToArray();
        foreach (var mark in orderedMarks) marks.Children.Add(mark);
        contrastMarks.RemoveAll(item => !orderedMarks.Contains(item.Element));
        if (fields.All(id => id == "None"))
        {
            leftHeader.Visibility = Visibility.Collapsed;
        }
        fileBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        marks.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double available = Math.Max(1, image.PixelWidth - 36 * scale - logo.Width);
        if (fields.All(id => id == "None")) { /* Logo only. */ }
        else if (fileBadge.DesiredSize.Width + marks.DesiredSize.Width <= available)
        {
            foreach (var mark in marks.Children.Cast<UIElement>().ToArray())
            {
                marks.Children.Remove(mark);
                leftHeader.Children.Add(mark);
            }
        }
        else
        {
            fileBadge.Width = Math.Max(1, available - 5 * badgeScale);
            marks.MaxWidth = available;
            leftHeader.Children.Add(marks);
        }
        header.Measure(new Size(image.PixelWidth, double.PositiveInfinity));
        int headerHeight = Math.Max(1, (int)Math.Ceiling(header.DesiredSize.Height));
        header.Arrange(new Rect(0, 0, image.PixelWidth, headerHeight));
        header.UpdateLayout();
        int topBorder = measuredArea?.Top ?? DetectScreenshotTopLetterbox(image);
        int headerOffset = topBorder > 0 && headerHeight > topBorder
            ? Math.Min(topBorder + 5, Math.Max(0, image.PixelHeight - headerHeight)) : 0;
        ApplyScreenshotContrast(image, header, headerHeight, headerOffset, scale, contrastMarks);
        var headerBitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(image.PixelWidth, headerHeight, 96, 96, PixelFormats.Pbgra32);
        headerBitmap.Render(header);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawImage(image, new Rect(0, 0, image.PixelWidth, image.PixelHeight));
            drawing.DrawImage(headerBitmap, new Rect(0, headerOffset, image.PixelWidth, headerHeight));
        }
        var result = new System.Windows.Media.Imaging.RenderTargetBitmap(image.PixelWidth,
            image.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        return result;
    }

    private static int DetectScreenshotTopLetterbox(System.Windows.Media.Imaging.BitmapSource image)
    {
        // The comparison monitor may not have a measured Active Area. Check only a
        // continuous near-black strip at the very top of the actual screenshot.
        if (image.PixelWidth < 32 || image.PixelHeight < 32) return 0;
        try
        {
            int limit = image.PixelHeight / 4;
            var crop = new System.Windows.Media.Imaging.CroppedBitmap(image, new Int32Rect(0, 0, image.PixelWidth, limit));
            var small = new System.Windows.Media.Imaging.TransformedBitmap(crop,
                new ScaleTransform(64.0 / image.PixelWidth, 1));
            var pixels = new System.Windows.Media.Imaging.FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0);
            int stride = pixels.PixelWidth * 4;
            var data = new byte[checked(stride * pixels.PixelHeight)];
            pixels.CopyPixels(data, stride, 0);
            int row = 0;
            for (; row < pixels.PixelHeight; row++)
            {
                int dark = 0;
                for (int col = 0; col < pixels.PixelWidth; col++)
                {
                    int i = row * stride + col * 4;
                    if (Math.Max(data[i], Math.Max(data[i + 1], data[i + 2])) <= 24) dark++;
                }
                if (dark < pixels.PixelWidth * .95) break;
            }
            return row >= 5 && row < pixels.PixelHeight ? row : 0;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return 0;
        }
    }

    private static void ApplyScreenshotContrast(System.Windows.Media.Imaging.BitmapSource image, FrameworkElement header,
        int headerHeight, int headerOffset, double scale, List<(FrameworkElement Element, bool PreserveLogo)> elements)
    {
        int width = image.PixelWidth, height = Math.Min(image.PixelHeight - headerOffset, headerHeight);
        if (width <= 0 || height <= 0) return;
        var converted = new System.Windows.Media.Imaging.FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int stride = checked(width * 4);
        var pixels = new byte[checked(stride * height)];
        converted.CopyPixels(new Int32Rect(0, headerOffset, width, height), pixels, stride, 0);
        static double Linear(byte value)
        {
            double c = value / 255.0;
            return c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
        }
        foreach (var (element, preserveLogo) in elements)
        {
            Rect bounds = element.TransformToAncestor(header).TransformBounds(new Rect(element.RenderSize));
            double sum = 0; int count = 0;
            for (int y = 0; y < 5; y++) for (int x = 0; x < 20; x++)
            {
                int px = Math.Clamp((int)(bounds.Left + bounds.Width * (x + .5) / 20), 0, width - 1);
                int py = Math.Clamp((int)(bounds.Top + bounds.Height * (y + .5) / 5), 0, height - 1);
                int p = py * stride + px * 4;
                sum += .2126 * Linear(pixels[p + 2]) + .7152 * Linear(pixels[p + 1]) + .0722 * Linear(pixels[p]);
                count++;
            }
            // Badge backing is constant; outlines remain conditional on image brightness.
            if (element is Border) continue;
            if (sum / count <= .12) continue;
            if (preserveLogo)
                element.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Color.FromRgb(80, 80, 80), ShadowDepth = 0, BlurRadius = Math.Max(1, 2 * scale), Opacity = .5
                };
            else
                element.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black, ShadowDepth = 0, BlurRadius = 2 * scale, Opacity = 1
                };
        }
    }

    private static string MeasurementSourceLabel(string? source, VideoAnalysisResult? video)
    {
        string name = string.IsNullOrWhiteSpace(source) ? "N/A" : Path.GetFileName(source);
        if (video is null || !ActiveAreaPreviewService.TryFrameRate(video.FrameRate, out double fps) || fps <= 0)
            return name + " (FPS: N/A)";
        string rate = fps.ToString("0.000", CultureInfo.InvariantCulture);
        var fraction = System.Text.RegularExpressions.Regex.Match(video.FrameRate, @"\b(\d+)\s*/\s*(\d+)\b");
        string rational = fraction.Success ? fraction.Groups[1].Value + "/" + fraction.Groups[2].Value : "";
        if (rational.Length == 0)
        {
            foreach (var track in video.VideoTracks)
            {
                if (!track.Fields.TryGetValue("FrameRate_Num", out var num) ||
                    !track.Fields.TryGetValue("FrameRate_Den", out var den) ||
                    !double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ||
                    !double.TryParse(den, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ||
                    n <= 0 || d <= 0 || Math.Abs(n / d - fps) > 0.001) continue;
                rational = num + "/" + den;
                break;
            }
        }
        return name + " (FPS: " + rate + (rational.Length > 0 ? " (" + rational + ")" : "") + " FPS)";
    }
    private void SaveMeasurements()
    {
        if (!_hasSecondSource || _referenceMonitor is not { } reference) return;
        string? source = _frameSource;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = T("Text files (*.txt)") + "|*.txt",
            DefaultExt = ".txt", AddExtension = true, OverwritePrompt = true,
            FileName = (string.IsNullOrWhiteSpace(source) ? "Video" : System.IO.Path.GetFileNameWithoutExtension(source)) + "_[L5 Editor Information].txt"
        };
        dialog.InitialDirectory = OutputFolderPreference.GetInitialDirectory(source ?? "");
        if (dialog.ShowDialog(this) != true) return;
        OutputFolderPreference.RememberSelectedPath(dialog.FileName, source ?? "");
        long currentDelay = _requestedFrame - reference.CurrentFrame;
        string DelayMilliseconds(VideoAnalysisResult? video)
        {
            if (video is null || !ActiveAreaPreviewService.TryFrameRate(video.FrameRate, out double fps) || fps <= 0)
                return "N/A";
            return Math.Round(1000.0 * currentDelay / fps, MidpointRounding.AwayFromZero)
                .ToString("+0;-0;0", CultureInfo.InvariantCulture) + " ms";
        }
        var lines = new List<string>
        {
            T("Measurement points"), new string('═', 32),
            T("Monitor 1") + ": " + MeasurementSourceLabel(source, _previewVideo),
            T("Monitor 2") + ": " + MeasurementSourceLabel(reference.SourcePath, reference.Video), ""
        };
        void AddTwoColumnTable(string firstHeader, string secondHeader, IEnumerable<(string First, string Second)> values)
        {
            var entries = values.ToArray();
            int firstWidth = Math.Max(firstHeader.Length, entries.Select(v => v.First.Length).DefaultIfEmpty(0).Max());
            int secondWidth = Math.Max(secondHeader.Length, entries.Select(v => v.Second.Length).DefaultIfEmpty(0).Max());
            string Border(char left, char middle, char right) => left + new string('─', firstWidth + 2) +
                middle + new string('─', secondWidth + 2) + right;
            lines.Add(Border('┌', '┬', '┐'));
            lines.Add("│ " + firstHeader.PadRight(firstWidth) + " │ " + secondHeader.PadRight(secondWidth) + " │");
            lines.Add(Border('├', '┼', '┤'));
            foreach (var value in entries)
                lines.Add("│ " + value.First.PadLeft(firstWidth) + " │ " + value.Second.PadLeft(secondWidth) + " │");
            lines.Add(Border('└', '┴', '┘'));
        }
        if (_measurements.Count > 0)
        {
            AddTwoColumnTable(T("Monitor 1"), T("Monitor 2"), _measurements.Select(point =>
                (point.First.ToString(CultureInfo.InvariantCulture), point.Second.ToString(CultureInfo.InvariantCulture))));
            for (int i = 0; i < _measurements.Count; i++)
                if (!string.IsNullOrWhiteSpace(_measurements[i].Note))
                    lines.Add(T("Note") + " " + (i + 1).ToString(CultureInfo.InvariantCulture) + ": " +
                        _measurements[i].Note.Replace("\r", " ").Replace("\n", " ").Replace("\t", " "));
        }
        lines.Add("");
        lines.Add(T("Delay"));
        lines.Add("─────");
        AddTwoColumnTable(T("Parameter"), T("Value"), [
            (T("Frames"), currentDelay.ToString("+0;-0;0", CultureInfo.InvariantCulture)),
            (T("Monitor 1") + " (ms)", DelayMilliseconds(_previewVideo)),
            (T("Monitor 2") + " (ms)", DelayMilliseconds(reference.Video))
        ]);
        lines.Add("");
        lines.Add(T("Active Area"));
        lines.Add("──");
        if (_previewVideo.HasMultipleActiveAreas)
            lines.Add(T("⚠ IMAX-style symmetrical picture borders detected."));
        var areaReference = _previewVideo.HasMultipleActiveAreas ? ActiveArea.Zero : _video;
        if (!_area.Matches(areaReference))
            lines.Add(T("⚠ Manual Active Area differs from the reference values."));
        var areaRows = new[]
        {
            (T("Top"), _area.Top), (T("Bottom"), _area.Bottom),
            (T("Left"), _area.Left), (T("Right"), _area.Right)
        };
        int labelWidth = areaRows.Max(r => r.Item1.Length);
        int valueWidth = areaRows.Max(r => r.Item2.ToString(CultureInfo.InvariantCulture).Length);
        string l5Rule = "├" + new string('─', labelWidth + 2) + "┼" + new string('─', valueWidth + 5) + "┤";
        lines.Add("┌" + new string('─', labelWidth + 2) + "┬" + new string('─', valueWidth + 5) + "┐");
        foreach (var (label, value) in areaRows)
        {
            lines.Add("│ " + label.PadRight(labelWidth) + " │ " + value.ToString(CultureInfo.InvariantCulture).PadLeft(valueWidth) + " px │");
        }
        lines.Add("└" + new string('─', labelWidth + 2) + "┴" + new string('─', valueWidth + 5) + "┘");
        try { System.IO.File.WriteAllLines(dialog.FileName, lines, new System.Text.UTF8Encoding(true)); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        { MessageBox.Show(this, ex.Message, T("Save"), MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
    private void ConfigureDelayMode()
    {
        _delayPanel.Visibility = _hasSecondSource || _singleDelayVisible ? Visibility.Visible : Visibility.Collapsed;
        _delayBox.IsReadOnly = _hasSecondSource;
        _delayBox.Focusable = !_hasSecondSource;
        _delayBox.ToolTip = _hasSecondSource ? T("Frame delay is monitor 1 minus monitor 2.")
            : T("Use the mouse wheel to adjust the delay.");
        if (!_hasSecondSource) DisplaySingleDelay();
    }

    private void CommitSingleDelay()
    {
        if (_hasSecondSource) return;
        if (int.TryParse(_delayBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int frames))
            SetSingleDelay(frames);
        DisplaySingleDelay();
    }

    private void SetSingleDelay(long frames)
    {
        if (_hasSecondSource || frames == _singleSceneDelay) return;
        long delta = frames - _singleSceneDelay;
        _singleSceneDelay = frames;
        _frameSlider.Value = Math.Clamp(_requestedFrame + delta,
            (long)_frameSlider.Minimum, (long)_frameSlider.Maximum);
        UpdateApplyButton();
    }

    private void DisplaySingleDelay()
    {
        bool hasFps = ActiveAreaPreviewService.TryFrameRate(_previewVideo.FrameRate, out double fps);
        string ms = hasFps ? Math.Round(1000.0 * _singleSceneDelay / fps, MidpointRounding.AwayFromZero)
            .ToString("0", CultureInfo.InvariantCulture) : "N/A";
        _delayBox.Text = T("Delay (frames / ms): {0}", _singleSceneDelay.ToString(CultureInfo.InvariantCulture) + " / " + ms);
        _delayBox.Foreground = DdvtPalette.Get(_singleSceneDelay == 0 ? "SuccessText" : "WarningText");
        UpdateApplyDelayTooltip(_singleDelayVisible && _singleSceneDelay != 0);
    }

    private void UpdateApplyDelayTooltip(bool hasDelay)
    {
        if (_apply is not null)
            _apply.ToolTip = hasDelay
                ? OptionTooltips.Text("EditorApply") + Environment.NewLine + _delayBox.Text
                : OptionTooltips.Text("EditorApply");
    }

    private void RefreshDelay()
    {
        if (_referenceMonitor is null || !_hasSecondSource) return;
        long second = _referenceMonitor.CurrentFrame;
        UpdateMeasurementArrows();
        int? firstMark = null, secondMark = null;
        for (int i = 0; i < _measurements.Count; i++)
        {
            if (_measurements[i].First == _requestedFrame) firstMark = i + 1;
            if (_measurements[i].Second == second) secondMark = i + 1;
        }
        if (_pendingMeasurement is { } pending)
        {
            if (pending.Monitor == 1 && pending.Frame == _requestedFrame) firstMark = _measurements.Count + 1;
            if (pending.Monitor == 2 && pending.Frame == second) secondMark = _measurements.Count + 1;
        }
        _measurementMarker.ShowPoint(firstMark);
        _referenceMonitor.ShowMeasurement(secondMark);
        bool hasFps = ActiveAreaPreviewService.TryFrameRate(_previewVideo.FrameRate, out double fps);

        string FormatDelay(long frames)
        {
            string milliseconds = hasFps
                ? Math.Round(1000.0 * frames / fps, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture)
                : "N/A";
            return T("Delay (frames / ms): {0}", frames.ToString("+0;-0;0", CultureInfo.InvariantCulture) + " / " + milliseconds);
        }
        long currentDelay = _requestedFrame - second;
        _delayBox.Text = FormatDelay(currentDelay);
        bool offset = currentDelay != 0;

        long? commonDelay = GetCommonMeasurementDelay();
        bool matchesMeasurements = commonDelay == currentDelay;
        bool hasConflictingMeasurements = _measurements.Count > 0 && !commonDelay.HasValue;
        _delayBox.Foreground = DdvtPalette.Get(hasConflictingMeasurements || (offset && !matchesMeasurements)
            ? "WarningText" : "SuccessText");
        UpdateApplyDelayTooltip(offset);
    }
    private void CancelFramePrefetch()
    {
        _framePrefetch?.Cancel();
    }

    private void ScheduleFramePrefetch()
    {
        if (_frameClosed || _frameSource is null || !_frameSlider.IsEnabled) return;
        long center = _requestedFrame;
        foreach (long key in _frameCache.Keys.Where(k => !DDVT.Toolset.Core.Settings.ProcessingSettings.IsInL5FrameBuffer(k, center, _frameBufferCount)).ToArray())
            _frameCache.Remove(key);
        if (_frameBufferCount == 0) return;
        if (_framePrefetch is not null) return;
        var cts = new CancellationTokenSource();
        _framePrefetch = cts;
        _ = PrefetchFramesAsync((long)_frameSlider.Maximum, _frameSource, cts);
    }

    private async Task PrefetchFramesAsync(long maximum, string source, CancellationTokenSource cts)
    {
        // Reserved frames prevent both workers from rendering the same image.
        var inFlight = new HashSet<long>();
        try
        {
            async Task Worker()
            {
                while (!cts.IsCancellationRequested)
                {
                    long center = _requestedFrame;
                    long next = 0;
                    for (int distance = 1; distance <= (_frameBufferCount + 1) / 2 && next == 0; distance++)
                    {
                        foreach (long candidate in new[] { center - distance, center + distance })
                        {
                            if (candidate < 1 || candidate > maximum || !DDVT.Toolset.Core.Settings.ProcessingSettings.IsInL5FrameBuffer(candidate, center, _frameBufferCount) || _frameCache.ContainsKey(candidate) || inFlight.Contains(candidate)) continue;
                            next = candidate;
                            break;
                        }
                    }
                    if (next == 0)
                    {
                        await Task.Delay(100, cts.Token);
                        continue;
                    }
                    inFlight.Add(next);
                    try
                    {
                        var image = await RenderIndexedFrameAsync(source, next, false, cts.Token);
                        if (image is not null && !cts.IsCancellationRequested && !_frameClosed &&
                            DDVT.Toolset.Core.Settings.ProcessingSettings.IsInL5FrameBuffer(next, _requestedFrame, _frameBufferCount))
                            _frameCache[next] = image;
                        if (image is null) await Task.Delay(250, cts.Token);
                    }
                    catch (OperationCanceledException) when (cts.IsCancellationRequested) { return; }
                    catch (Exception ex) when (ex is IOException or InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
                    {
                        System.Diagnostics.Debug.WriteLine(ex);
                        await Task.Delay(250, cts.Token);
                    }
                    finally { inFlight.Remove(next); }
                }
            }
            await Task.WhenAll(Worker(), Worker());
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_framePrefetch, cts)) _framePrefetch = null;
            cts.Dispose();
        }
    }
    private void RefreshPreviewInfo(ImageSource? image)
    {
        _previewInfoLeft.Inlines.Clear();
        var color = DetectedValueBadges.Green;
        DetectedValueBadges.Add(_previewInfoLeft.Inlines, $"{_width} × {_height}", color, spacing: 5);
        string rate = L5FrameDisplay.Rate(_previewVideo.FrameRate);
        if (rate.Length > 0) DetectedValueBadges.Add(_previewInfoLeft.Inlines, rate, color, spacing: 5);
        double? seconds = image is null ? null : ActiveAreaPreviewService.GetPreviewSeconds(image);
        if (_previewVideo.DurationSeconds > 0)
        {
            static string FormatTime(double value)
            {
                var t = TimeSpan.FromSeconds(Math.Max(0, value));
                return $"{(long)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
            }
            string time = (seconds.HasValue ? FormatTime(seconds.Value) : "N/A") + "/" + FormatTime(_previewVideo.DurationSeconds);
            DetectedValueBadges.Add(_previewInfoLeft.Inlines, time, color, spacing: 5);
        }
    }
    internal void SetPreview(ImageSource image)
    {
        _surface.Image = image;
        UpdateScreenshotContrast(_screenshotButton, image);
        if (!_hasSecondSource && ActiveAreaPreviewService.GetPreviewSeconds(image) is double seconds && ActiveAreaPreviewService.TryFrameRate(_previewVideo.FrameRate, out double fps))
        {
            _syncFrame = true;
            _requestedFrame = Math.Clamp((long)Math.Floor(seconds * fps) + 1, 1, (long)_frameSlider.Maximum);
            _frameSlider.Value = _requestedFrame; L5FrameDisplay.Set(_frameInput, _requestedFrame, (long)_frameSlider.Maximum);
            _syncFrame = false;
        }
        RefreshPreviewInfo(image);
        _surface.InvalidateVisual();
        ScheduleFramePrefetch();
    }

    private static ActiveArea Clamp(ActiveArea a, int w, int h)
    {
        int l = Math.Clamp(a.Left, 0, w - 1), r = Math.Clamp(a.Right, 0, w - 1 - l);
        int t = Math.Clamp(a.Top, 0, h - 1), b = Math.Clamp(a.Bottom, 0, h - 1 - t);
        return new ActiveArea(l, t, r, b);
    }

    internal void SetArea(ActiveArea value, bool notify = false)
    {
        _area = Clamp(value, _width, _height);
        _validInput = true;
        UpdateApplyButton();
        _sync = true;
        try
        {
            int[] values = [_area.Left, _area.Top, _area.Right, _area.Bottom];
            for (int i = 0; i < 4; i++) _fields[i].Text = values[i].ToString(CultureInfo.InvariantCulture);
            _surface.Area = _area;
            _surface.InvalidateVisual();
            _error.Text = "";
        PaintFields();
        }
        finally { _sync = false; }
        if (notify) AreaChanged?.Invoke(_area);
    }

    private void AdjustField(int index, int delta)
    {
        if (delta == 0) return;
        int.TryParse(_fields[index].Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int current);
        int opposite = (index + 2) % 4;
        int.TryParse(_fields[opposite].Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int other);
        int limit = Math.Max(0, (index % 2 == 0 ? _width : _height) - 1 - Math.Max(0, other));
        _fields[index].Text = Math.Clamp((long)Math.Max(0, current) + delta, 0, limit).ToString(CultureInfo.InvariantCulture);
        _fields[index].CaretIndex = _fields[index].Text.Length;
    }

    private void PaintFields()
    {
        if (_fields is null || _fields.Any(f => f is null)) return;
        var reference = _previewVideo.HasMultipleActiveAreas ? ActiveArea.Zero : _video;
        int[] expected = [reference.Left, reference.Top, reference.Right, reference.Bottom];
        for (int i = 0; i < 4; i++)
        {
            bool valid = int.TryParse(_fields[i].Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value >= 0;
            bool match = valid && value == expected[i];
            _fields[i].Foreground = DdvtPalette.Get(!valid ? "TextMuted" : match ? "SuccessText" : "WarningText");
        }
    }

    private void ReadFields()
    {
        if (_sync || _fields is null || _fields.Any(f => f is null)) return;
        PaintFields();
        var values = _fields.Select(f => int.TryParse(f.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : -1).ToArray();
        if (values.Any(n => n < 0) || (long)values[0] + values[2] >= _width || (long)values[1] + values[3] >= _height)
        {
            _validInput = false; UpdateApplyButton();
            _error.Text = values.Any(n => n < 0) ? "" : T("⚠ Active Area offsets must leave a visible picture.");
            return;
        }
        _area = new ActiveArea(values[0], values[1], values[2], values[3]);
        _validInput = true; UpdateApplyButton();
        _surface.Area = _area;
        _surface.InvalidateVisual();
        _error.Text = "";
        AreaChanged?.Invoke(_area);
    }
}

internal sealed class L5EditSurface : FrameworkElement
{
    internal double DisplayAspect { get; init; }
    internal int VideoWidth { get; init; }
    internal int VideoHeight { get; init; }
    private ImageSource? _image;
    internal event Action? ImageChanged;
    internal ImageSource? Image
    {
        get => _image;
        set
        {
            if (ReferenceEquals(_image, value)) return;
            _image = value;
            ImageChanged?.Invoke();
            InvalidateVisual();
        }
    }
    internal static double ImageAspect(ImageSource? image, double fallback)
    {
        if (image is System.Windows.Media.Imaging.BitmapSource bitmap && bitmap.PixelHeight > 0 && bitmap.PixelWidth > 0)
            return (double)bitmap.PixelWidth / bitmap.PixelHeight;
        return image is { Width: > 0, Height: > 0 } ? image.Width / image.Height : fallback;
    }
    internal ActiveArea Video { get; init; } = ActiveArea.Zero;
    internal bool ShowVideoLabels { get; set; }
    internal ActiveArea Area { get; set; } = ActiveArea.Zero;
    internal event Action<ActiveArea>? AreaChanged;
    private enum Handle { None, Left, Top, Right, Bottom, Move }
    private Handle _handle;
    private Point _start;
    private Rect _viewport = Rect.Empty;
    private bool _selecting;
    private Point _selectionStart, _selectionEnd;
    internal event Action<bool>? ZoomChanged;
    private Rect Viewport => _viewport.IsEmpty ? new Rect(0, 0, VideoWidth, VideoHeight) : _viewport;
    private bool Zoomed => !_viewport.IsEmpty;

    internal void ResetZoom()
    {
        if (!Zoomed) return;
        _viewport = Rect.Empty;
        InvalidateVisual();
        ZoomChanged?.Invoke(false);
    }

    private Point ToVideo(Point p)
    {
        Rect v = Viewport;
        Rect image = PreviewImageRect;
        if (image.Width <= 0 || image.Height <= 0) return v.TopLeft;
        return new Point(v.X + Math.Clamp((p.X - image.X) / image.Width, 0, 1) * v.Width,
                         v.Y + Math.Clamp((p.Y - image.Y) / image.Height, 0, 1) * v.Height);
    }

    private Point ToFullSurface(Point p)
    {
        Point v = ToVideo(p);
        return new Point(v.X * ActualWidth / VideoWidth, v.Y * ActualHeight / VideoHeight);
    }

    private void SetViewport(double centerX, double centerY, double width)
    {
        double minWidth = Math.Min(VideoWidth, Math.Max(16, VideoWidth / 64.0));
        width = Math.Clamp(width, minWidth, VideoWidth);
        double height = width * VideoHeight / VideoWidth;
        if (width >= VideoWidth - 0.01) { ResetZoom(); return; }
        _viewport = new Rect(Math.Clamp(centerX - width / 2, 0, VideoWidth - width),
            Math.Clamp(centerY - height / 2, 0, VideoHeight - height), width, height);
        InvalidateVisual();
        ZoomChanged?.Invoke(true);
    }

    private void ZoomSelection()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var selection = new Rect(_selectionStart, _selectionEnd);
        if (selection.Width < 8 || selection.Height < 8) return;
        Point a = ToVideo(selection.TopLeft), b = ToVideo(selection.BottomRight);
        double width = Math.Max(b.X - a.X, (b.Y - a.Y) * VideoWidth / VideoHeight);
        SetViewport((a.X + b.X) / 2, (a.Y + b.Y) / 2, width);
    }

    private void ZoomWheel(Point p, int delta)
    {
        Rect v = Viewport;
        Point anchor = ToVideo(p);
        double width = Math.Clamp(v.Width * (delta > 0 ? 0.8 : 1.25),
            Math.Min(VideoWidth, Math.Max(16, VideoWidth / 64.0)), VideoWidth);
        double height = width * VideoHeight / VideoWidth;
        Rect image = PreviewImageRect;
        if (image.Width <= 0 || image.Height <= 0) return;
        double fx = Math.Clamp((p.X - image.X) / image.Width, 0, 1), fy = Math.Clamp((p.Y - image.Y) / image.Height, 0, 1);
        SetViewport(anchor.X + (0.5 - fx) * width, anchor.Y + (0.5 - fy) * height, width);
    }
    private ActiveArea _initial = ActiveArea.Zero;
    private static Brush Green => (SolidColorBrush)DdvtPalette.Get("AreaMatchOverlay");
    private static Pen Edge => new(DdvtPalette.Get("SuccessText"), 1.5);

    private Rect PictureRect => new(0, 0, ActualWidth, ActualHeight);
    private Rect PreviewImageRect => L5PictureFrame.Fit(PictureRect,
        DisplayAspect > 0 ? DisplayAspect : (double)VideoWidth / VideoHeight);

    private void DrawBorders(DrawingContext dc, ActiveArea a, Brush brush)
    {
        double sx = ActualWidth / VideoWidth, sy = ActualHeight / VideoHeight;
        double l = Math.Clamp(a.Left * sx, 0, ActualWidth), r = Math.Clamp(a.Right * sx, 0, ActualWidth);
        double t = Math.Clamp(a.Top * sy, 0, ActualHeight), b = Math.Clamp(a.Bottom * sy, 0, ActualHeight);
        if (t > 0) dc.DrawRectangle(brush, null, new Rect(0, 0, ActualWidth, t));
        if (b > 0) dc.DrawRectangle(brush, null, new Rect(0, ActualHeight - b, ActualWidth, b));
        if (l > 0) dc.DrawRectangle(brush, null, new Rect(0, 0, l, ActualHeight));
        if (r > 0) dc.DrawRectangle(brush, null, new Rect(ActualWidth - r, 0, r, ActualHeight));
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (VideoWidth <= 0 || VideoHeight <= 0 || ActualWidth <= 0 || ActualHeight <= 0) return;
        dc.PushClip(new RectangleGeometry(PictureRect));
        Rect imageBounds = PreviewImageRect;
        if (imageBounds.Width <= 0 || imageBounds.Height <= 0) { dc.Pop(); return; }
        Rect viewport = Viewport;
        dc.PushTransform(new MatrixTransform(new Matrix(
            VideoWidth / viewport.Width, 0, 0, VideoHeight / viewport.Height,
            -viewport.X * ActualWidth / viewport.Width, -viewport.Y * ActualHeight / viewport.Height)));
        dc.DrawRectangle(DdvtPalette.Get("LetterboxMatte"), null, PictureRect);
        if (Image is { Width: > 0, Height: > 0 } image)
        {
            // Preserve the original preview image rendering.
            dc.PushClip(new RectangleGeometry(PictureRect));
            dc.DrawImage(image, imageBounds);
            dc.Pop();
        }
        // Only the mask is mapped to the preview's fitted image rectangle.
        dc.PushClip(new RectangleGeometry(imageBounds));
        dc.PushTransform(new MatrixTransform(new Matrix(
            imageBounds.Width / ActualWidth, 0, 0, imageBounds.Height / ActualHeight,
            imageBounds.X, imageBounds.Y)));
        if (ReferenceEquals(Image, ActiveAreaPreviewService.FallbackImage)) DrawBorders(dc, Video, DdvtPalette.Get("LetterboxMatte"));
        DrawRpuBorders(dc);
        dc.Pop(); // Mask mapping.
        dc.Pop(); // Mask clip.
        dc.Pop(); // Image zoom transform.
        if (ShowVideoLabels) DrawVideoLabels(dc);
        dc.Pop();
        if (_selecting)
        {
            var selection = new Rect(_selectionStart, _selectionEnd);
            dc.DrawRectangle(DdvtPalette.Get("AreaSelectionOverlay"),
                new Pen(DdvtPalette.Get("AreaSelectionBorder"), 1.5) { DashStyle = DashStyles.Dash }, selection);
        }
    }

    private static Brush Orange => (SolidColorBrush)DdvtPalette.Get("AreaMismatchOverlay");
    private static Pen OrangeEdge => new(DdvtPalette.Get("WarningText"), 1.5);

    private void DrawRpuBorders(DrawingContext dc)
    {
        double sx = ActualWidth / VideoWidth, sy = ActualHeight / VideoHeight;
        double l = Math.Clamp(Area.Left * sx, 0, ActualWidth), r = Math.Clamp(Area.Right * sx, 0, ActualWidth);
        double t = Math.Clamp(Area.Top * sy, 0, ActualHeight), b = Math.Clamp(Area.Bottom * sy, 0, ActualHeight);
        Brush Fill(int rpu, int video) => rpu == video ? Green : Orange;
        Pen Line(int rpu, int video) => rpu == video ? Edge : OrangeEdge;
        if (t > 0) dc.DrawRectangle(Fill(Area.Top, Video.Top), null, new Rect(0, 0, ActualWidth, t));
        if (b > 0) dc.DrawRectangle(Fill(Area.Bottom, Video.Bottom), null, new Rect(0, ActualHeight - b, ActualWidth, b));
        double middle = Math.Max(0, ActualHeight - t - b);
        if (l > 0) dc.DrawRectangle(Fill(Area.Left, Video.Left), null, new Rect(0, t, l, middle));
        if (r > 0) dc.DrawRectangle(Fill(Area.Right, Video.Right), null, new Rect(ActualWidth - r, t, r, middle));
        dc.DrawLine(Line(Area.Left, Video.Left), new Point(l, t), new Point(l, ActualHeight - b));
        dc.DrawLine(Line(Area.Right, Video.Right), new Point(ActualWidth - r, t), new Point(ActualWidth - r, ActualHeight - b));
        dc.DrawLine(Line(Area.Top, Video.Top), new Point(l, t), new Point(ActualWidth - r, t));
        dc.DrawLine(Line(Area.Bottom, Video.Bottom), new Point(l, ActualHeight - b), new Point(ActualWidth - r, ActualHeight - b));
    }

    private void DrawVideoLabels(DrawingContext dc)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Label(string text, Func<double, double> x, Func<double, double> y)
        {
            var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI Semibold"), 12, DdvtPalette.Get("TextMain"), dpi);
            double left = Math.Clamp(x(formatted.Width), 0, Math.Max(0, ActualWidth - formatted.Width - 8));
            double top = Math.Clamp(y(formatted.Height), 0, Math.Max(0, ActualHeight - formatted.Height - 6));
            dc.DrawRoundedRectangle(DdvtPalette.Get("AreaLabelBackground"), null,
                new Rect(left, top, formatted.Width + 8, formatted.Height + 4), 3, 3);
            dc.DrawText(formatted, new Point(left + 4, top + 2));
        }
        Label(T("Top: {0} px", Video.Top), w => (ActualWidth - w - 8) / 2, _ => 3);
        Label(T("Bottom: {0} px", Video.Bottom), w => (ActualWidth - w - 8) / 2, h => ActualHeight - h - 7);
        Label(T("Left: {0} px", Video.Left), _ => 3, h => (ActualHeight - h - 4) / 2);
        Label(T("Right: {0} px", Video.Right), w => ActualWidth - w - 11, h => (ActualHeight - h - 4) / 2);
    }

    private Handle Hit(Point p)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return Handle.None;
        double l = Area.Left * ActualWidth / VideoWidth, r = ActualWidth - Area.Right * ActualWidth / VideoWidth;
        double t = Area.Top * ActualHeight / VideoHeight, b = ActualHeight - Area.Bottom * ActualHeight / VideoHeight;
        var edges = new[] { (Handle.Left, Math.Abs(p.X-l)), (Handle.Right, Math.Abs(p.X-r)),
            (Handle.Top, Math.Abs(p.Y-t)), (Handle.Bottom, Math.Abs(p.Y-b)) };
        var nearest = edges.OrderBy(e => e.Item2).First();
        return nearest.Item2 <= 12 / (VideoWidth / Viewport.Width) ? nearest.Item1 : p.X >= l && p.X <= r && p.Y >= t && p.Y <= b ? Handle.Move : Handle.None;
    }

    private static Cursor CursorFor(Handle h) => h switch
    {
        Handle.Left or Handle.Right => Cursors.SizeWE,
        Handle.Top or Handle.Bottom => Cursors.SizeNS,
        Handle.Move => Cursors.SizeAll,
        _ => Cursors.Arrow
    };

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (ActualWidth <= 0 || ActualHeight <= 0 || VideoWidth <= 0 || VideoHeight <= 0 || e.Delta == 0) return;
        Point p = e.GetPosition(this);
        if (p.X < 0 || p.Y < 0 || p.X > ActualWidth || p.Y > ActualHeight) return;
        if (Zoomed)
        {
            ZoomWheel(p, e.Delta);
            e.Handled = true;
            return;
        }
        p = ToFullSurface(p);
        double l = Area.Left * ActualWidth / VideoWidth;
        double r = ActualWidth - Area.Right * ActualWidth / VideoWidth;
        double t = Area.Top * ActualHeight / VideoHeight;
        double b = ActualHeight - Area.Bottom * ActualHeight / VideoHeight;
        // Allow grabbing thin or zero-width borders at the picture edge as well.
        const double hit = 5;
        var candidates = new List<(Handle Side, double Distance)>();
        if (p.Y <= t + hit) candidates.Add((Handle.Top, Math.Abs(p.Y - t)));
        if (p.Y >= b - hit) candidates.Add((Handle.Bottom, Math.Abs(p.Y - b)));
        if (p.X <= l + hit) candidates.Add((Handle.Left, Math.Abs(p.X - l)));
        if (p.X >= r - hit) candidates.Add((Handle.Right, Math.Abs(p.X - r)));
        if (candidates.Count == 0)
        {
            ZoomWheel(p, e.Delta);
            e.Handled = true;
            return;
        }
        Handle side = candidates.OrderBy(c => c.Distance).First().Side;
        int step = Math.Sign(e.Delta);
        var a = Area;
        ActiveArea next = side switch
        {
            Handle.Top => a with { Top = Math.Clamp(a.Top - step, 0, VideoHeight - a.Bottom - 1) },
            Handle.Bottom => a with { Bottom = Math.Clamp(a.Bottom + step, 0, VideoHeight - a.Top - 1) },
            Handle.Left => a with { Left = Math.Clamp(a.Left + step, 0, VideoWidth - a.Right - 1) },
            Handle.Right => a with { Right = Math.Clamp(a.Right + step, 0, VideoWidth - a.Left - 1) },
            _ => a
        };
        if (next != Area)
        {
            Area = next;
            InvalidateVisual();
            AreaChanged?.Invoke(next);
        }
        e.Handled = true;
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _start = e.GetPosition(this);
        _handle = Hit(ToFullSurface(_start));
        if ((_handle is Handle.Move or Handle.None) && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            _selecting = true;
            _selectionStart = _selectionEnd = _start;
            CaptureMouse();
            e.Handled = true;
            return;
        }
        if (_handle == Handle.None) return;
        _initial = Area;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point p = e.GetPosition(this);
        if (_selecting && IsMouseCaptured)
        {
            _selectionEnd = new Point(Math.Clamp(p.X, 0, ActualWidth), Math.Clamp(p.Y, 0, ActualHeight));
            InvalidateVisual();
            return;
        }
        if (_handle == Handle.None || !IsMouseCaptured)
        {
            var hit = Hit(ToFullSurface(p));
            Cursor = hit is Handle.Move or Handle.None ? Cursors.Cross : CursorFor(hit);
            return;
        }
        Rect image = PreviewImageRect;
        if (image.Width <= 0 || image.Height <= 0) return;
        int dx = (int)Math.Round((p.X - _start.X) * Viewport.Width / image.Width);
        int dy = (int)Math.Round((p.Y - _start.Y) * Viewport.Height / image.Height);
        var a = _initial;
        ActiveArea next = _handle switch
        {
            Handle.Left => a with { Left = Math.Clamp(a.Left + dx, 0, VideoWidth - a.Right - 1) },
            Handle.Right => a with { Right = Math.Clamp(a.Right - dx, 0, VideoWidth - a.Left - 1) },
            Handle.Top => a with { Top = Math.Clamp(a.Top + dy, 0, VideoHeight - a.Bottom - 1) },
            Handle.Bottom => a with { Bottom = Math.Clamp(a.Bottom - dy, 0, VideoHeight - a.Top - 1) },
            Handle.Move => Move(a, dx, dy),
            _ => a
        };
        Cursor = CursorFor(_handle);
        if (next != Area) { Area = next; InvalidateVisual(); AreaChanged?.Invoke(next); }
    }

    private ActiveArea Move(ActiveArea a, int dx, int dy)
    {
        dx = Math.Clamp(dx, -a.Left, a.Right);
        dy = Math.Clamp(dy, -a.Top, a.Bottom);
        return new ActiveArea(a.Left + dx, a.Top + dy, a.Right - dx, a.Bottom - dy);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_selecting)
        {
            _selecting = false;
            ZoomSelection();
            InvalidateVisual();
        }
        _handle = Handle.None;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _selecting = false;
        _handle = Handle.None;
        InvalidateVisual();
    }
}

/// <summary>Frame positions on the L5 seek bar. Labels thin out as space decreases.</summary>
internal sealed class FrameRuler(long totalFrames) : FrameworkElement
{
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double width = ActualWidth;
        if (width <= 0 || totalFrames <= 1) return;
        var pen = new Pen(DdvtPalette.Get("TextMuted"), 1);
        var foreground = DdvtPalette.Get("TextMuted");
        long count = (totalFrames - 1) / 1000;
        long tickStride = Math.Max(1, (long)Math.Ceiling(count / Math.Max(1, width / 2)));
        double requiredStride = 78.0 * totalFrames / (width * 1000);
        long labelStride = 1;
        while (labelStride < requiredStride && labelStride <= long.MaxValue / 10)
        {
            long next = labelStride * 2;
            labelStride = next;
        }
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var endText = new FormattedText(totalFrames.ToString("N0", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11, foreground, dpi);
        for (long i = tickStride; i <= count; i += tickStride)
        {
            double x = (i * 1000.0 - 1) / (totalFrames - 1) * width;
            dc.DrawLine(pen, new Point(x, 0), new Point(x, 3));
        }
        for (long i = labelStride; i <= count; i += labelStride)
        {
            double x = (i * 1000.0 - 1) / (totalFrames - 1) * width;
            dc.DrawLine(pen, new Point(x, 0), new Point(x, 6));
            var text = new FormattedText((i * 1000).ToString("N0", CultureInfo.InvariantCulture),
                CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11, foreground, dpi);
            double left = Math.Clamp(x - text.Width / 2, 0, Math.Max(0, width - text.Width));
            if (left + text.Width + 5 < width - endText.Width) dc.DrawText(text, new Point(left, 6));
        }
        dc.DrawLine(pen, new Point(width - 0.5, 0), new Point(width - 0.5, 6));
        dc.DrawText(endText, new Point(Math.Max(0, width - endText.Width), 6));
    }
}







