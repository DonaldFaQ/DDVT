using System.Windows;
using System.Windows.Controls;
using DDVT.Toolset.Core.Analysis;

namespace DDVT.Toolset;

internal sealed class VideoStreamPicker : Window
{
    internal int? SelectedIndex { get; private set; }

    internal VideoStreamPicker(Window owner, VideoAnalysisResult video, IReadOnlySet<int>? rpuStreams = null, bool playlist = false)
    {
        Owner = owner;
        Title = T("Select video stream");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        AdaptiveWindowSizing.InitializeDialog(this);
        ShowInTaskbar = false;
        Background = DdvtPalette.Get("Bg");
        Foreground = DdvtPalette.Get("TextMain");
        var root = new StackPanel { Margin = new Thickness(22) };
        root.Children.Add(new TextBlock { Text = T("Select video stream"), FontSize = 21,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) });
        root.Children.Add(new TextBlock { Text = playlist ? T("Select the video stream to use for this playlist.") : rpuStreams is null ? T("Select the video stream to render in the L5 editor.") :
            T("Select the video stream containing the RPU to read."),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        var list = new ListBox { MaxHeight = 340, MinHeight = 80, Margin = new Thickness(0, 0, 0, 10) };
        var streams = video.StreamLayout?.AllVideoStreams;
        var ordinals = new List<int>();
        if (streams is not null)
            for (int i = 0; i < streams.Count; i++)
            {
                var stream = streams[i];
                if (rpuStreams is not null && !rpuStreams.Contains(stream.Index)) continue;
                ordinals.Add(i);
                string dv = video.RpuTracks.Any(t => t.StreamIndex == stream.Index) ? " · Dolby Vision" : "";
                list.Items.Add(T("Video #{0}", i + 1) + $" · {stream.CodecName.ToUpperInvariant()} · {stream.Width} × {stream.Height}{dv}");
            }
        list.SelectedIndex = 0;
        root.Children.Add(list);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = T("Cancel"), MinWidth = 100, Height = 40, Margin = new Thickness(0, 0, 10, 0), IsCancel = true };
        var ok = new Button { Content = T("OK"), MinWidth = 100, Height = 40, IsDefault = true };
        cancel.Click += (_, _) => DialogResult = false;
        ok.Click += (_, _) => { if (list.SelectedIndex >= 0) { SelectedIndex = ordinals[list.SelectedIndex]; DialogResult = true; } };
        list.MouseDoubleClick += (_, _) => { if (list.SelectedIndex >= 0) { SelectedIndex = ordinals[list.SelectedIndex]; DialogResult = true; } };
        buttons.Children.Add(cancel); buttons.Children.Add(ok); root.Children.Add(buttons);
        var border = new Border { Margin = new Thickness(8), CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1.5), Child = root };
        border.SetResourceReference(Border.BackgroundProperty, "Panel");
        border.SetResourceReference(Border.BorderBrushProperty, "AccentDark");
        Content = border;
    }
}
