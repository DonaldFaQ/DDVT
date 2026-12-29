using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Media;
using Microsoft.Win32;

namespace DDVT.Toolset;

/// <summary>Optional comparison monitor. Reads container metadata only; never measures active area.</summary>
internal sealed class L5ReferenceMonitor
{
    private readonly int _frameBufferCount = DDVT.Toolset.Core.Settings.ProcessingSettings.L5FrameBufferFrames;
    internal FrameworkElement Input { get; }
    internal FrameworkElement Monitor { get; }
    internal FrameworkElement ScreenFrame { get; }
    internal FrameworkElement FileNameBar { get; }
    internal Button RpuButton { get; private set; } = null!;
    internal bool HasDolbyVision => _video?.HasDolbyVision == true;
    internal bool HasSceneCuts => L5RpuScenePanel.SupportsSceneCuts(_video);
    internal VideoAnalysisResult? Video => _video;
    internal async Task<System.Windows.Media.Imaging.BitmapSource?> RenderScreenshotFrameAsync(long frame, CancellationToken token)
    {
        if (_video is not { } video || _source is not string source || frame < 1 || frame > FrameCount) return null;
        return await RenderIndexedAsync(video, source, frame, token, true, true, nativeResolution: true)
            ?? await ActiveAreaPreviewService.RenderFrameAsync(video, source, frame, true, token, nativeResolution: true);
    }
    internal double? VideoAspect { get; private set; }
    internal void SetFrameScaleVisible(bool visible)
    {
        _rulerHost.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        _controls.RowDefinitions[1].Height = new GridLength(visible ? 20 : 0);
    }
    internal string? SourcePath => _source;
    private readonly TextBlock _fileName = new();
    internal void SetFileName(string name) { _fileName.Text = name; _fileName.ToolTip = name; }
    internal FrameworkElement LockControl => _lockToggle;
    internal FrameworkElement LockGlyph { get; private set; } = null!;
    internal Func<CancellationToken, Task<long>>? GetPrimaryFrameAsync { get; set; }
    internal event Action<bool>? VisibilityChanged;
    internal event Action<long>? FrameMoved;
    internal event Action? MeasurementRequested;
    internal event Action? RemoveMeasurementRequested;
    internal event Action<bool>? IndexedBusyChanged;
    internal event Action<double?>? IndexProgressChanged;
    internal event Action<bool>? FallbackBusyChanged;
    internal void ConfigureHybridSource(string path)
    {
        if (Input is not Grid input) return;
        input.Children.Clear();
        var button = new Button { Width = 40, Height = 40,
            ToolTip = T("Show metadata source on monitor 2"),
            HorizontalAlignment = HorizontalAlignment.Left };
        button.SetResourceReference(FrameworkElement.StyleProperty, "DdvtIconButton");
        button.Content = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M2,4 H10 V15 H2 Z M14,4 H22 V15 H14 Z M6,15 V19 M3,19 H9 M18,15 V19 M15,19 H21 M8,9 H16 M13,6 L16,9 13,12"),
            Stroke = DdvtPalette.Get("TextMain"), StrokeThickness = 1.8,
            Width = 22, Height = 22, Stretch = Stretch.Uniform
        };
        button.Click += async (_, _) => { _path.Text = path; await LoadAsync(path); };
        input.Children.Add(button);
        input.Margin = new Thickness(0, 0, 0, 10);
    }
    private readonly L5MeasurementMarker _measurementMarker = new();
    private readonly L5IndexedPreview _indexedPreview = new();
    private readonly L5IndexedPreview _nativeScreenshotPreview = new();
    private readonly L5ScreenshotWarmup _screenshotWarmup = new();
    private readonly Button _screenshotButton;
    private readonly L5SceneCutTextButton _sceneCutTextButton;
    internal Func<string, bool, (L5IndexedPreview Decoder, VideoAnalysisResult Video)?>? SharedDecoder { get; set; }

    private async Task<System.Windows.Media.Imaging.BitmapSource?> RenderIndexedAsync(
        VideoAnalysisResult video, string source, long frame, CancellationToken token,
        bool reportProgress, bool fullQuality, bool nativeResolution = false)
    {
        if (SharedDecoder?.Invoke(source, nativeResolution) is not { } shared)
            return await (nativeResolution ? _nativeScreenshotPreview : _indexedPreview).RenderAsync(video, source, frame, token, reportProgress, fullQuality, nativeResolution);
        void Busy(bool busy) { if (reportProgress) IndexedBusyChanged?.Invoke(busy); }
        void Progress(double? value) => IndexProgressChanged?.Invoke(value);
        shared.Decoder.IndexProgressChanged += Progress;
        try
        {
            Busy(true);
            return await shared.Decoder.RenderAsync(shared.Video, source, frame, token, reportProgress, fullQuality, nativeResolution);
        }
        finally
        {
            shared.Decoder.IndexProgressChanged -= Progress;
            Busy(false);
        }
    }
    private readonly CancellationTokenSource _screenshotLifetime = new();
    private readonly L5MeasurementFlash _measurementFlash = new();
    internal void FlashMeasurement() => _measurementFlash.Pulse();
    internal void ShowMeasurement(int? number) => _measurementMarker.ShowPoint(number);
    internal bool IsLocked { get; private set; } = true;
    internal event Action<bool>? LockChanged;
    internal long CurrentFrame => (long)_slider.Value;
    internal long FrameCount => (long)_slider.Maximum;
    private long _previousFrame = 1;
    private readonly TextBox _path = new();
    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly L5PictureFrame _pictureFrame = new();
    private readonly TextBlock _info = new(), _format = new();
    private readonly Slider _slider = new();
    private readonly TextBox _frame = new();
    private readonly Grid _controls = new();
    private readonly VideoAnalysisResult _template;
    private VideoAnalysisResult? _video;
    private string? _source;
    private CancellationTokenSource? _load, _render, _prefetch;
    private readonly Dictionary<long, System.Windows.Media.Imaging.BitmapSource> _frames = new();
    private bool _sync;
    private readonly System.Windows.Controls.Primitives.ToggleButton _lockToggle;
    private readonly System.Windows.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly System.Windows.Threading.DispatcherTimer _idleTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    internal L5ReferenceMonitor(VideoAnalysisResult template)
    {
        _template = template;
        FileNameBar = L5EditorWindow.CreateFileNameBar(_fileName);
        var input = new Grid { Margin = new Thickness(0, 0, 0, 10), AllowDrop = true };
        input.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        input.ColumnDefinitions.Add(new ColumnDefinition());
        var browse = new Button { Width = 40, Height = 40, Margin = new Thickness(0, 0, 10, 0),
            ToolTip = T("Source video files") };
        browse.SetResourceReference(FrameworkElement.StyleProperty, "DdvtIconButton");
        browse.Content = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M2,6 H9 L12,9 H22 V20 H2 Z M2,6 V4 H9 L12,7 H20 V9"),
            Stroke = DdvtPalette.Get("TextMain"), StrokeThickness = 1.8, Width = 20, Height = 20, Stretch = Stretch.Uniform
        };
        _path.Height = 40;
        _path.VerticalContentAlignment = VerticalAlignment.Center;
        _path.SetResourceReference(FrameworkElement.StyleProperty, "DdvtNumericInput");
        _path.Padding = new Thickness(10, 0, 10, 0);
        var field = new Grid();
        field.Children.Add(_path);
        var hint = new TextBlock { Text = T("Select or drop a second source…"), IsHitTestVisible = false,
            Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        hint.SetResourceReference(FrameworkElement.StyleProperty, "DdvtPlaceholderTextBase");
        field.Children.Add(hint);
        _path.TextChanged += (_, _) => hint.Visibility = string.IsNullOrEmpty(_path.Text) ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumn(field, 1); input.Children.Add(browse); input.Children.Add(field);
        Input = input;
        browse.Click += async (_, _) =>
        {
            var dialog = new OpenFileDialog { Filter = T("Source video files") + "|*.mkv;*.mp4;*.m2ts;*.hevc;*.h265;*.h264;*.264;*.265", CheckFileExists = true };
            if (dialog.ShowDialog(Window.GetWindow(input)) == true) { _path.Text = dialog.FileName; await LoadAsync(dialog.FileName); }
        };
        _path.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await LoadAsync(_path.Text.Trim()); } };
        _path.LostKeyboardFocus += async (_, _) => { if (!string.Equals(_source ?? "", _path.Text.Trim(), StringComparison.OrdinalIgnoreCase)) await LoadAsync(_path.Text.Trim()); };
        input.PreviewDragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        input.Drop += async (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length == 1)
            { _path.Text = files[0]; await LoadAsync(files[0]); }
            e.Handled = true;
        };

        var bezel = new Grid();
        bezel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        bezel.RowDefinitions.Add(new RowDefinition());
        bezel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var badges = L5MonitorBadgeBar.Create(_info, _format);
        var badgeFrame = new Border
        {
            BorderBrush = DdvtPalette.Get("PaletteInputBorderDefault"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Child = badges
        };
        bezel.Children.Add(badgeFrame);
        var imageLayer = new Grid();
        _pictureFrame.Child = _image;
        imageLayer.Children.Add(_pictureFrame);
        var croppedMargins = new L5CroppedAreaOverlay();
        croppedMargins.SetBinding(L5CroppedAreaOverlay.VideoAspectProperty, new System.Windows.Data.Binding(nameof(L5PictureFrame.Aspect)) { Source = _pictureFrame });
        croppedMargins.SetBinding(L5CroppedAreaOverlay.ImageSourceProperty,
            new System.Windows.Data.Binding(nameof(Image.Source)) { Source = _image });
        imageLayer.Children.Add(croppedMargins);
        var screen = new Border { Background = DdvtPalette.Get("LetterboxMatte"),
            Child = new L5PictureFrame { Aspect = L5PictureFrame.ScreenAspect, Child = imageLayer },
            ClipToBounds = true, Cursor = Cursors.Cross };
        Point? measurementClick = null;
        screen.PreviewMouseLeftButtonDown += (_, e) => measurementClick = e.GetPosition(screen);
        screen.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (measurementClick is { } start &&
                (e.GetPosition(screen) - start).Length < SystemParameters.MinimumHorizontalDragDistance)
                MeasurementRequested?.Invoke();
            measurementClick = null;
        };
        Grid.SetRow(screen, 1); bezel.Children.Add(screen);
        Grid.SetRow(_measurementFlash, 1); bezel.Children.Add(_measurementFlash);
        var referenceHint = L5MeasurementHover.Create(screen, () => true);
        Grid.SetRow(referenceHint, 1); bezel.Children.Add(referenceHint);
        _indexedPreview.BusyChanged += busy => IndexedBusyChanged?.Invoke(busy);
        _indexedPreview.IndexProgressChanged += value => IndexProgressChanged?.Invoke(value);
        _nativeScreenshotPreview.BusyChanged += busy => IndexedBusyChanged?.Invoke(busy);
        _nativeScreenshotPreview.IndexProgressChanged += value => IndexProgressChanged?.Invoke(value);
        Grid.SetRow(_measurementMarker, 1); bezel.Children.Add(_measurementMarker);
        var screenshotButton = _screenshotButton = L5EditorWindow.CreateScreenshotButton();
        screenshotButton.Tag = this;
        Grid.SetRow(screenshotButton, 1);
        System.Windows.Controls.Panel.SetZIndex(screenshotButton, 10);
        bezel.Children.Add(screenshotButton);
        _sceneCutTextButton = new L5SceneCutTextButton(frames =>
        {
            if (Window.GetWindow(bezel) is L5EditorWindow owner) owner.SetTextSceneCuts(frames, 2);
        });
        Grid.SetRow(_sceneCutTextButton, 1);
        System.Windows.Controls.Panel.SetZIndex(_sceneCutTextButton, 10);
        bezel.Children.Add(_sceneCutTextButton);
        var rpuButton = L5EditorWindow.CreateRpuSceneButton();
        RpuButton = rpuButton;
        rpuButton.Click += async (_, _) =>
        {
            if (_video is not { } video || _source is not string source || Window.GetWindow(bezel) is not L5EditorWindow owner) return;
            await owner.OpenRpuScenesAsync(rpuButton, source, video, frame =>
            {
                if (_source == source && _video is not null)
                    owner.NavigateSceneCut(frame, 2);
            });
        };
        screenshotButton.Click += async (_, _) =>
        {
            if (_video is not { } video || _source is not string source || Window.GetWindow(bezel) is not Window owner) return;
            if (owner is L5EditorWindow editor && editor.ComparisonEnabled)
            {
                await editor.SaveComparisonAsync(screenshotButton);
                return;
            }
            long frame = CurrentFrame;
            var token = _screenshotLifetime.Token;
            await L5EditorWindow.SaveScreenshotAsync(owner, screenshotButton, source, frame, video, async () =>
                await RenderIndexedAsync(video, source, frame, token, true, true, nativeResolution: true)
                ?? await ActiveAreaPreviewService.RenderFrameAsync(video, source, frame, true, token, nativeResolution: true), token);
        };
        _controls.ColumnDefinitions.Add(new ColumnDefinition()); _controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _controls.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
        _controls.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
        _slider.Minimum = 1; _slider.Maximum = 1; _slider.IsSnapToTickEnabled = true; _slider.TickFrequency = 1;
        _frame.ToolTip = T("Enter the frame number and press Enter."); _slider.ToolTip = T("Drag the slider to select a frame."); _frame.Width = 90; _frame.Height = 28; _frame.Margin = new Thickness(10, 0, 0, 0);
        _frame.VerticalAlignment = VerticalAlignment.Center;
        _frame.SetResourceReference(FrameworkElement.StyleProperty, "DdvtNumericInput");
        _frame.FontSize = 14;
        Grid.SetColumn(_frame, 1); Grid.SetRowSpan(_frame, 2);
        _controls.Children.Add(_slider); _controls.Children.Add(_frame);
        var ruler = new FrameRuler(1) { Margin = new Thickness(8, 0, 8, 0), IsHitTestVisible = false };
        _ruler = ruler;
        _rulerHost = new L5FrameStepRuler(ruler, direction =>
        {
            _slider.Value = Math.Clamp(CurrentFrame + direction, (long)_slider.Minimum, (long)_slider.Maximum);
        }, 2);
        Grid.SetRow(_rulerHost, 1); _controls.Children.Add(_rulerHost);
        Grid.SetRow(_controls, 2); bezel.Children.Add(_controls);
        var bezelBrush = new LinearGradientBrush(new GradientStopCollection
        {
            new(Color.FromRgb(72, 83, 91), 0), new(Color.FromRgb(29, 38, 45), 0.12),
            new(Color.FromRgb(16, 23, 29), 0.82), new(Color.FromRgb(44, 55, 63), 1)
        }, new Point(0, 0), new Point(0, 1));
        var border = new Border { Child = bezel, Padding = new Thickness(10, 0, 10, 8),
            BorderBrush = DdvtPalette.Get("TextMuted"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Background = bezelBrush };
        var enclosure = new Grid();
        ScreenFrame = enclosure;
        enclosure.Children.Add(border);
        var screenTrim = new Border
        {
            BorderBrush = DdvtPalette.Get("ThemeBrush_087C96"), BorderThickness = new Thickness(1),
            IsHitTestVisible = false, Margin = new Thickness(9, 38, 9, 62), CornerRadius = new CornerRadius(3)
        };
        enclosure.Children.Add(screenTrim);
        var led = new System.Windows.Shapes.Ellipse
        {
            Width = 4, Height = 4, Fill = DdvtPalette.Get("ThemeBrush_087C96"),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 14, 6), IsHitTestVisible = false
        };
        enclosure.Children.Add(led);
        var host = new Grid();
        host.RowDefinitions.Add(new RowDefinition()); host.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var stand = new System.Windows.Shapes.Path { Data = Geometry.Parse("M70,0 H110 L116,17 Q145,18 166,23 Q168,26 160,26 H20 Q12,26 14,23 Q35,18 64,17 Z"),
            Fill = bezelBrush, Stroke = DdvtPalette.Get("TextMuted"), Stretch = Stretch.Fill,
            Width = 180, Height = 26, HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetRow(stand, 1); host.Children.Add(stand); host.Children.Add(enclosure);
        _controls.Height = 52;
        L5MonitorChrome.Attach(enclosure, border, screenTrim, led, stand,
            host.RowDefinitions[1], _controls, screenshotButton, referenceHint, _measurementMarker);
        var lockPresenter = new FrameworkElementFactory(typeof(ContentPresenter));
        lockPresenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        lockPresenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Top);
        lockPresenter.SetValue(FrameworkElement.MarginProperty, new Thickness(0));
        var lockHitArea = new FrameworkElementFactory(typeof(Border));
        lockHitArea.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        lockHitArea.AppendChild(lockPresenter);
        var lockShape = new System.Windows.Shapes.Path
        {
            StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            Data = Geometry.Parse("M 6,10 H 18 V 21 H 6 Z M 12,14 V 17")
        };
        var shackleRotation = new RotateTransform(0, 8, 10);
        var shackle = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 8,10 V 7 A 4,4 0 0 1 16,7 V 10"),
            StrokeThickness = 1.8, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, RenderTransform = shackleRotation
        };
        var lockCanvas = new Canvas { Width = 24, Height = 24 };
        LockGlyph = lockCanvas;
        lockCanvas.Children.Add(shackle);
        lockCanvas.Children.Add(lockShape);
        var lockToggle = _lockToggle = new System.Windows.Controls.Primitives.ToggleButton
        {
            Template = new ControlTemplate(typeof(System.Windows.Controls.Primitives.ToggleButton)) { VisualTree = lockHitArea },
            Content = new Viewbox { Width = 64, Height = 64, Child = lockCanvas },
            Width = 120, Height = 68, Cursor = Cursors.Hand, IsChecked = true
        };
        void AnimateShackle(bool open)
        {
            var animation = new System.Windows.Media.Animation.DoubleAnimation
            {
                To = open ? -35 : 0, Duration = TimeSpan.FromMilliseconds(350),
                EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut }
            };
            shackleRotation.BeginAnimation(RotateTransform.AngleProperty, animation);
        }
        void UpdateLockIcon(bool locked)
        {
            string color = locked ? "SuccessText" : "HybridSkippedText";
            lockShape.SetResourceReference(System.Windows.Shapes.Path.StrokeProperty, color);
            shackle.SetResourceReference(System.Windows.Shapes.Path.StrokeProperty, color);
            AnimateShackle(!locked);
            lockToggle.ToolTip = locked ? T("Unlock frame navigation") : T("Lock frame navigation");
        }
        UpdateLockIcon(true);
        lockToggle.MouseEnter += (_, _) => AnimateShackle(IsLocked);
        lockToggle.MouseLeave += (_, _) => AnimateShackle(!IsLocked);
        lockToggle.Checked += (_, _) => { IsLocked = true; UpdateLockIcon(true); LockChanged?.Invoke(true); };
        lockToggle.Unchecked += (_, _) => { IsLocked = false; UpdateLockIcon(false); LockChanged?.Invoke(false); };
        host.AllowDrop = true;
        host.PreviewDragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        host.Drop += async (_, e) =>
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length == 1)
            { _path.Text = files[0]; await LoadAsync(files[0]); }
            e.Handled = true;
        };
        var menu = new ContextMenu();
        var mark = new MenuItem { Header = T("Set measurement point") };
        var undo = new MenuItem { Header = T("Remove last measurement point") };
        mark.Click += (_, _) => MeasurementRequested?.Invoke();
        undo.Click += (_, _) => RemoveMeasurementRequested?.Invoke();
        menu.Items.Add(mark);
        menu.Items.Add(undo);
        var remove = new MenuItem { Header = T("Remove second source") };
        remove.Click += (_, _) => { _load?.Cancel(); _render?.Cancel(); _timer.Stop(); _path.Clear(); Clear(); };
        menu.Items.Add(remove);
        host.ContextMenu = menu;
        Monitor = host; Monitor.Visibility = Visibility.Collapsed;
        _slider.ValueChanged += (_, _) =>
        {
            long current = (long)_slider.Value;
            long delta = current - _previousFrame;
            _previousFrame = current;
            if (_sync) return;
            L5FrameDisplay.Set(_frame, current, FrameCount);
            QueueRender();
            if (delta != 0) FrameMoved?.Invoke(delta);
        };
        L5FrameDisplay.Attach(_frame, () => (long)_slider.Value, () => FrameCount, CommitFrame);
        _frame.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitFrame(); e.Handled = true; } };
        var jumpButton = L5EditorWindow.CreateFrameJumpButton();
        Grid.SetColumn(jumpButton, 2); Grid.SetRowSpan(jumpButton, 2);
        jumpButton.ToolTip = T("Go to frame of monitor 1");
        if (jumpButton.Content is FrameworkElement arrow) { arrow.RenderTransformOrigin = new Point(0.5, 0.5); arrow.RenderTransform = new RotateTransform(180); }
        void UpdateJumpButton() => jumpButton.IsEnabled = _video is not null && !IsLocked;
        UpdateJumpButton();
        VisibilityChanged += _ => UpdateJumpButton();
        _slider.IsEnabledChanged += (_, _) => UpdateJumpButton();
        LockChanged += _ => UpdateJumpButton();
        jumpButton.Click += async (_, _) =>
        {
            if (IsLocked || _video is null || GetPrimaryFrameAsync is not { } getFrame) return;
            var source = _source;
            try
            {
                long frame = await getFrame(CancellationToken.None);
                if (!IsLocked && _source == source && _video is not null) SetFrame(frame);
            }
            catch (OperationCanceledException) { }
        };
        _controls.Children.Add(jumpButton);
        _controls.Background = Brushes.Transparent;
        _controls.PreviewMouseWheel += (_, e) =>
        {
            if (_frame.IsMouseOver || !_slider.IsEnabled) return;
            _slider.Value = Math.Clamp(_slider.Value + Math.Sign(e.Delta), _slider.Minimum, _slider.Maximum); e.Handled = true;
        };
        _timer.Tick += (_, _) => { _timer.Stop(); _ = RenderAsync(false); };
        _idleTimer.Tick += (_, _) => { _idleTimer.Stop(); _timer.Stop(); _ = RenderAsync(true); };
    }
    private FrameRuler _ruler;
    private readonly L5FrameStepRuler _rulerHost;
    internal void ShiftFrames(long delta)
    {
        if (IsLocked) SetFrame(CurrentFrame + delta);
    }
    internal void SetFrame(long frame)
    {
        if (_video is null) return;
        _screenshotWarmup.Cancel();
        _sync = true;
        _slider.Value = Math.Clamp(frame, 1, _slider.Maximum);
        _previousFrame = (long)_slider.Value;
        L5FrameDisplay.Set(_frame, _previousFrame, FrameCount);
        _sync = false;
        QueueRender();
    }
    private void CommitFrame()
    {
        if (long.TryParse(_frame.Text, out long frame)) _slider.Value = Math.Clamp(frame, 1, _slider.Maximum);
        L5FrameDisplay.Set(_frame, (long)_slider.Value, FrameCount);
    }
    private void QueueRender()
    {
        _render?.Cancel(); _prefetch?.Cancel(); _timer.Stop(); _timer.Start();
        _idleTimer.Stop(); _idleTimer.Start();
    }
    internal async Task OpenForComparisonAsync(string path)
    {
        _path.Text = path;
        await LoadAsync(path);
    }

    private async Task LoadAsync(string path)
    {
        _load?.Cancel(); _render?.Cancel(); _timer.Stop();
        if (string.IsNullOrWhiteSpace(path)) { Clear(); return; }
        if (_source == path && _video is not null) return;
        _sceneCutTextButton.Reset();
        var cts = new CancellationTokenSource(); _load = cts;
        try
        {
            if (!File.Exists(path)) throw new IOException();
            using var media = await MediaInfoSession.OpenAsync(path, cts.Token);
            var result = await media.QueryAsync(["--Full", "--Output=JSON", path], cts.Token);
            using var json = JsonDocument.Parse(result.StandardOutput.TrimStart('\uFEFF', '\u200B', ' ', '\r', '\n'));
            var track = json.RootElement.GetProperty("media").GetProperty("track").EnumerateArray()
                .First(t => t.TryGetProperty("@type", out var type) && type.ToString() == "Video");
            string F(string key) => track.TryGetProperty(key, out var v) ? v.ToString() : "";
            if (!int.TryParse(F("Width"), out int width) || !int.TryParse(F("Height"), out int height) || width < 1 || height < 1) throw new IOException();
            string rate = F("FrameRate");
            double.TryParse(rate, NumberStyles.Float, CultureInfo.InvariantCulture, out double fps);
            double.TryParse(F("Duration"), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds);
            long.TryParse(F("FrameCount"), out long frames);
            if (frames <= 0 && fps > 0 && seconds > 0) frames = (long)Math.Round(fps * seconds);
            string hdr = F("HDR_Format_String") + " " + F("HDR_Format");
            string format = hdr.Contains("Dolby Vision", StringComparison.OrdinalIgnoreCase) ? "Dolby Vision" : "";
            if (hdr.Contains("HDR10+", StringComparison.OrdinalIgnoreCase) || hdr.Contains("HDR10Plus", StringComparison.OrdinalIgnoreCase)) format += " HDR10+";
            else if (hdr.Contains("HDR10", StringComparison.OrdinalIgnoreCase)) format += " HDR10";
            else if (F("transfer_characteristics").Contains("PQ", StringComparison.OrdinalIgnoreCase) || F("TransferCharacteristics").Contains("PQ", StringComparison.OrdinalIgnoreCase)) format += " PQ";
            else if (F("TransferCharacteristics").Contains("HLG", StringComparison.OrdinalIgnoreCase)) format += " HLG";
            else if (format.Length == 0) format = "SDR";
            var fields = track.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            var profile = Regex.Match(F("HDR_Format_Profile"), @"dv(?:he|h1)\.(\d+)", RegexOptions.IgnoreCase);
            string dv = profile.Success ? int.Parse(profile.Groups[1].Value).ToString(CultureInfo.InvariantCulture) : "";
            var video = _template with { FileName = Path.GetFileName(path), Container = Path.GetExtension(path),
                Resolution = $"{width} × {height}", Codec = F("Format"), FrameRate = rate,
                FrameCount = frames.ToString(CultureInfo.InvariantCulture), DurationSeconds = seconds,
                DetectedFormat = format.Trim(), HdrFormat = hdr, DolbyVisionProfile = dv.Length > 0 ? "Profile " + dv : "",
                RpuProfile = dv, VideoTracks = [new MediaTrackInfo(fields, format)], StreamLayout = null,
                DetectedAreaValues = null, RpuActiveAreaValues = null,
                IsEnhancementLayer = false };
            video = video with { SelectedVideoStreamIndex = null };
            cts.Token.ThrowIfCancellationRequested();
            long initialFrame = GetPrimaryFrameAsync is { } getFrame ? await getFrame(cts.Token) : 1;
            cts.Token.ThrowIfCancellationRequested();
            _source = path; _video = video; VideoAspect = L5DisplayAspect.Get(video, width, height); _pictureFrame.Aspect = VideoAspect.Value;
            _sync = true; _slider.Maximum = Math.Max(1, frames);
            _slider.Value = Math.Clamp(initialFrame, 1, (long)_slider.Maximum);
            _previousFrame = (long)_slider.Value; L5FrameDisplay.Set(_frame, _previousFrame, FrameCount); _sync = false;
            _slider.IsEnabled = frames > 1 && fps > 0;
            var ruler = new FrameRuler(frames) { Margin = new Thickness(8, 0, 8, 0), IsHitTestVisible = false };
            _rulerHost.ReplaceRuler(ruler);
            _ruler = ruler;
            _format.Inlines.Clear();
            if (format.Contains("HDR10+")) DetectedValueBadges.Add(_format.Inlines, DemuxPanel.Hdr10PlusBadgeText(format), DetectedValueBadges.Green, spacing: 5);
            else if (format.Contains("HDR10")) DetectedValueBadges.Add(_format.Inlines, "HDR10", DetectedValueBadges.Green, spacing: 5);
            else if (format.Contains("HLG")) DetectedValueBadges.Add(_format.Inlines, "HLG", DetectedValueBadges.Green, spacing: 5);
            else if (ActiveAreaPreviewService.IsDolbyVisionProfile5(video)) DetectedValueBadges.Add(_format.Inlines, "IPT-PQ-C2", DetectedValueBadges.Green, spacing: 5);
            else if (format.Contains("PQ")) DetectedValueBadges.Add(_format.Inlines, "PQ", DetectedValueBadges.Green, spacing: 5);
            else if (format == "SDR") DetectedValueBadges.Add(_format.Inlines, "SDR", DetectedValueBadges.Green, spacing: 5);
            if (video.HasDolbyVision) DetectedValueBadges.Add(_format.Inlines, "Dolby Vision" + (dv.Length > 0 ? " Profile " + dv : ""), DetectedValueBadges.Green, spacing: 5);
            Input.Visibility = Visibility.Collapsed;
            Monitor.Visibility = Visibility.Visible; VisibilityChanged?.Invoke(true);
            cts.Token.ThrowIfCancellationRequested();
            await RenderAsync();
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        {
            if (!cts.IsCancellationRequested)
            {
                Clear();
                MessageBox.Show(Window.GetWindow(Input), T("The source video could not be analyzed. Check that the file is a supported video."), T("L5 Editor"), MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally { if (ReferenceEquals(_load, cts)) _load = null; cts.Dispose(); }
    }
    private async Task RenderAsync(bool fullQuality = true)
    {
        if (_video is null || _source is null) return;
        _render?.Cancel(); var cts = new CancellationTokenSource(); _render = cts;
        var video = _video; string path = _source; long frame = (long)_slider.Value;
        if (fullQuality) FallbackBusyChanged?.Invoke(true);
        try
        {
            _prefetch?.Cancel();
            var cached = fullQuality ? null : _frames.GetValueOrDefault(frame);
            async Task<System.Windows.Media.Imaging.BitmapSource?> Fallback(CancellationToken token)
            {
                return await ActiveAreaPreviewService.RenderFrameAsync(video, path, frame, fullQuality, token);
            }
            var image = cached ?? await L5IndexedPreview.RenderWithFallbackAsync(
                t => RenderIndexedAsync(video, path, frame, t, fullQuality, fullQuality), Fallback, cts.Token, ready =>
                {
                    if (_source != path || (long)_slider.Value != frame) return;
                    _image.Source = ready;
                    L5EditorWindow.UpdateScreenshotContrast(_screenshotButton, ready);
                });
            if (image is null || cts.IsCancellationRequested || _source != path || frame != (long)_slider.Value) return;
            _image.Source = image; L5EditorWindow.UpdateScreenshotContrast(_screenshotButton, image); _info.Inlines.Clear();
            DetectedValueBadges.Add(_info.Inlines, video.Resolution, DetectedValueBadges.Green, spacing: 5);
            string rate = L5FrameDisplay.Rate(video.FrameRate);
            if (rate.Length > 0) DetectedValueBadges.Add(_info.Inlines, rate, DetectedValueBadges.Green, spacing: 5);
            if (ActiveAreaPreviewService.GetPreviewSeconds(image) is double seconds && video.DurationSeconds > 0)
            {
                static string Time(double s) { var t = TimeSpan.FromSeconds(Math.Max(0, s)); return $"{(long)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}"; }
                DetectedValueBadges.Add(_info.Inlines, Time(seconds) + "/" + Time(video.DurationSeconds), DetectedValueBadges.Green, spacing: 5);
            }

            if (!fullQuality && image is System.Windows.Media.Imaging.BitmapSource bitmap) _frames[frame] = bitmap;
            if (fullQuality)
                _screenshotWarmup.Schedule(async token =>
                    await RenderIndexedAsync(video, path, frame, token, false, true, true)
                    ?? await ActiveAreaPreviewService.RenderFrameAsync(video, path, frame, true, token, true));
            StartPrefetch(video, path, frame);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { System.Diagnostics.Debug.WriteLine(ex); }
        finally { if (fullQuality) FallbackBusyChanged?.Invoke(false); if (ReferenceEquals(_render, cts)) _render = null; cts.Dispose(); }
    }
    private void StartPrefetch(VideoAnalysisResult video, string path, long center)
    {
        _prefetch?.Cancel();
        foreach (long key in _frames.Keys.Where(k => !DDVT.Toolset.Core.Settings.ProcessingSettings.IsInL5FrameBuffer(k, center, _frameBufferCount)).ToArray()) _frames.Remove(key);
        if (_frameBufferCount == 0) return;
        var cancellation = new CancellationTokenSource();
        _prefetch = cancellation;
        _ = FillAsync();
        async Task FillAsync()
        {
            try
            {
                for (int distance = 1; distance <= (_frameBufferCount + 1) / 2; distance++)
                {
                    foreach (long next in new[] { center - distance, center + distance })
                    {
                        cancellation.Token.ThrowIfCancellationRequested();
                        if (next < 1 || next > FrameCount || !DDVT.Toolset.Core.Settings.ProcessingSettings.IsInL5FrameBuffer(next, center, _frameBufferCount) || _frames.ContainsKey(next)) continue;
                        var image = await RenderIndexedAsync(video, path, next, cancellation.Token, false, false);
                        if (image is null) return;
                        if (!cancellation.IsCancellationRequested && _source == path && DDVT.Toolset.Core.Settings.ProcessingSettings.IsInL5FrameBuffer(next, CurrentFrame, _frameBufferCount))
                            _frames[next] = image;
                    }
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            finally { if (ReferenceEquals(_prefetch, cancellation)) _prefetch = null; cancellation.Dispose(); }
        }
    }

    private void Clear()
    {
        _sceneCutTextButton.Reset();
        _timer.Stop(); _idleTimer.Stop(); _prefetch?.Cancel(); _frames.Clear();
        _indexedPreview.Reset();
        _nativeScreenshotPreview.Reset();
        _source = null; _video = null; VideoAspect = null; _pictureFrame.Aspect = 0; _image.Source = null; _slider.IsEnabled = false; _lockToggle.IsChecked = true;
        Input.Visibility = Visibility.Visible;
        Monitor.Visibility = Visibility.Collapsed; VisibilityChanged?.Invoke(false);
    }
    internal void Close() { _screenshotWarmup.Cancel(); _screenshotLifetime.Cancel(); _screenshotLifetime.Dispose(); _load?.Cancel(); _render?.Cancel(); _prefetch?.Cancel(); _frames.Clear(); _timer.Stop(); _idleTimer.Stop(); _nativeScreenshotPreview.Dispose(); _indexedPreview.Dispose(); }
}

internal sealed class L5MeasurementMarker : Border
{
    private readonly TextBlock _label = new();
    internal L5MeasurementMarker()
    {
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Margin = new Thickness(10);
        Padding = new Thickness(8, 3, 8, 3);
        CornerRadius = new CornerRadius(8);
        BorderThickness = new Thickness(1);
        BorderBrush = DdvtPalette.Get("SuccessText");
        Background = DdvtPalette.Get("Bg");
        IsHitTestVisible = false;
        _label.Foreground = DdvtPalette.Get("SuccessText");
        _label.FontWeight = FontWeights.SemiBold;
        Child = _label;
        Visibility = Visibility.Collapsed;
    }

    internal void ShowPoint(int? number)
    {
        _label.Text = number.HasValue ? "⊕ " + number.Value.ToString(CultureInfo.InvariantCulture) : "";
        Visibility = number.HasValue ? Visibility.Visible : Visibility.Collapsed;
    }
}
internal sealed class L5MeasurementFlash : Border
{
    internal L5MeasurementFlash()
    {
        Background = System.Windows.Media.Brushes.White;
        Opacity = 0;
        IsHitTestVisible = false;
    }

    internal void Pulse()
    {
        var animation = new System.Windows.Media.Animation.DoubleAnimation
        {
            From = 0.65,
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(240)),
            FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop,
            EasingFunction = new System.Windows.Media.Animation.QuadraticEase
            {
                EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut
            }
        };
        BeginAnimation(OpacityProperty, animation, System.Windows.Media.Animation.HandoffBehavior.SnapshotAndReplace);
    }
}
