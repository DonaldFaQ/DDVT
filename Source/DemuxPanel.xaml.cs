using DDVT.Toolset.Core.Analysis;
using DDVT.Toolset.Core.Settings;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;

namespace DDVT.Toolset;

public partial class DemuxPanel : UserControl
{
    public static readonly DependencyProperty SummaryTextProperty = DependencyProperty.Register(
        nameof(SummaryText), typeof(string), typeof(DemuxPanel), new PropertyMetadata(string.Empty));
    public string SummaryText { get => (string)GetValue(SummaryTextProperty); private set => SetValue(SummaryTextProperty, value); }

    private DemuxSource? _source;
    private bool _refreshingLanguage;
    public event Action<bool>? CanExportChanged;
    public string Destination { get; private set; } = "";
    public DemuxPanel() => InitializeComponent();
#if DDVT_LAYOUT_PREVIEW
    internal void ShowLayoutPreview()
    {
        foreach (FrameworkElement element in new FrameworkElement[]
                 { Layers, Bl, El, RemoveHdr, Dolby, Rpu, Conversion, Crop, Hdr, SaveHdr, Skip, Generate, ContentMapping })
            element.SetCurrentValue(UIElement.VisibilityProperty, Visibility.Visible);
        // Reveal the conditional parents as well, without changing any switch state.
        foreach (FrameworkElement child in new FrameworkElement[] { RemoveHdr, ContentMapping })
            if (child.Parent is FrameworkElement container)
                container.Visibility = Visibility.Visible;
    }
#endif

    public DemuxOptions Options => new(Bl.IsChecked == true, El.IsChecked == true, Rpu.IsChecked == true,
        Rpu.IsChecked == true ? (RpuConversion)Conversion.SelectedIndex : RpuConversion.Original,
        Rpu.IsChecked == true && Crop.IsChecked == true, SaveHdr.IsChecked == true, Generate.IsChecked == true,
        (SaveHdr.IsChecked == true || Generate.IsChecked == true) && Skip.IsChecked == true,
        Bl.IsChecked == true && RemoveHdr.IsChecked == true, Generate.IsChecked == true && ContentMapping.SelectedIndex == 1);

    public void Configure(DemuxSource source)
    {
        OptionTooltips.Apply(this);
        _source = null;
        LayersTitle.Text = T("Video layers");
        Bl.Content = T("Save base layer");
        El.Content = T("Save enhancement layer");
        RemoveHdr.Content = T("Remove HDR10+ from BL");
        Rpu.Content = T("Save RPU");
        Crop.Content = T("Crop RPU");

        SaveHdr.Content = T("Save HDR10+ as JSON");
        Skip.Content = T("Skip validation");
        Generate.Content = T("Generate RPU from HDR10+");
        OutputFileTitle.Text = T("Output file");
        ChooseFolder.Content = T("Change output folder …");
        Conversion.ItemsSource = new[] { T("Keep profile"), T("Profile 8.1 · HDR10"), T("Profile 8.4 · HLG") };
        Conversion.SelectedIndex = (int)source.DefaultConversion;
        ContentMapping.ItemsSource = new[] { T("Content Mapping 4.0"), T("Content Mapping 2.9") };
        ContentMapping.SelectedIndex = 0;
        Bl.IsChecked = El.IsChecked = RemoveHdr.IsChecked = Crop.IsChecked = Skip.IsChecked = false;
        Rpu.IsChecked = source.CanRpu;
        SaveHdr.IsChecked = source.Hdr10Plus;
        Generate.IsChecked = source.Hdr10Plus && !(source.CanRpu || source.Video?.HasDolbyVision == true);
        Layers.Visibility = source.CanBl ? Visibility.Visible : Visibility.Collapsed;
        El.Visibility = source.CanEl ? Visibility.Visible : Visibility.Collapsed;
        Hdr.Visibility = RemoveHdr.Visibility = source.Hdr10Plus ? Visibility.Visible : Visibility.Collapsed;
        Dolby.Visibility = source.CanRpu ? Visibility.Visible : Visibility.Collapsed;
        Rpu.Visibility = Visibility.Visible;

        PrimariesSummary.Visibility = Visibility.Collapsed; PrimariesSummary.Inlines.Clear();
        Warning.Visibility = Visibility.Collapsed;
        RefreshSummary(source);
        Destination = OutputFolderPreference.GetInitialDirectory(source.File.FullPath);
        _source = source;
        UpdatePreview();
    }

    private void RefreshSummary(DemuxSource source)
    {
        var parts = new List<string>();
        if (source.Video is { } v)
        {
            parts.Add(FormatVideoSummary(v, source.Profile, source.CanRpu, source.Hdr10Plus));
        }
        else if (source.Bin is { } bin)
        {
            parts.Add($"RPU · {T("Profile")} {bin.ProfileDescription}");
            parts.Add($"DM {bin.DmVersion}");
            parts.Add(T("{0} Frames", bin.FrameCount));
            parts.Add(T("Export to XML and JSON"));
        }
        SummaryText = string.Join("    ·    ", parts);
    }

    public void RefreshLanguage()
    {
        OptionTooltips.Apply(this);
        LayersTitle.Text = T("Video layers");
        Bl.Content = T("Save base layer");
        El.Content = T("Save enhancement layer");
        RemoveHdr.Content = T("Remove HDR10+ from BL");
        Rpu.Content = T("Save RPU");
        Crop.Content = T("Crop RPU");
        SaveHdr.Content = T("Save HDR10+ as JSON");
        Skip.Content = T("Skip validation");
        Generate.Content = T("Generate RPU from HDR10+");
        OutputFileTitle.Text = T("Output file");
        ChooseFolder.Content = T("Change output folder …");
        _refreshingLanguage = true;
        try
        {
        int conversion = Conversion.SelectedIndex, mapping = ContentMapping.SelectedIndex;
        Conversion.ItemsSource = new[] { T("Keep profile"), T("Profile 8.1 · HDR10"), T("Profile 8.4 · HLG") };
        Conversion.SelectedIndex = conversion;
        ContentMapping.ItemsSource = new[] { T("Content Mapping 4.0"), T("Content Mapping 2.9") };
        ContentMapping.SelectedIndex = mapping;
        }
        finally { _refreshingLanguage = false; }
        if (_source is { } source) { RefreshSummary(source); UpdatePreview(); }
    }
    public static string FormatVideoSummary(VideoAnalysisResult v, int profileNumber, bool canRpu, bool hdr10Plus, bool useRpuPrimaries = false)
    {
        string codec = VideoAnalyzer.GetVideoCodecName(v.Codec);
        var parts = new List<string> { v.Resolution, codec };
        string primaries = (useRpuPrimaries ? v.RpuL9MasteringDcp : v.MasteringPrimaries).Trim();
        if (useRpuPrimaries && primaries.Contains("P3", StringComparison.OrdinalIgnoreCase) && primaries.Contains("D65", StringComparison.OrdinalIgnoreCase)) primaries = "Display P3";
        if (primaries is "BT.2020" or "Display P3")
            parts.Add(primaries);
        if (canRpu)
        {
            parts.Add(DolbyVisionBadgeText(v, profileNumber));
        }
        if (hdr10Plus) parts.Add(Hdr10PlusBadgeText(v.DetectedFormat));
        else if (v.DetectedFormat.Contains("HLG")) parts.Add("HLG");
        else if (v.DetectedFormat.Contains("HDR10") && !v.IsEnhancementLayer) parts.Add("HDR10");
        else if (v.HasPqSignal && !v.IsEnhancementLayer) parts.Add("PQ");
        if (v.FrameRate is not ("" or "N/A")) parts.Add(v.FrameRate);
        if (v.StreamLayout is { IsDualLayer: true })
        {
            parts.AddRange(LayerFrameBadges(v));
        }
        else
        {
            var counts = v.VideoTracks.Select(t => t.Fields.GetValueOrDefault("FrameCount")).Where(x => !string.IsNullOrEmpty(x)).ToList();
            if (counts.Count > 0) parts.Add(string.Join("\u2060/\u2060", counts) + " " + T("Frames"));
        }
        return string.Join("    ·    ", parts);
    }

    internal static IEnumerable<string> LayerFrameBadges(VideoAnalysisResult video)
    {
        if (video.StreamLayout is not { IsDualLayer: true } layers) yield break;
        string LayerFrames(int streamIndex)
        {
            int ordinal = layers.AllVideoStreams.ToList().FindIndex(s => s.Index == streamIndex);
            string? value = ordinal >= 0 && ordinal < video.VideoTracks.Count
                ? video.VideoTracks[ordinal].Fields.GetValueOrDefault("FrameCount") : null;
            return long.TryParse(value, out long count) && count > 0
                ? count.ToString(System.Globalization.CultureInfo.InvariantCulture) : "N/A";
        }
        yield return T("BL: {0}", LayerFrames(layers.BaseLayerIndex));
        yield return T("EL: {0}", LayerFrames(layers.EnhancementLayerIndex));
    }

    public static string DolbyVisionBadgeText(VideoAnalysisResult video, int profileNumber)
    {
        string profile = video.DolbyVisionProfile.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase)
            ? video.DolbyVisionProfile : $"Profile {profileNumber}";
        return "Dolby Vision " + profile.Replace("Profile", T("Profile"), StringComparison.OrdinalIgnoreCase) +
            (video.IsEnhancementLayer ? " · EL" : "");
    }

    public static string Hdr10PlusBadgeText(string format)
    {
        var match = System.Text.RegularExpressions.Regex.Match(format,
            @"(?i)HDR10\+\s+Profile\s+([AB])\b");
        return match.Success ? T("HDR10+ Profile {0}", match.Groups[1].Value.ToUpperInvariant()) : "HDR10+";
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = T("Select output folder"), InitialDirectory = OutputFolderPreference.GetDialogDirectory(Destination, _source?.File.FullPath ?? "") };
        if (_source == null || dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        Destination = dialog.FolderName;
        if (!OutputFolderPreference.RememberSelectedDirectory(Destination, _source.File.FullPath))
            ToolMessageDialog.ShowFolderSaveWarning(Window.GetWindow(this));
        UpdatePreview();
    }

    private void Option_Click(object sender, RoutedEventArgs e)
    {
        if (_source == null) return;
        UpdatePreview();
    }

    private void Selection_Changed(object sender, SelectionChangedEventArgs e) { if (!_refreshingLanguage) UpdatePreview(); }

    private void UpdatePreview()
    {
        if (_source == null) return;
        Crop.Visibility = Rpu.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Skip.Visibility = SaveHdr.IsChecked == true || Generate.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Conversion.IsEnabled = Rpu.IsChecked == true;
        Conversion.Visibility = Rpu.IsChecked == true && Rpu.Visibility == Visibility.Visible
            ? Visibility.Visible : Visibility.Collapsed;
        Folder.Text = T("Output   ") + Destination;
        Folder.ToolTip = Destination;
        var files = Options.Outputs(_source);
        ChooseFolder.IsEnabled = files.Count > 0;
        Preview.Text = files.Count == 0 ? T("Select at least one output.")
            : T("Outputs ({0})   ", files.Count).TrimEnd() + Environment.NewLine + string.Join(Environment.NewLine, files.Values);
        CanExportChanged?.Invoke(files.Count > 0);
    }
}
