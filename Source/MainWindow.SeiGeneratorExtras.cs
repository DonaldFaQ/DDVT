using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DDVT.Toolset.Core.Analysis;

namespace DDVT.Toolset;

public partial class MainWindow
{
    private bool _generatorHadCrop;
    private bool _generatorBadgeReady;

    private void SetupGeneratorExtras()
    {
        GenCrop.Content = T("Crop mezzanine");
        GenSceneLabel.Text = T("Scene-cut TXT (optional)");
        GenCrop.ToolTip = T("Crop the mezzanine using the selected Active Area.");
        GenSceneBrowse.ToolTip = T("Scene-cut TXT (optional)");
        GenSceneBrowse.Content = T("File …");
        if (!_generatorBadgeReady)
        {
            _generatorBadgeReady = true;
            GenDisplay.SelectionChanged += (_, _) => UpdateGeneratorDisplayBadge();
            GenDisplayEnabled.Checked += (_, _) => UpdateGeneratorDisplayBadge();
            GenDisplayEnabled.Unchecked += (_, _) => UpdateGeneratorDisplayBadge();
        }
        UpdateGeneratorDisplayBadge();
        RefreshGeneratorAreaControls();
    }

    private void UpdateGeneratorDisplayBadge()
    {
        int index = GenDisplayEnabled.IsChecked == true ? GenDisplay.SelectedIndex : _generatorDefault;
        if (index < 0 || index >= GenDisplay.Items.Count) return;
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new TextBlock { Text = T("Mastering display"), VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0,0,10,0) });
        var badge = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1),
            Padding = DetectedValueBadges.InfoPadding, Margin = DetectedValueBadges.InfoMargin, VerticalAlignment = VerticalAlignment.Center };
        badge.SetResourceReference(Border.BorderBrushProperty, "AccentDark");
        badge.SetResourceReference(Border.BackgroundProperty, "Panel2");
        var text = new TextBlock { Text = GenDisplay.Items[index]?.ToString(), FontSize = 13, FontWeight = FontWeights.SemiBold };
        var (nits, primaries) = ReadGeneratorMastering();
        int[] levels = [1000, 1000, 2000, 2000, 4000, 4000];
        string selectedPrimaries = index % 2 == 0 ? "P3" : "2020";
        bool mismatch = (nits.HasValue && Math.Abs(nits.Value - levels[index]) > 0.5) ||
            (primaries is not null && primaries != selectedPrimaries);
        text.SetResourceReference(TextBlock.ForegroundProperty, mismatch ? "WarningText" : "TextMain");
        badge.Child = text;
        DdvtSharpBadge.ApplyInfo(badge);
        badge.Margin = new Thickness(5, 0, 5, 0);
        row.Children.Add(badge);
        GenDisplayEnabled.Content = row;
    }

    private (double? Nits, string? Primaries) ReadGeneratorMastering()
    {
        string lum = _generatorVideo?.MasteringLuminance ?? "";
        var match = Regex.Match(lum, @"max(?:imum)?\s*[:=]?\s*(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase);
        if (!match.Success && !lum.Contains("min", StringComparison.OrdinalIgnoreCase))
            match = Regex.Match(lum, @"\d+(?:\.\d+)?");
        string number = match.Groups.Count > 1 ? match.Groups[1].Value : match.Value;
        double? nits = double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && value > 0 ? value : null;
        string p = _generatorVideo?.MasteringPrimaries ?? "";
        string? primaries = p.Contains("2020", StringComparison.OrdinalIgnoreCase) ? "2020" :
            p.Contains("P3", StringComparison.OrdinalIgnoreCase) && !p.Contains("DCI", StringComparison.OrdinalIgnoreCase) ? "P3" : null;
        return (nits, primaries);
    }

    private void RefreshGeneratorAreaControls()
    {
        if (GenCrop is null || GenLeft is null) return;
        var measured = _generatorVideo?.DetectedAreaValues;
        TextBox[] fields = [GenLeft, GenTop, GenRight, GenBottom];
        int[]? reference = measured is null ? null : [measured.Left, measured.Top, measured.Right, measured.Bottom];
        for (int i = 0; i < fields.Length; i++)
        {
            bool valid = int.TryParse(fields[i].Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value >= 0;
            bool matches = valid && (reference is null || value == reference[i]);
            fields[i].SetResourceReference(TextBox.ForegroundProperty, !matches ? "WarningText" : reference is null ? "TextMuted" : "SuccessText");
        }
        bool nonzero = false;
        if (GenArea.IsChecked == true)
        {
            if (GenAreaMode.SelectedIndex == 0) nonzero = measured is not null &&
                (measured.Left != 0 || measured.Top != 0 || measured.Right != 0 || measured.Bottom != 0);
            else nonzero = fields.Any(f => int.TryParse(f.Text, out int n) && n > 0);
        }
        GenCrop.Visibility = nonzero ? Visibility.Visible : Visibility.Collapsed;
        if (nonzero && !_generatorHadCrop) GenCrop.IsChecked = true;
        _generatorHadCrop |= nonzero;
    }

    private void BrowseGeneratorScenes(object sender, RoutedEventArgs e)
    {
        if (_sourceChangesLocked) return;
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "TXT (*.txt)|*.txt", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) GenScenePath.Text = dialog.FileName;
    }

    private void BrowseGeneratorTrimTemplate(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = T("Select a Dolby Vision trim template."),
            Filter = T("JSON files (*.json)") + "|*.json", CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true) GenTrimPath.Text = dialog.FileName;
    }

    private void BrowseGeneratorOriginalRpu(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = T("Select an original RPU BIN file."),
            Filter = "BIN (*.bin)|*.bin", CheckFileExists = true
        };
        if (dialog.ShowDialog(this) == true) GenOriginalPath.Text = dialog.FileName;
    }

    private static bool TryGetSceneCutDrop(DragEventArgs e, out string? path)
    {
        path = null;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop) ||
            e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length != 1 ||
            !File.Exists(files[0]) || !Path.GetExtension(files[0]).Equals(".txt", StringComparison.OrdinalIgnoreCase))
            return false;
        path = files[0];
        return true;
    }

    private void GeneratorScenes_PreviewDragOver(object sender, DragEventArgs e)
    {
        e.Effects = TryGetSceneCutDrop(e, out _) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }
    private void DropGeneratorScenes(object sender, DragEventArgs e)
    {
        if (_sourceChangesLocked) return;
        if (TryGetSceneCutDrop(e, out string? path)) GenScenePath.Text = path!;
        e.Handled = true;
    }
}
