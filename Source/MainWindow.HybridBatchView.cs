using System.Windows;
using System.Windows.Controls;
using DDVT.Toolset;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private readonly List<TextBlock> hybridBatchBadges = [];
    private readonly List<Border> hybridBatchFrames = [];
    private readonly HashSet<int> hybridFinishedRows = [];
    private readonly List<StatusProgressBar> hybridPairProgress = [];
    private readonly List<TextBlock> hybridPairNotices = [];
    private readonly Dictionary<FrameworkElement, Visibility> hybridInputVisibility = [];

    private static void ColorBatchBadge(Border frame, TextBlock text, string state)
    {
        DdvtSharpBadge.ApplyBatchInfo(frame);
        if (state == "cancelled")
        {
            text.SetResourceReference(TextBlock.ForegroundProperty, "CancelText");
            frame.SetResourceReference(Border.BorderBrushProperty, "DdvtCancelRedEdge");
            frame.SetResourceReference(Border.BackgroundProperty, "DdvtCancelRed");
            return;
        }
        if (state == "waiting")
        {
            text.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            frame.SetResourceReference(Border.BorderBrushProperty, "AccentDark");
            frame.SetResourceReference(Border.BackgroundProperty, "ThemeBrush_092638");
            return;
        }
        if (state == "duplicate")
        {
            text.SetResourceReference(TextBlock.ForegroundProperty, "LogYellow");
            frame.SetResourceReference(Border.BorderBrushProperty, "HybridSkippedBorder");
            frame.SetResourceReference(Border.BackgroundProperty, "HybridSkippedBackground");
            return;
        }
        if (state == "skipped")
        {
            text.SetResourceReference(TextBlock.ForegroundProperty, "HybridSkippedText");
            frame.SetResourceReference(Border.BorderBrushProperty, "HybridSkippedBorder");
            frame.SetResourceReference(Border.BackgroundProperty, "HybridSkippedBackground");
            return;
        }
        bool warning = state is "warning" or "invalid";
        if (state is "idle" or "completed" or "valid")
        {
            text.SetResourceReference(TextBlock.ForegroundProperty, "SuccessText");
            frame.SetResourceReference(Border.BorderBrushProperty, "SuccessBorder");
            frame.SetResourceReference(Border.BackgroundProperty, "SuccessBackground");
            return;
        }
        bool running = state == "running";
        text.SetResourceReference(TextBlock.ForegroundProperty, warning ? "WarningText" : running ? "BadgeWorkingText" : "Accent");
        frame.SetResourceReference(Border.BorderBrushProperty, warning ? "WarningBorder" : running ? "BadgeWorkingBorder" : "AccentDark");
        frame.SetResourceReference(Border.BackgroundProperty, warning ? "WarningBackground" : running ? "ActiveStatusBackground" : "ThemeBrush_092638");
    }

    private void ShowHybridBatchList((string Source, string Donor)[] pairs, bool processing = true)
    {
        InfoBadgeAnimatedOutline.SetSuppressed(ModulePanel, true);
        hybridInputVisibility.Clear();
        if (processing)
        {
            hybridInputVisibility[HybridSettingsSection] = HybridSettingsSection.Visibility;
            HybridSettingsSection.SetCurrentValue(VisibilityProperty, Visibility.Collapsed);
        }
        HybridBatchRows.Children.Clear();
        hybridBatchBadges.Clear();
        hybridBatchFrames.Clear();
        hybridPairProgress.Clear();
        hybridPairNotices.Clear();
        hybridFinishedRows.Clear();
        HybridBatchTitle.Text = T("Hybrid batch processing");
        HybridOverallBadge.Visibility = processing ? Visibility.Visible : Visibility.Collapsed;
        HybridHeaderWarning.Visibility = Visibility.Collapsed;
        EnsureHybridBatchSelection();
        if (processing) UpdateHybridOverallProgress(0, pairs.Length);
        var checks = new List<CheckBox>();
        var frames = new List<Border>();
        var rowPairs = new List<HybridPair?>();
        if (HybridBatchInfoRow.Children.Count == 1)
        {
            var icon = InfoVectorBadge.InfoIcon((System.Windows.Media.Brush)FindResource("SuccessText"));
            icon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "SuccessText");
            HybridBatchInfoRow.Children.Insert(0, icon);
        }
        var countHost = HybridBatchInfoHost;
        HybridBatchSelectionBadge.Visibility = processing ? Visibility.Collapsed : Visibility.Visible;
        var all = new CheckBox { Content = T("Select all"), VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0,0,10,0) };
        all.SetResourceReference(ForegroundProperty, "TextMain");
        bool updating = false;
        void RefreshSelection()
        {
            updating = true;
            var duplicates = HybridTwoFolders ? HybridDuplicatePairSources(pairs) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int selected = 0;
            for (int n = 0; n < pairs.Length; n++)
            {
                bool duplicate = duplicates.Contains(pairs[n].Source);
                bool enabled = !duplicate && !_hybridBatchExcluded.Contains(pairs[n].Source);
                if (enabled) selected++;
                if (n < checks.Count)
                {
                    checks[n].IsEnabled = !duplicate;
                    checks[n].IsChecked = enabled;
                }
                if (n < frames.Count) frames[n].Opacity = enabled || duplicate ? 1.0 : 0.48;
                if (n < hybridBatchBadges.Count && n < rowPairs.Count && rowPairs[n] is HybridPair pair)
                {
                    var badge = hybridBatchBadges[n];
                    var badgeFrame = (Border)badge.Parent;
                    badge.Text = duplicate ? "! " + T("Duplicate name") : pair.IsValid ? "✓ " + T("Valid") : "⚠ " + T("Invalid");
                    ColorBatchBadge(badgeFrame, badge, duplicate ? "duplicate" : pair.IsValid ? "valid" : "invalid");
                }
            }
            all.IsChecked = selected == pairs.Length;
            countHost.Text = T("Selected {0} / {1}", selected, pairs.Length);
            updating = false;
        }
        if (!processing)
        {
            var selectionHeader = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(5,0,0,10) };
            selectionHeader.Children.Add(all);

            HybridBatchRows.Children.Add(selectionHeader);
            void SelectAll(bool selected)
            {
                if (updating) return;
                var duplicates = HybridTwoFolders ? HybridDuplicatePairSources(pairs) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var pair in pairs)
                    if (duplicates.Contains(pair.Source)) continue;
                    else if (selected) _hybridBatchExcluded.Remove(pair.Source);
                    else _hybridBatchExcluded.Add(pair.Source);
                RefreshSelection();
                UpdateHybridAvailability();
            }
            all.Checked += (_, _) => SelectAll(true);
            all.Unchecked += (_, _) => SelectAll(false);
        }
        for (int i = 0; i < pairs.Length; i++)
        {
            var row = new Grid();
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition());
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(header);
            var names = new StackPanel { Margin = new Thickness(0,5,0,0) };
            Grid.SetRow(names, 1);
            var title = new TextBlock { Text = Path.GetFileNameWithoutExtension(pairs[i].Source), ToolTip = pairs[i].Source,
                FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis };
            var titlePair = _hybridPairDraft.FirstOrDefault(p => string.Equals(p.Source.Path, pairs[i].Source, StringComparison.OrdinalIgnoreCase));
            if (titlePair is not null)
            {
                HybridPairTitle.Update(title, titlePair);
                if (!processing && HybridTwoFolders)
                {
                    HybridPairTitle.EnableRename(title, titlePair, header, () => { RefreshSelection(); UpdateHybridAvailability(); });
                    title.FontSize = 13;
                }
            }
            else title.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
            string sourcePath = pairs[i].Source;
            if (!processing)
            {
                var check = new CheckBox { IsChecked = !_hybridBatchExcluded.Contains(sourcePath),
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,10,0) };
                check.SetResourceReference(ForegroundProperty, "TextMain");
                header.ColumnDefinitions.Insert(0, new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(title, 1);
                header.Children.Add(check);
                checks.Add(check);
                check.Checked += (_, _) =>
                {
                    if (updating) return;
                    _hybridBatchExcluded.Remove(sourcePath);
                    RefreshSelection(); UpdateHybridAvailability();
                };
                check.Unchecked += (_, _) =>
                {
                    if (updating) return;
                    _hybridBatchExcluded.Add(sourcePath);
                    RefreshSelection(); UpdateHybridAvailability();
                };
            }
            header.Children.Add(title);
            void AddFile(string label, string path)
            {
                if (string.IsNullOrEmpty(path)) return;
                var fileRow = new Grid { Margin = new Thickness(0, names.Children.Count == 0 ? 0 : 5, 0, 0) };
                fileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                fileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                fileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                fileRow.ColumnDefinitions.Add(new ColumnDefinition());
                var role = new TextBlock { Text = label, FontSize = 13, FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0,0,8,0) };
                role.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                fileRow.Children.Add(role);
                var formats = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var info = _hybridPairFiles.FirstOrDefault(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase))
                    ?? _hybridPairDraft.SelectMany(p => new[] { p.Source, p.Donor }).FirstOrDefault(f => f is not null &&
                        string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
                if (info?.Video.HasDolbyVision == true)
                {
                    var video = info.Video;
                    var profile = System.Text.RegularExpressions.Regex.Match(video.RpuProfile ?? "", @"^\s*(\d+)");
                    if (!profile.Success)
                        profile = System.Text.RegularExpressions.Regex.Match(video.DolbyVisionProfile ?? "", @"\b(?:Profile\s+)?(\d+)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    string dvLabel = profile.Success ? "Dolby Vision " + T("Profile") + " " + profile.Groups[1].Value : "Dolby Vision";
                    formats.Children.Add(CreateBatchFormatBadge(dvLabel, small: true));
                }
                if (info?.Hdr10Plus == true) formats.Children.Add(CreateBatchFormatBadge("HDR10+", small: true));
                foreach (FrameworkElement formatBadge in formats.Children)
                    formatBadge.Margin = new Thickness(InfoBadgeMetrics.Small.Spacing / 2, 0, InfoBadgeMetrics.Small.Spacing / 2, 0);
                Grid.SetColumn(formats, 2);
                fileRow.Children.Add(formats);
                var filename = new TextBlock { Text = Path.GetFileName(path), ToolTip = path, FontSize = 13,
                    VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
                filename.SetResourceReference(TextBlock.ForegroundProperty, "TextMain");
                filename.Margin = new Thickness(0,0,10,0);
                Grid.SetColumn(filename, 1);
                fileRow.Children.Add(filename);
                names.Children.Add(fileRow);
            }
            AddFile(T("Source video"), pairs[i].Source);
            AddFile(T("Metadata source video"), pairs[i].Donor);
            var notice = new TextBlock { Text = "⚠ " + T("The selected options cannot be applied to this pair. See the Hybrid log for details."),
                TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed, Margin = new Thickness(0,5,0,0) };
            notice.SetResourceReference(TextBlock.ForegroundProperty, "HybridSkippedText");
            names.Children.Add(notice);
            hybridPairNotices.Add(notice);
            row.Children.Add(names);
            var badge = new TextBlock { Text = T("Waiting"), FontSize = InfoBadgeMetrics.Standard.FontSize, FontWeight = FontWeights.SemiBold };
            var border = new Border { Child = badge, Height = 26, CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            if (!processing && titlePair is not null)
            {
                badge.Text = titlePair.IsValid ? "✓ " + T("Valid") : "⚠ " + T("Invalid");
                ColorBatchBadge(border, badge, titlePair.IsValid ? "valid" : "invalid");
                if (!titlePair.IsValid) border.ToolTip = notice.Text;
            }
            else ColorBatchBadge(border, badge, "waiting");
            border.Margin = new Thickness(10,0,0,0);
            Grid.SetColumn(border, processing ? 1 : 2);
            header.Children.Add(border);
            var progress = CreateBatchProgressBar();
            Grid.SetRow(progress, 2); row.Children.Add(progress);
            hybridPairProgress.Add(progress);
            var frame = new Border { Child = row, Padding = new Thickness(10,5,10,5), Margin = new Thickness(5), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8) };
            frame.SetResourceReference(Border.BorderBrushProperty, !processing && titlePair is not null
                ? titlePair.IsValid ? "SuccessBorder" : "WarningBorder" : "ThemeBrush_087C96");
            frame.SetResourceReference(Border.BackgroundProperty, !processing && titlePair is not null
                ? titlePair.IsValid ? "SuccessBackground" : "WarningBackground" : "ThemeBrush_071827");
            frames.Add(frame);
            rowPairs.Add(titlePair);
            HybridBatchRows.Children.Add(frame);
            hybridBatchBadges.Add(badge);
            hybridBatchFrames.Add(frame);
        }
        if (!processing) RefreshSelection();
        HybridBatchView.Visibility = Visibility.Visible;
    }

    private void UpdateHybridOverallProgress(int done, int total)
    {
        double percent = total > 0 ? 100.0 * done / total : 0;
        HybridOverallBadgeText.Text = "● " + T("Overall progress") + $" · {done}/{total} · {percent:0} %";
        bool failed = hybridBatchBadges.Any(b => b.Text == T("Failed"));
        ColorBatchBadge(HybridOverallBadge, HybridOverallBadgeText, failed ? "warning" : "running");
        RpuProgressBar.IsIndeterminate = false;
        RpuProgressBar.Value = percent;
    }


    private void SetHybridBatchProgress(int index, double? value)
    {
        if (index < 0 || index >= hybridPairProgress.Count || hybridFinishedRows.Contains(index)) return;
        var bar = hybridPairProgress[index];
        bar.Visibility = Visibility.Visible;
        bar.IsIndeterminate = !value.HasValue;
        if (value.HasValue) bar.Value = Math.Clamp(value.Value, 0, 100);
    }

    private void SetHybridBatchRow(int index, string state, bool validationRejected = false)
    {
        if (index < 0 || index >= hybridBatchBadges.Count) return;
        var badge = hybridBatchBadges[index];
        badge.Text = state == T("Skipped") ? "⚠ " + state : state;
        if (index < hybridPairNotices.Count)
        {
            hybridPairNotices[index].Visibility = Visibility.Collapsed;
            if (badge.Parent is Border statusFrame)
                statusFrame.ToolTip = validationRejected ? hybridPairNotices[index].Text : null;
        }
        if (state == T("Completed") || state == T("Failed") || state == T("Skipped"))
        {
            SetHybridBatchProgress(index, state == T("Completed") ? 100 : 0);
            hybridFinishedRows.Add(index);
            UpdateHybridOverallProgress(hybridFinishedRows.Count, hybridBatchBadges.Count);
        }
        if (index < hybridBatchFrames.Count)
            hybridBatchFrames[index].SetResourceReference(Border.BorderBrushProperty, "ThemeBrush_087C96");
        if (badge.Parent is Border border)
            ColorBatchBadge(border, badge,
                state == T("Skipped") ? "skipped" : state == T("Failed") ? "warning" :
                state == T("Waiting") ? "waiting" : state == T("Completed") ? "completed" : "running");
    }

    private void RefreshHybridPairList()
    {
        HideHybridBatchList();
        if (_currentModule != "Hybrid" || !HybridTwoFolders || _hybridPairKey != HybridFolderKey) return;
        var pairs = AllHybridPairs();
        if (pairs.Length > 0) ShowHybridBatchList(pairs, processing: false);
    }
    private void HideHybridBatchList()
    {
        if (_currentModule == "Hybrid") InfoBadgeAnimatedOutline.SetSuppressed(ModulePanel, false);
        HybridBatchSelectionBadge.Visibility = Visibility.Collapsed;
        HybridBatchView.Visibility = Visibility.Collapsed;
        HybridOverallBadge.Visibility = Visibility.Collapsed;
        foreach (var (element, visibility) in hybridInputVisibility)
        {
            element.SetCurrentValue(VisibilityProperty, visibility);
            element.GetBindingExpression(VisibilityProperty)?.UpdateTarget();
        }
        hybridInputVisibility.Clear();
        hybridBatchBadges.Clear();
        hybridBatchFrames.Clear();
        hybridPairProgress.Clear();
        hybridPairNotices.Clear();
        hybridFinishedRows.Clear();
        HybridBatchRows.Children.Clear();
    }
}
