using System.Windows;
using System.Windows.Controls;
using DDVT.Toolset.Core.Analysis;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private readonly Dictionary<string, RemoverSource> _removalBatchSources = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (bool Hdr, bool Dv)> _removalFormats = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _removalSelected = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (Border Frame, TextBlock Text)> _removalStates = new(StringComparer.OrdinalIgnoreCase);
    private Border? _removalBatchList;
    private readonly HashSet<string> _removalFinished = new(StringComparer.OrdinalIgnoreCase);
    private void UpdateRemovalOverallProgress()
    {
        if (!_batchRemoval || _currentModule is not ("Remover" or "MKVtoMP4")) return;
        UpdateHybridOverallProgress(_removalFinished.Count, _removalSelected.Count);
        if (_removalStates.Values.Any(b => b.Text.Text == T("Failed")))
            ColorBatchBadge(HybridOverallBadge, HybridOverallBadgeText, "warning");
    }
    private static Border CreateBatchFormatBadge(string text, bool small = false)
    {
        var color = DetectedValueBadges.Green;
        var label = DynamicRangeVectorBadge.Create(text, color) ?? InfoVectorBadge.Create(text, color);
        var badge = new Border { Child = label, Padding = DetectedValueBadges.InfoPadding, Margin = DetectedValueBadges.InfoMargin,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
            VerticalAlignment = VerticalAlignment.Center };
        if (small) DdvtSharpBadge.ApplySmallInfo(badge);
        else DdvtSharpBadge.ApplyInfo(badge);
        badge.SetResourceReference(Border.BorderBrushProperty, "SuccessText");
        badge.Background = System.Windows.Media.Brushes.Transparent;
        return badge;
    }

    private static Border CreateRemovalSourceInfoBadge(string text)
    {
        var label = new TextBlock { Text = text };
        label.SetResourceReference(FrameworkElement.StyleProperty, "DdvtSourceInfoText");
        var frame = new Border { Child = label };
        frame.SetResourceReference(FrameworkElement.StyleProperty, "DdvtSourceInfoFrame");
        return frame;
    }
    private static StatusProgressBar CreateBatchProgressBar()
    {
        var bar = new StatusProgressBar { Minimum = 0, Maximum = 100, Height = 10,
            Visibility = Visibility.Collapsed, Margin = new Thickness(0,10,0,0) };
        bar.SetResourceReference(StyleProperty, "DdvtScanProgress");
        return bar;
    }

    private readonly List<(string File, bool Dolby, FrameworkElement Mark)> _removalBadgeMarks = [];

    private FrameworkElement CreateRemovalFormatBadge(string file, string text, bool dolby)
    {
        var color = DetectedValueBadges.Green;
        var badge = new Border { Child = DynamicRangeVectorBadge.Create(text, color, false) ?? InfoVectorBadge.Create(text, color) };
        DdvtSharpBadge.ApplyInfo(badge);
        var margin = badge.Margin;
        badge.Margin = new Thickness(0);
        badge.Padding = new Thickness(10, 0, 16, 0);
        badge.SetResourceReference(Border.BorderBrushProperty, "SuccessText");
        badge.Background = System.Windows.Media.Brushes.Transparent;
        var red = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(235, 65, 77));
        var cross = new System.Windows.Shapes.Path
        {
            Data = System.Windows.Media.Geometry.Parse("M 3,3 L 9,9 M 9,3 L 3,9"),
            Stroke = System.Windows.Media.Brushes.White, StrokeThickness = 1.7,
            StrokeStartLineCap = System.Windows.Media.PenLineCap.Round,
            StrokeEndLineCap = System.Windows.Media.PenLineCap.Round,
            Width = 12, Height = 12
        };
        var mark = new Border
        {
            Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = red,
            Child = cross, HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        var overlay = new Grid { Margin = margin };
        overlay.Children.Add(badge);
        overlay.Children.Add(mark);
        _removalBadgeMarks.Add((file, dolby, mark));
        return overlay;
    }

    private void UpdateRemovalBadgeMarks()
    {
        foreach (var (file, dolby, mark) in _removalBadgeMarks)
            mark.Visibility = _currentModule == "Remover" && _removalSelected.Contains(file) &&
                (dolby ? RemoveDv.IsChecked == true : RemoveHdr.IsChecked == true)
                ? Visibility.Visible : Visibility.Collapsed;
    }
    private readonly Dictionary<string, StatusProgressBar> _removalBars = new(StringComparer.OrdinalIgnoreCase);

    private void ClearRemovalBatchSelection()
    {
        if (_currentModule is "Remover" or "MKVtoMP4")
            InfoBadgeAnimatedOutline.SetSuppressed(ModulePanel, false);
        if (RemovalSelectionCountBadge is not null) RemovalSelectionCountBadge.Visibility = Visibility.Collapsed;
        if (MkvSelectionStatusBadge is not null) MkvSelectionStatusBadge.Visibility = Visibility.Collapsed;
        if (_removalBatchList != null) RemovalBatchHost.Children.Remove(_removalBatchList);
        _removalBatchList = null;
        _removalSelected.Clear();
        _removalFinished.Clear();
        _removalBars.Clear();
        _removalBadgeMarks.Clear();
        _removalStates.Clear();
    }

    private void SetRemovalStatusReason(string file, string reason)
    {
        if (_removalStates.TryGetValue(file, out var badge)) badge.Frame.ToolTip = reason;
    }

    private void SetRemovalFileStatus(string file, string text, string state = "running")
    {
        if (!_removalStates.TryGetValue(file, out var badge)) return;
        badge.Frame.ToolTip = null;
        badge.Text.Text = state == "skipped" ? "⚠ " + text : text;
        if (text == T("Completed") || text == T("Failed") || state is ("skipped" or "cancelled"))
        {
            _removalFinished.Add(file);
            UpdateRemovalOverallProgress();
        }
        ColorBatchBadge(badge.Frame, badge.Text, text == T("Completed") ? "completed" : state);
    }
    private void UpdateRemovalFormatSwitches()
    {
        if (IsMKVtoMP4) return;
        bool hdr = _batchRemoval
            ? _removalSelected.Any(file => _removalFormats.TryGetValue(file, out var formats) && formats.Hdr)
            : _removalSource?.Hdr == true;
        bool dv = _batchRemoval
            ? _removalSelected.Any(file => _removalFormats.TryGetValue(file, out var formats) && formats.Dv)
            : _removalSource?.Dv == true;
        if (!hdr) RemoveHdr.IsChecked = false;
        if (!dv) RemoveDv.IsChecked = false;
        RemoveHdr.IsEnabled = hdr;
        RemoveDv.IsEnabled = dv;
        UpdateRemovalBadgeMarks();
    }
    private void ShowRemovalBatchSelection(string[] files)
    {
        ClearRemovalBatchSelection();
        if (files.Length == 0) return;
        var panel = new StackPanel();
        var all = new CheckBox { Content = T("Select all"), IsChecked = true, Margin = new Thickness(0,0,0,10) };
        all.SetResourceReference(ForegroundProperty, "TextMain");
        panel.Children.Add(all);
        var checks = new List<CheckBox>();
        bool updating = false;
        foreach (string file in files)
        {
            _removalSelected.Add(file);
            var row = new StackPanel();
            var check = new CheckBox { Content = System.IO.Path.GetFileName(file), ToolTip = file, IsChecked = true };
            check.SetResourceReference(ForegroundProperty, "TextMain");
            checks.Add(check);
            row.Children.Add(check);
            if (_removalFormats.TryGetValue(file, out var formats))
            {
                var labels = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                void AddFormat(string text) => labels.Children.Add(CreateRemovalFormatBadge(file, text, text == "Dolby Vision"));
                if (IsMKVtoMP4 && _removalBatchSources.TryGetValue(file, out var source))
                {
                    if (!Mp4VideoSupport.CanCopy(source.Video))
                    {
                        var badge = DetectedValueBadges.UnsupportedVideo(Mp4VideoSupport.Name(source.Video), small: false);

                        labels.Children.Add(badge);
                    }
                    var unsupportedAudioCodecs = source.Video.AudioTracks
                        .Where(t => !Mp4AudioSupport.CanCopy(t))
                        .Select(Mp4AudioSupport.Name)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                    if (unsupportedAudioCodecs.Length > 0)
                    {
                        var badge = DetectedValueBadges.UnsupportedAudioSummary();

                        labels.Children.Add(badge);
                    }
                }
                else
                {
                    if (formats.Dv) AddFormat("Dolby Vision");
                    if (formats.Hdr) AddFormat("HDR10+");
                }
                row.Children.Add(labels);
            }
            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Remove(check);
            header.Children.Add(check);
            if (row.Children.Count > 0 && row.Children[0] is StackPanel formatsLabel)
            {
                row.Children.Remove(formatsLabel);
                Grid.SetColumn(formatsLabel, 1);
                header.Children.Add(formatsLabel);
            }
            var stateText = new TextBlock { Text = T("Waiting"), FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            var stateFrame = new Border { Child = stateText, Height = 26, Padding = new Thickness(0), CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Margin = new Thickness(10,0,0,0), VerticalAlignment = VerticalAlignment.Center };
            stateFrame.Height = 24;
            ColorBatchBadge(stateFrame, stateText, "waiting");
            Grid.SetColumn(stateFrame, 2);
            header.Children.Add(stateFrame);
            row.Children.Insert(0, header);
            _removalStates[file] = (stateFrame, stateText);
            var bar = CreateBatchProgressBar();
            row.Children.Add(bar);
            _removalBars[file] = bar;
            var frame = new Border { Child = row, Padding = new Thickness(10), Margin = new Thickness(0,0,0, file == files[^1] ? 0 : 10), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8) };
            frame.SetResourceReference(Border.BorderBrushProperty, "ThemeBrush_087C96");
            frame.SetResourceReference(Border.BackgroundProperty, "ThemeBrush_071827");
            panel.Children.Add(frame);
            check.Checked += (_, _) => frame.Opacity = 1.0;
            check.Unchecked += (_, _) => frame.Opacity = 0.48;
            check.Checked += (_, _) => { _removalSelected.Add(file); if (!updating) { updating = true; all.IsChecked = checks.All(c => c.IsChecked == true); updating = false; PreviewRemoval(); } };
            check.Unchecked += (_, _) => { _removalSelected.Remove(file); if (!updating) { updating = true; all.IsChecked = checks.All(c => c.IsChecked == true); updating = false; PreviewRemoval(); } };
        }
        void SelectAll(bool selected)
        {
            if (updating) return;
            updating = true;
            foreach (var check in checks) check.IsChecked = selected;
            updating = false;
            PreviewRemoval();
        }
        all.Checked += (_, _) => { if (!updating && checks.Any(c => c.IsChecked != true)) SelectAll(true); };
        all.Unchecked += (_, _) => { if (!updating) SelectAll(false); };
        InfoBadgeAnimatedOutline.SetSuppressed(ModulePanel, true);
        _removalBatchList = new Border { Child = panel, Padding = new Thickness(10), Margin = new Thickness(5), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10) };
        _removalBatchList.SetResourceReference(Border.BorderBrushProperty, "ThemeBrush_285369");
        _removalBatchList.SetResourceReference(Border.BackgroundProperty, "ThemeBrush_0A1D2E");
        RemovalBatchHost.Children.Add(_removalBatchList);
    }
}
