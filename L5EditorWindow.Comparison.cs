using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Settings;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DDVT.Toolset;

internal sealed partial class L5EditorWindow
{
    private readonly System.Windows.Controls.Primitives.ToggleButton _comparisonSwitch;
    internal bool ComparisonEnabled => _comparisonSwitch.IsChecked == true;
    private bool _comparisonRunning;
    private double _comparisonProgress;

    private ToggleButton CreateComparisonSwitch()
    {
        var border = new FrameworkElementFactory(typeof(Border), "Shell");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        border.SetValue(Border.BorderThicknessProperty, new Thickness(0));
        border.SetValue(Border.BackgroundProperty, Brushes.Transparent);

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        var template = new ControlTemplate(typeof(ToggleButton)) { VisualTree = border };
        var active = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
        active.Setters.Add(new Setter(Border.BackgroundProperty, DdvtPalette.Get("Accent"), "Shell"));
        active.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1), "Shell"));
        active.Setters.Add(new Setter(Border.BorderBrushProperty, DdvtPalette.Get("Accent"), "Shell"));
        template.Triggers.Add(active);
        var icon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M2,2 H10 V10 H2 Z M14,2 H22 V10 H14 Z M2,14 H10 V22 H2 Z M14,14 H22 V22 H14 Z"),
            Stroke = Brushes.White, StrokeThickness = 1.8, Stretch = Stretch.Uniform, Width = 22, Height = 22
        };
        return new ToggleButton
        {
            Template = template, Content = icon, Width = 40, Height = 40,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 8, 58, 0), Cursor = System.Windows.Input.Cursors.Hand,
            ToolTip = T("When enabled, the screenshot button saves a selection of frames with varied brightness and contrast. In dual-monitor mode, matching pairs use the current delay.")
        };
    }

    internal async Task SaveComparisonAsync(Button button)
    {
        if (_comparisonRunning || _frameClosed || _frameSource is not string source) return;
        var reference = _hasSecondSource ? _referenceMonitor : null;
        string? referenceSource = reference?.SourcePath;
        var referenceVideo = reference?.Video;
        if (_hasSecondSource && (referenceSource is null || referenceVideo is null)) return;
        long delay = reference is null ? 0 : _requestedFrame - reference.CurrentFrame;
        if (!long.TryParse(_previewVideo.FrameCount, NumberStyles.Integer, CultureInfo.InvariantCulture, out long total) || total < 1) return;
        long first = reference is null ? 1 : Math.Max(1, 1 + delay);
        long last = reference is null ? total : Math.Min(total, reference.FrameCount + delay);
        if (last < first) return;

        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = T("Save screenshot comparison"),
            InitialDirectory = OutputFolderPreference.GetInitialDirectory(source) };
        if (dialog.ShowDialog(this) != true) return;
        string folder = Path.Combine(dialog.FolderName, Path.GetFileNameWithoutExtension(source) +
            "_Comparison_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N")[..8]);
        var token = _scanLifetime.Token;
        void CheckSources()
        {
            token.ThrowIfCancellationRequested();
            if (_frameSource != source || (reference is not null &&
                (reference.SourcePath != referenceSource || reference.Video != referenceVideo)))
                throw new OperationCanceledException(token);
        }
        _comparisonRunning = true;
        _comparisonProgress = 0;
        button.IsEnabled = false;
        _comparisonSwitch.IsEnabled = false;
        BeginScreenshotProgress();
        try
        {
            int count = ProcessingSettings.ScreenshotComparisonCount;
            int candidates = (int)Math.Min(last - first + 1, Math.Max(24, count * 4));
            int completed = 0;
            int work = candidates + Math.Min(count, candidates) * (reference is null ? 1 : 2);
            void ReportStep()
            {
                _comparisonProgress = 100.0 * ++completed / Math.Max(1, work);
                RefreshSharedProgress();
            }
            var samples = new List<L5ScreenshotComparison.Sample>();
            using var sampler = new L5IndexedPreview();
            for (int i = 0; i < candidates; i++)
            {
                CheckSources();
                long frame = candidates <= 1 ? first : first + (long)Math.Round((last - first) * (double)i / (candidates - 1));
                var image = await sampler.RenderAsync(_previewVideo, source, frame, token,
                    reportProgress: false, fullQuality: false, thumbnail: true);
                image ??= await ActiveAreaPreviewService.RenderFrameAsync(_previewVideo, source, frame, false, token);
                if (image is not null)
                    samples.Add(await Task.Run(() => L5ScreenshotComparison.Measure(frame, image), token));
                ReportStep();
            }
            var frames = L5ScreenshotComparison.Select(samples, count);
            if (frames.Count == 0) throw new InvalidOperationException(T("Unable to save the screenshot."));
            CheckSources();
            work = candidates + frames.Count * (reference is null ? 1 : 2);
            Directory.CreateDirectory(folder);
            OutputFolderPreference.RememberSelectedPath(folder, source);
            for (int i = 0; i < frames.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                long frame = frames[i];
                CheckSources();
                var image = await RenderIndexedFrameAsync(source, frame, true, token, nativeResolution: true);
                if (image is null) throw new InvalidOperationException(T("Unable to save the screenshot."));
                await SaveComparisonImageAsync(folder, i + 1, 1, source, _previewVideo, frame, image, _video, token);
                ReportStep();
                if (reference is not null && referenceSource is not null && referenceVideo is not null)
                {
                    CheckSources();
                    long secondFrame = frame - delay;
                    var second = await reference.RenderScreenshotFrameAsync(secondFrame, token);
                    CheckSources();
                    if (second is null) throw new InvalidOperationException(T("Unable to save the screenshot."));
                    await SaveComparisonImageAsync(folder, i + 1, 2, referenceSource, referenceVideo, secondFrame, second, null, token);
                    ReportStep();
                }
            }
            ShowScreenshotConfirmation(button);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            if (!_frameClosed) MessageBox.Show(this, T("Unable to save the screenshot.") + Environment.NewLine + ex.Message,
                T("Save screenshot comparison"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _comparisonRunning = false;
            EndScreenshotProgress();
            if (!_frameClosed) { button.IsEnabled = true; _comparisonSwitch.IsEnabled = true; }
        }
    }

    private static async Task SaveComparisonImageAsync(string folder, int pair, int monitor, string source,
        VideoAnalysisResult video, long frame, BitmapSource image, ActiveArea? area, CancellationToken token)
    {
        var bitrate = ScreenshotHeaderSettings.Includes("Bitrate")
            ? await ScreenshotFrameBitrate.GetAsync(source, video, frame, token) : null;
        var screenshot = ComposeScreenshot(image, Path.GetFileName(source), video, frame, area ?? video.DetectedAreaValues, bitrate);
        screenshot.Freeze();
        string destination = Path.Combine(folder, $"{pair:00}_M{monitor}_Frame_{frame}.png");
        await Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(screenshot));
            using var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
            encoder.Save(stream);
        }, token);
    }
}
